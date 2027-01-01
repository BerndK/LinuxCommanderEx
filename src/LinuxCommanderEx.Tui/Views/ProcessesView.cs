using System.Globalization;
using LinuxCommanderEx.Core.Features.Processes;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the processes as a list or a tree, ends them, and changes their priority
/// </summary>
public class ProcessesView : ManagementView, INavigationTarget
{
  private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(3);

  /// <summary>Time for measuring the processor usage before the first display</summary>
  private static readonly TimeSpan FirstMeasurement = TimeSpan.FromMilliseconds(700);

  private static readonly Dictionary<string, ProcessSignal> Signals = new()
  {
    {"TERM - end", ProcessSignal.TERM},
    {"KILL - end immediately", ProcessSignal.KILL},
    {"HUP - reload or end", ProcessSignal.HUP},
    {"INT - like Ctrl+C", ProcessSignal.INT},
    {"STOP - pause", ProcessSignal.STOP},
    {"CONT - continue", ProcessSignal.CONT}
  };

  private readonly IProcessService _service;
  private readonly TextField _filterField;
  private readonly CheckBox _treeBox;
  private readonly CheckBox _autoRefreshBox;
  private readonly ListTable<LinuxProcess> _listTable;
  private readonly TreeTable<LinuxProcess> _treeTable;
  private ProcessSnapshot? _rawSnapshot;
  private ProcessSnapshot? _snapshot;
  private ILookup<int, LinuxProcess> _children = Array.Empty<LinuxProcess>().ToLookup(p => p.ParentPid);
  private bool _isTreeExpanded;

  public ProcessesView(IProcessService service, ILogger<ProcessesView> logger) : base("Processes", 1, logger)
  {
    _service = service;

    _filterField = new TextField {X = 8, Y = 0, Width = Dim.Fill(33)};
    _filterField.TextChanged += (_, _) => ShowProcesses();
    _treeBox = new CheckBox {X = Pos.AnchorEnd(31), Y = 0, Text = "_Tree"};
    _treeBox.ValueChanged += (_, _) => ShowSelectedTable();
    _autoRefreshBox = new CheckBox {X = Pos.AnchorEnd(20), Y = 0, Text = "_Auto refresh", Value = CheckState.Checked};
    Content.Add(new Label {X = 0, Y = 0, Text = "Filter:"}, _filterField, _treeBox, _autoRefreshBox);

    _listTable = new ListTable<LinuxProcess>("Processes", GetKey, new()
    {
      {"PID", p => p.Pid},
      {"User", p => p.User},
      {"CPU %", p => new DecimalCell(p.CpuPercent)},
      {"Mem %", p => new DecimalCell(p.MemoryPercent)},
      {"Memory", p => new ByteSize(p.MemoryBytes)},
      {"Nice", GetNice},
      {"State", p => p.State},
      {"Time", p => new DurationCell(p.Elapsed)},
      {"Command", p => p.Command}
    }) {Y = 1, Width = Dim.Fill(), Height = Dim.Fill()};
    _treeTable = new TreeTable<LinuxProcess>("Processes", GetKey, p => _children[p.Pid], p => _children.Contains(p.Pid), new()
    {
      {"Command", p => p.Command},
      {"PID", p => p.Pid},
      {"User", p => p.User},
      {"CPU %", p => new DecimalCell(p.CpuPercent)},
      {"Memory", p => new ByteSize(p.MemoryBytes)},
      {"State", p => p.State}
    }) {Y = 1, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false};
    _listTable.WithMaxWidth("User", 12);
    _treeTable.WithMaxWidth("Command", 42).WithMaxWidth("User", 12);
    AddTable(_listTable, ShowDetailsAsync);
    AddTable(_treeTable, ShowDetailsAsync);
    Initialized += (_, _) => _listTable.SetFocus();

    AddButtons(1, "",
      ("_End", () => SendSignalAsync(ProcessSignal.TERM)),
      ("_Kill", () => SendSignalAsync(ProcessSignal.KILL)),
      ("Si_gnal", ChooseSignalAsync),
      ("_Priority", ChangePriorityAsync),
      ("_Details", ShowDetailsAsync));
    AddRefreshButton();

    StartAutoRefresh(RefreshInterval, () => _autoRefreshBox.Value == CheckState.Checked, async token =>
    {
      var snapshot = await _service.GetProcessesAsync(token);
      return () => ShowSnapshot(snapshot);
    });
  }

  private LinuxProcess? SelectedProcess => _treeTable.Visible ? _treeTable.SelectedItem?.Item : _listTable.SelectedItem;

  /// <param name="argument">Text for the filter, e.g. the number of a process</param>
  public void SetArgument(string argument) => _filterField.Text = argument;

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    if (_rawSnapshot is null)
    {
      _rawSnapshot = await _service.GetProcessesAsync(cancellationToken);
      await Task.Delay(FirstMeasurement, cancellationToken);
    }

