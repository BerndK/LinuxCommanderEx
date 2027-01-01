using LinuxCommanderEx.Core.Features.ServiceManagement;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for controlling systemd units and showing their status, logs and unit files
/// </summary>
public class ServiceManagementView : ManagementView, INavigationTarget
{
  private const string AllTypes = "All";
  private const int LogLines = 500;

  private readonly IServiceManagementService _service;
  private readonly ComboBox _typeList;
  private readonly TextField _filterField;
  private readonly ListTable<SystemdUnit> _table;
  private readonly ScenarioNavigator _navigator;
  private List<SystemdUnit> _units = new();

  public ServiceManagementView(IServiceManagementService service, ScenarioNavigator navigator, ILogger<ServiceManagementView> logger)
    : base("Services", 2, logger)
  {
    _service = service;
    _navigator = navigator;

    _typeList = new ComboBox([.. Enum.GetNames<UnitType>(), AllTypes], nameof(UnitType.Service)) {X = 7, Y = 0, Width = 14};
    _typeList.ValueChanged += (_, _) =>
    {
      if (IsInitialized)
        _ = ReloadAsync();
    };

    _filterField = new TextField {X = 32, Y = 0, Width = Dim.Fill(1)};
    _filterField.TextChanged += (_, _) => ApplyFilter();

    _table = new ListTable<SystemdUnit>("Units", u => u.Name, new Dictionary<string, Func<SystemdUnit, object>>
    {
      ["Name"] = u => u.Name,
      ["Active"] = u => u.ActiveState,
      ["State"] = u => u.SubState,
      ["At boot"] = u => u.EnabledState,
      ["Description"] = u => u.LoadState is "" or "loaded" ? u.Description : $"({u.LoadState}) {u.Description}",
    }).WithMaxWidth("Name", 40);
    _table.Y = 1;
    _table.Width = Dim.Fill();
    _table.Height = Dim.Fill();

    // The hot key of a label moves the focus to the view that is added next
    Content.Add(new Label {X = 0, Y = 0, Text = "T_ype:"}, _typeList, new Label {X = 23, Y = 0, Text = "Fil_ter:"}, _filterField);
    AddTable(_table, ShowStatusAsync);
    Initialized += (_, _) => _table.SetFocus();

    AddButtons(2, "",
      ("St_art", () => ChangeAsync("Starting", null, _service.StartServiceAsync)),
      ("St_op", () => ChangeAsync("Stopping", "Stop", _service.StopServiceAsync)),
      ("R_estart", () => ChangeAsync("Restarting", "Restart", _service.RestartServiceAsync)),
      ("E_nable", () => ChangeAsync("Enabling", null, _service.EnableServiceAsync)),
      ("_Disable", () => ChangeAsync("Disabling", "Disable", _service.DisableServiceAsync)));
    AddButtons(1, "",
      ("Stat_us", ShowStatusAsync),
      ("_Logs", ShowLogsAsync),
      ("Unit F_ile", ShowUnitFileAsync),
      ("Search Lo_gs", SearchLogsAsync));
    AddRefreshButton();
  }

  /// <param name="argument">Text for the filter, e.g. the name of a unit of any type</param>
  public void SetArgument(string argument)
  {
    _typeList.Text = AllTypes;
    _filterField.Text = argument;
  }

  private Task SearchLogsAsync()
  {
    if (_table.SelectedItem is { } unit)
      _navigator.Open(ScenarioIds.Logs, unit.Name);
    return Task.CompletedTask;
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    // The type may be changed again while the units are loaded
    string type;
    do
    {
      type = _typeList.Text;
      _units = await _service.GetAllUnitsAsync(type == AllTypes ? null : Enum.Parse<UnitType>(type), cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    } while (type != _typeList.Text);

    ApplyFilter();
    return $"{_units.Count} units, {_units.Count(u => u.ActiveState == "active")} active, {_units.Count(u => u.IsFailed)} failed";
  }

  /// <summary>
  /// Shows the units that contain all words of the filter, no matter in which column
  /// </summary>
  private void ApplyFilter()
  {
    var words = _filterField.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    _table.SetItems(_units.Where(u => words.All(word => Contains(u, word))).ToList());

    static bool Contains(SystemdUnit unit, string word) =>
      new[] {unit.Name, unit.LoadState, unit.ActiveState, unit.SubState, unit.EnabledState, unit.Description}
        .Any(text => text.Contains(word, StringComparison.OrdinalIgnoreCase));
  }

  private async Task ChangeAsync(string progress, string? verbToConfirm, Func<string, CancellationToken, Task> change)
  {
    if (_table.SelectedItem is not { } unit) return;
    if (verbToConfirm != null && !Confirm($"Confirm {verbToConfirm}", $"{verbToConfirm} {unit.Name}?")) return;

    await RunAsync($"{progress} {unit.Name}...", token => change(unit.Name, token));
  }

  private async Task ShowStatusAsync()
  {
    if (_table.SelectedItem is { } unit)
    {
      await ShowTextAsync("Reading the status...",
        async token => FormatStatus(await _service.GetServiceStatusAsync(unit.Name, token)), unit.Name);
    }
  }

  private async Task ShowLogsAsync()
  {
    if (_table.SelectedItem is { } unit)
    {
      await ShowTextAsync("Reading the logs...",
        token => ReadAsync(LogLines, token), $"Logs of {unit.Name} (last {LogLines} lines)", startAtEnd: true,
        new FullText("_All Lines", $"Logs of {unit.Name} (all lines)",
          text => text.Count(c => c == '\n') + 1 >= LogLines, token => ReadAsync(null, token)));

      async Task<string> ReadAsync(int? lines, CancellationToken token) =>
        string.Join('\n', await _service.GetServiceLogsAsync(unit.Name, lines, token));
    }
  }

  private async Task ShowUnitFileAsync()
  {
    if (_table.SelectedItem is { } unit)
      await ShowTextAsync("Reading the unit file...", token => _service.GetServiceFileContentAsync(unit.Name, token), unit.Name);
  }

  private static string FormatStatus(ServiceStatus status) =>
    $"""
     {status.Description}

     Loaded:     {status.LoadState}
     Active:     {status.ActiveState} ({status.SubState})
     Since:      {OrDash(status.ActiveSince)}
     At boot:    {OrDash(status.EnabledState)}
     Last run:   {OrDash(status.Result)}
     Main PID:   {OrDash(status.MainPid?.ToString())}
     Memory:     {OrDash(status.MemoryBytes is { } bytes ? TuiHelper.FormatBytes(bytes) : null)}
     CPU time:   {OrDash(status.CpuTime is { } time ? $"{time.TotalSeconds:0.0} s" : null)}
     Unit file:  {OrDash(status.UnitFile)}

     Recent log entries:
     {string.Join('\n', status.RecentLogs)}
     """;

  private static string OrDash(string? text) => string.IsNullOrEmpty(text) ? "-" : text;
}
