using LinuxCommanderEx.Core.Features.Logs;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Searches the journal of systemd and shows new entries. The newest entry is the first one.
/// </summary>
public class LogsView : ManagementView, INavigationTarget
{
  private const string AllPriorities = "All";
  private const int MaxFollowedEntries = 5000;

  private static readonly TimeSpan FollowInterval = TimeSpan.FromSeconds(2);

  private static readonly Dictionary<string, LogPeriod> Periods = new()
  {
    {"Last hour", LogPeriod.LastHour},
    {"Today", LogPeriod.Today},
    {"Last 24 hours", LogPeriod.LastDay},
    {"Last 7 days", LogPeriod.LastWeek},
    {"Since boot", LogPeriod.ThisBoot},
    {"All", LogPeriod.All}
  };

  private readonly ILogService _service;
  private readonly ScenarioNavigator _navigator;
  private readonly ComboBox _periodList;
  private readonly ComboBox _priorityList;
  private readonly TextField _unitField;
  private readonly TextField _textField;
  private readonly CheckBox _followBox;
  private readonly ListTable<LogEntry> _table;
  private LogQuery _query = new(LogPeriod.Today);
  private List<LogEntry> _entries = []; // the newest ones first

  public LogsView(ILogService service, ScenarioNavigator navigator, ILogger<LogsView> logger) : base("Logs", 1, logger)
  {
    _service = service;
    _navigator = navigator;

    _periodList = new ComboBox(Periods.Keys, "Today") {X = 8, Y = 0, Width = 17};
    _priorityList = new ComboBox([AllPriorities, .. Enum.GetNames<LogPriority>()], AllPriorities) {X = 41, Y = 0, Width = 14};
    _followBox = new CheckBox {X = 58, Y = 0, Text = "_Follow"};
    _unitField = new TextField {X = 8, Y = 1, Width = 24};
    _textField = new TextField {X = 41, Y = 1, Width = Dim.Fill(1)};
    foreach (var list in new[] {_periodList, _priorityList})
    {
      list.ValueChanged += (_, _) =>
      {
        if (IsInitialized)
          _ = ReloadAsync();
      };
    }

    foreach (var field in new[] {_unitField, _textField})
    {
      field.Accepting += (_, e) =>
      {
        e.Handled = true;
        _ = ReloadAsync();
      };
    }

    _table = new ListTable<LogEntry>("Entries", e => e.Cursor, new()
    {
      {"Time", e => e.Time.ToString("yyyy-MM-dd HH:mm:ss")},
      {"Priority", e => e.Priority},
      {"Source", GetSource},
      {"Message", e => e.Message.Split('\n')[0]}
    }) {Y = 2, Width = Dim.Fill(), Height = Dim.Fill()};
    _table.WithMaxWidth("Source", 25).WithHighlight(e => e.Priority <= LogPriority.Error);

    Content.Add(
      new Label {X = 0, Y = 0, Text = "Period:"}, _periodList,
      new Label {X = 27, Y = 0, Text = "Min priority:"}, _priorityList, _followBox,
      new Label {X = 0, Y = 1, Text = "Unit:"}, _unitField,
      new Label {X = 35, Y = 1, Text = "Text:"}, _textField);
    AddTable(_table, ShowDetailsAsync);
    Initialized += (_, _) => _table.SetFocus();

    AddButtons(1, "",
      ("_Search", ReloadAsync),
      ("_Details", ShowDetailsAsync),
      ("Only This _Unit", FilterUnitAsync),
      ("Ser_vice", OpenServiceAsync));
    AddRefreshButton();

    StartAutoRefresh(FollowInterval, () => _followBox.Value == CheckState.Checked, ReadNewEntriesAsync);
  }

  /// <param name="argument">Name of a unit</param>
  public void SetArgument(string argument)
  {
    _unitField.Text = argument;
    _periodList.Text = "Last 7 days"; // a unit may write only a few entries
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    // The filter may be changed again while the entries are loaded
    LogQuery query;
    IReadOnlyList<LogEntry> entries;
    do
    {
      query = GetQuery();
      entries = await _service.GetEntriesAsync(query, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    } while (query.Period != GetQuery().Period || query.Priority != GetQuery().Priority);

    _query = query;
    return ShowEntries(entries.Reverse().ToList());
  }

  private LogQuery GetQuery() => new(
    Periods.GetValueOrDefault(_periodList.Text, LogPeriod.Today),
    Enum.TryParse<LogPriority>(_priorityList.Text, out var priority) ? priority : null,
    _unitField.Text.Trim(),
    _textField.Text.Trim());

  private async Task<Func<string>> ReadNewEntriesAsync(CancellationToken cancellationToken)
  {
    var old = _entries;
    if (old.Count == 0)
    {
      var entries = await _service.GetEntriesAsync(_query, cancellationToken);
      return () => ShowEntries(entries.Reverse().ToList());
    }

    var added = await _service.GetNewEntriesAsync(_query, old[0].Cursor, cancellationToken);
    return () => added.Count == 0 ? GetStatus() : ShowEntries(added.Reverse().Concat(old).Take(MaxFollowedEntries).ToList());
  }

  private string ShowEntries(List<LogEntry> entries)
  {
    // If the newest entry is selected, the user wants to see the newest one
    var isAtStart = _table.SelectedItem is not { } selected || _entries.Count > 0 && selected.Cursor == _entries[0].Cursor;
    _entries = entries;
    _table.SetItems(entries, isAtStart ? entries.FirstOrDefault()?.Cursor : null);
    return GetStatus();
  }

  private string GetStatus()
  {
    var limit = _entries.Count >= _query.MaxEntries ? $"The newest {_entries.Count} entries, use a filter for older ones" : $"{_entries.Count} entries";
    return _followBox.Value == CheckState.Checked ? $"{limit}, waiting for new ones" : limit;
  }

  private static string GetSource(LogEntry entry) => entry.Unit.Length > 0 ? entry.Unit : entry.Identifier;

  private Task ShowDetailsAsync()
  {
    if (_table.SelectedItem is not { } entry) return Task.CompletedTask;

    return ShowTextAsync("Loading...", _ => Task.FromResult(
      $"""
       Time:     {entry.Time:yyyy-MM-dd HH:mm:ss.fff}
       Priority: {entry.Priority}
       Unit:     {entry.Unit}
       Program:  {entry.Identifier}
       Process:  {entry.Pid}

       {entry.Message}
       """), "Log Entry");
  }

  private async Task FilterUnitAsync()
  {
    if (_table.SelectedItem is not { Unit.Length: > 0 } entry)
    {
      ShowMessage("Logs", "The entry does not belong to a unit.");
      return;
    }

    _unitField.Text = entry.Unit;
    await ReloadAsync();
  }

  private Task OpenServiceAsync()
  {
    if (_table.SelectedItem is { Unit.Length: > 0 } entry)
      _navigator.Open(ScenarioIds.Services, entry.Unit);
    else
      ShowMessage("Logs", "The entry does not belong to a unit.");
    return Task.CompletedTask;
  }
}
