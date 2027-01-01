using System.Globalization;
using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the health of the system and what needs attention. Enter opens the view that can solve a problem.
/// </summary>
public class DashboardView : ManagementView
{
  private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);

  private readonly IDashboardService _service;
  private readonly ScenarioNavigator _navigator;
  private readonly ILogger<DashboardView> _logger;
  private readonly ListTable<UsageRow> _usageTable;
  private readonly ListTable<HealthIssue> _issueTable;
  private SystemHealth? _health;
  private MaintenanceState? _maintenance;
  private bool _isLoadingMaintenance;

  public DashboardView(IDashboardService service, ScenarioNavigator navigator, ILogger<DashboardView> logger) : base("Dashboard", 1, logger)
  {
    _service = service;
    _navigator = navigator;
    _logger = logger;

    _usageTable = new ListTable<UsageRow>("Usage", r => r.Name, new()
    {
      {"Name", r => r.Name},
      {"Usage", r => r.Usage is { } usage ? usage : "-"},
      {"Details", r => r.Details}
    }) {Width = Dim.Fill(), Height = Dim.Percent(50)};
    _usageTable.WithMaxWidth("Name", 30).WithHighlight(r => r.Usage?.Percent >= HealthEvaluator.WarningPercent);
    AddTable(_usageTable, OpenUsageAsync);

    _issueTable = new ListTable<HealthIssue>("Needs Attention", i => $"{i.Area}|{i.Subject}|{i.Text}", new()
    {
      {"Severity", i => i.Severity},
      {"Area", i => i.Area},
      {"Description", i => i.Text}
    }) {Y = Pos.Bottom(_usageTable), Width = Dim.Fill(), Height = Dim.Fill()};
    _issueTable.WithHighlight(i => i.Severity == Severity.Critical);
    AddTable(_issueTable, OpenIssueAsync);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, _usageTable, _issueTable);

    AddButtons(1, "", ("_Open Selected", () => _issueTable.HasFocus ? OpenIssueAsync() : OpenUsageAsync()));
    AddRefreshButton();

    StartAutoRefresh(RefreshInterval, () => _health is not null, async token =>
    {
      var health = await _service.GetHealthAsync(token);
      return () => ShowHealth(health);
    });
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var health = await _service.GetHealthAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();
    if (!_isLoadingMaintenance)
      _ = LoadMaintenanceAsync(cancellationToken);
    return ShowHealth(health);
  }

  /// <summary>
  /// Reads the slow parts without blocking the view
  /// </summary>
  private async Task LoadMaintenanceAsync(CancellationToken cancellationToken)
  {
    _isLoadingMaintenance = true;
    try
    {
      var maintenance = await _service.GetMaintenanceAsync(cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      _maintenance = maintenance;
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      return; // the view is gone
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "The updates could not be read");
      _maintenance = new MaintenanceState(null, null);
    }
    finally
    {
      _isLoadingMaintenance = false;
    }

    if (_health is null) return;
    var status = ShowHealth(_health);
    if (!IsBusy)
      SetStatus(status);
  }

  private string ShowHealth(SystemHealth health)
  {
    _health = health;
    _usageTable.SetItems(GetUsage(health).ToList());
    var issues = HealthEvaluator.Evaluate(health, _maintenance);
    _issueTable.SetItems(issues);

    var count = issues.Count(i => i.Severity != Severity.Info);
    var updates = _isLoadingMaintenance ? "checking for updates..." : _maintenance?.Updates is null ? "updates unknown" : null;
    return string.Join(", ", new[]
    {
      health.HostName, $"up {new DurationCell(health.Uptime)}", count switch {0 => "no problems", 1 => "1 problem", _ => $"{count} problems"}, updates
    }.Where(t => !string.IsNullOrEmpty(t)));
  }

  private static IEnumerable<UsageRow> GetUsage(SystemHealth health)
  {
    yield return new UsageRow("CPU", health.CpuPercent is { } cpu ? new UsageBar(cpu) : null, $"{health.Cores} cores, load {health.Load}", null);
    yield return new UsageRow("Memory", new UsageBar(health.MemoryPercent), FormatUsed(health.MemoryUsed, health.MemoryTotal), null);
    if (health.SwapTotal > 0)
      yield return new UsageRow("Swap", new UsageBar(health.SwapPercent), FormatUsed(health.SwapUsed, health.SwapTotal), null);
    foreach (var filesystem in health.Filesystems)
      yield return new UsageRow(filesystem.MountPoint, new UsageBar(filesystem.Percent),
        $"{FormatUsed(filesystem.Used, filesystem.Size)}, {filesystem.Type}", filesystem.MountPoint);
  }

  private static string FormatUsed(long used, long total) =>
    string.Create(CultureInfo.InvariantCulture, $"{CompactText.FormatSize(used)} of {CompactText.FormatSize(total)}");

  private Task OpenUsageAsync()
  {
    if (_usageTable.SelectedItem is { } row)
      _navigator.Open(row.MountPoint is null ? ScenarioIds.Processes : ScenarioIds.DiskUsage, row.MountPoint);
    return Task.CompletedTask;
  }

  private Task OpenIssueAsync()
  {
    if (_issueTable.SelectedItem is not { } issue) return Task.CompletedTask;

    var subject = issue.Subject.Length > 0 ? issue.Subject : null;
    var (scenarioId, argument) = issue.Area switch
    {
      HealthArea.Filesystem => (ScenarioIds.DiskUsage, subject),
      HealthArea.Service => (ScenarioIds.Services, subject),
      HealthArea.Updates or HealthArea.Reboot => (ScenarioIds.Updates, null),
      HealthArea.Log => (ScenarioIds.Logs, subject),
      _ => (ScenarioIds.Processes, null)
    };
    _navigator.Open(scenarioId, argument);
    return Task.CompletedTask;
  }

  /// <param name="Name">What is used</param>
  /// <param name="Usage">Null if it is not known</param>
  /// <param name="Details">Description</param>
  /// <param name="MountPoint">Null if it is not a filesystem</param>
  private record UsageRow(string Name, UsageBar? Usage, string Details, string? MountPoint);
}