    var snapshot = await _service.GetProcessesAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();
    return ShowSnapshot(snapshot);
  }

  private string ShowSnapshot(ProcessSnapshot snapshot)
  {
    _snapshot = snapshot.WithUsageSince(_rawSnapshot);
    _rawSnapshot = snapshot;
    ShowProcesses();

    var processes = _snapshot.Processes;
    var cpu = processes.Sum(p => p.CpuPercent) / Math.Max(1, _snapshot.Cores);
    return string.Create(CultureInfo.InvariantCulture,
      $"{processes.Count} processes, {processes.Count(p => p.State.StartsWith('R'))} running, CPU {cpu:0}% of {_snapshot.Cores} cores");
  }

  private void ShowProcesses()
  {
    if (_snapshot is null) return;

    var words = _filterField.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var matches = _snapshot.Processes.Where(p => words.All(w => Matches(p, w))).ToList();
    if (!_treeTable.Visible)
    {
      _listTable.SetItems(matches.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.MemoryBytes).ToList());
      return;
    }

    // The parents of the matching processes are needed, too
    var byPid = _snapshot.Processes.ToDictionary(p => p.Pid);
    var visible = new HashSet<int>();
    foreach (var match in matches)
    {
      for (var process = match; process is not null && visible.Add(process.Pid);)
        process = byPid.GetValueOrDefault(process.ParentPid);
    }

    var shown = _snapshot.Processes.Where(p => visible.Contains(p.Pid)).ToList();
    _children = shown.Where(p => byPid.ContainsKey(p.ParentPid)).ToLookup(p => p.ParentPid);
    _treeTable.SetRoots(shown.Where(p => !byPid.ContainsKey(p.ParentPid)).ToList());
    if (!_isTreeExpanded)
    {
      _isTreeExpanded = true;
      _treeTable.ExpandAll();
    }

    static bool Matches(LinuxProcess process, string word) =>
      process.Pid.ToString(CultureInfo.InvariantCulture) == word
      || process.User.Contains(word, StringComparison.OrdinalIgnoreCase)
      || process.Command.Contains(word, StringComparison.OrdinalIgnoreCase);
  }

  private void ShowSelectedTable()
  {
    var isTree = _treeBox.Value == CheckState.Checked;
    _treeTable.Visible = isTree;
    _listTable.Visible = !isTree;
    ShowProcesses();
    (isTree ? (View)_treeTable : _listTable).SetFocus();
  }

  private static string GetKey(LinuxProcess process) => $"{process.Pid}:{process.StartTicks}";

  private static object GetNice(LinuxProcess process) => process.Nice is { } nice ? nice : "RT";

  private static string GetName(LinuxProcess process)
  {
    var command = process.Command.Length > 50 ? $"{process.Command[..50]}..." : process.Command;
    return $"{process.Pid} ({command})";
  }

  private async Task SendSignalAsync(ProcessSignal signal)
  {
    if (SelectedProcess is not { } process) return;

    var question = signal switch
    {
      ProcessSignal.TERM => $"End process {GetName(process)}?",
      ProcessSignal.KILL => $"Kill process {GetName(process)}?\nIt cannot save its data.",
      _ => $"Send {signal} to process {GetName(process)}?"
    };
    if (process.Pid == 1)
      question += "\nThis is the first process of the system!";
    if (!Confirm("Confirm Signal", question)) return;

    await RunAsync($"Sending {signal} to {process.Pid}...", async token =>
    {
      await _service.SendSignalAsync(process, signal, token);
      await Task.Delay(300, token); // most processes end within this time, so they are not shown any more
    });
  }

  private async Task ChooseSignalAsync()
  {
    if (SelectedProcess is not { } process) return;

    ProcessSignal signal;
    using (var dialog = new FormDialog("Send a Signal", "_Send"))
    {
      dialog.AddHint($"Process {GetName(process)}");
      var list = dialog.AddComboBox("Signal:", Signals.Keys, Signals.Keys.First());
      if (!dialog.Run(this.App!)) return;
      signal = Signals[list.Text];
    }

    await SendSignalAsync(signal);
  }

  private async Task ChangePriorityAsync()
  {
    if (SelectedProcess is not { } process) return;
    if (process.Nice is not { } oldNice)
    {
      ShowMessage("Priority", "This is a real-time process. Its priority cannot be changed here.");
      return;
    }

    int nice;
    TextField? field = null;
    using (var dialog = new FormDialog("Change Priority", "_Change",
             validate: () => TryParseNice(field!.Text, out _) ? null : "Enter a number from -20 to 19."))
    {
      field = dialog.AddTextField("Nice value:", oldNice.ToString(CultureInfo.InvariantCulture));
      dialog.AddHint($"Process {GetName(process)}\n-20 is the highest priority, 0 the normal one, and 19 the lowest.\nA higher priority than now needs root.");
      if (!dialog.Run(this.App!)) return;
      TryParseNice(field.Text, out nice);
    }

    await RunAsync($"Changing the priority of {process.Pid}...", token => _service.SetNiceAsync(process, nice, token));
  }

  private static bool TryParseNice(string text, out int nice) =>
    int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out nice) && nice is >= -20 and <= 19;

  private Task ShowDetailsAsync()
  {
    if (SelectedProcess is not { } process) return Task.CompletedTask;

    var parent = _snapshot?.Processes.FirstOrDefault(p => p.Pid == process.ParentPid);
    var text = string.Create(CultureInfo.InvariantCulture,
      $"""
       Process:  {process.Pid}
       Parent:   {(parent is null ? process.ParentPid.ToString(CultureInfo.InvariantCulture) : GetName(parent))}
       User:     {process.User}
       State:    {process.State}
       Nice:     {GetNice(process)}
       CPU:      {process.CpuPercent:0.0}% of one core
       Memory:   {new ByteSize(process.MemoryBytes)} ({process.MemoryPercent:0.0}%)
       Running:  {new DurationCell(process.Elapsed)}

       {process.Command}
       """);
    return ShowTextAsync("Loading...", _ => Task.FromResult(text), $"Process {process.Pid}");
  }
}
