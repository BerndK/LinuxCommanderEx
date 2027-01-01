using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Features.ServerOverview;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the health of all stored systems in one table. Enter connects to a system and opens its dashboard.
/// </summary>
public class ServerOverviewView : ManagementView
{
  private readonly IServerOverviewService _service;
  private readonly ScenarioNavigator _navigator;
  private readonly ILogger<ServerOverviewView> _logger;
  private readonly ListTable<Row> _table;
  private ServerStatus[] _servers = [];
  private CancellationTokenSource? _loadCts;

  public ServerOverviewView(IServerOverviewService service, ScenarioNavigator navigator, ILogger<ServerOverviewView> logger)
    : base("Server Overview", 1, logger)
  {
    _service = service;
    _navigator = navigator;
    _logger = logger;

    _table = new ListTable<Row>("Systems", r => r.Index.ToString(), new()
    {
      {"System", r => r.Server.Config?.Name ?? r.Server.System.DisplayText},
      {"State", r => GetState(r.Server)},
      {"CPU", r => r.Server.Health?.CpuPercent is { } cpu ? new UsageBar(cpu, 5) : ""},
      {"Memory", r => r.Server.Health is { } health ? new UsageBar(health.MemoryPercent, 5) : ""},
      {"Disk", r => r.Server.Health?.Filesystems.MaxBy(f => f.Percent) is { } disk ? new UsageBar(disk.Percent, 5) : ""},
      {"Updates", r => GetUpdates(r.Server)},
      {"Most Important Problem", r => GetProblem(r.Server)},
      {"Uptime", r => r.Server.Health is { } health ? new DurationCell(health.Uptime) : ""}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _table.WithMaxWidth("System", 24).WithMaxWidth("Most Important Problem", 45).WithHighlight(r => r.Server.Worst == Severity.Critical);
    AddTable(_table, OpenAsync);

    AddButtons(1, "", ("_Open", OpenAsync), ("_Details", ShowDetailsAsync));
    AddRefreshButton();
  }

  protected override Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    _loadCts?.Cancel();
    _loadCts?.Dispose();
    _loadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    _servers = _service.GetServers().ToArray();
    ShowServers();
    // A system that does not respond must not block the view
    _ = LoadServersAsync(_loadCts.Token);
    return Task.FromResult(GetStatus());
  }

  private async Task LoadServersAsync(CancellationToken cancellationToken)
  {
    try
    {
      var app = this.App!;
      await _service.LoadAsync(_servers, (index, status) => app.Invoke(() =>
      {
        if (cancellationToken.IsCancellationRequested) return;

        _servers[index] = status;
        ShowServers();
        if (!IsBusy)
          SetStatus(GetStatus());
      }), cancellationToken);
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      // Another refresh was started, or the view is gone
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error loading the systems");
      SetStatus($"Loading failed: {ex.Message.Split('\n')[0]}");
    }
  }

  private void ShowServers() => _table.SetItems(_servers.Select((s, i) => new Row(i, s)).ToList());

  private string GetStatus()
  {
    var loading = _servers.Count(s => s.State == ServerState.Loading);
    return $"{_servers.Length} {(_servers.Length == 1 ? "system" : "systems")}, {_servers.Count(s => s.State == ServerState.Online)} online, "
           + $"{_servers.Count(s => s.State == ServerState.Failed)} not available, {_servers.Count(s => s is { State: ServerState.Online, Worst: not null })} with problems"
           + (loading > 0 ? $", connecting to {loading}..." : "");
  }

  private static string GetState(ServerStatus server) => server.State switch
  {
    ServerState.Loading => "...",
    ServerState.Failed => "FAILED",
    _ => server.Worst?.ToString() ?? "OK"
  };

  private static object GetUpdates(ServerStatus server) => server switch
  {
    { State: not ServerState.Online } => "",
    { Maintenance: null } => "...",
    { Maintenance.Updates: { } updates } => updates.Updates.Count,
    _ => "?"
  };

  private static string GetProblem(ServerStatus server)
  {
    if (server.State == ServerState.Failed) return server.Error.Split('\n')[0];
    if (server.Health is null) return "";

    return HealthEvaluator.Evaluate(server.Health, server.Maintenance).FirstOrDefault(i => i.Severity != Severity.Info)?.Text ?? "";
  }

  private Task OpenAsync()
  {
    if (_table.SelectedItem is { } row)
      _navigator.OpenSystem(row.Server.Config, ScenarioIds.Dashboard);
    return Task.CompletedTask;
  }

  private Task ShowDetailsAsync()
  {
    if (_table.SelectedItem is not { Server: var server }) return Task.CompletedTask;

    var text = server switch
    {
      { State: ServerState.Failed } => server.Error,
      { Health: null } => "The system is still loading.",
      _ => string.Join('\n', HealthEvaluator.Evaluate(server.Health, server.Maintenance).Select(i => $"{i.Severity,-9} {i.Text}").DefaultIfEmpty("No problems."))
    };
    return ShowTextAsync("Loading...", _ => Task.FromResult(text), server.System.DisplayText);
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    if (disposing && _loadCts is { } cts)
    {
      _loadCts = null;
      cts.Cancel();
      cts.Dispose();
    }

    base.Dispose(disposing);
  }

  private record Row(int Index, ServerStatus Server);
}
