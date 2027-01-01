using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Features.Packages;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.ServerOverview;

/// <summary>
/// Implementation of the overview. Each system gets its own connection, which is closed again at the end.
/// </summary>
public class ServerOverviewService(CommandExecutorProvider provider, RemoteSystemConfigService systems, ILoggerFactory loggerFactory) : IServerOverviewService
{
  private const int MaxConnections = 8;

  private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(25);
  private static readonly TimeSpan MaintenanceTimeout = TimeSpan.FromSeconds(90);

  private readonly ILogger _logger = loggerFactory.CreateLogger<ServerOverviewService>();

  public IReadOnlyList<ServerStatus> GetServers() =>
  [
    .. ManagedSystem.IsLocalSupported ? [new ServerStatus(ManagedSystem.Local, null)] : Array.Empty<ServerStatus>(),
    .. systems.LoadAll().Select(c => new ServerStatus(ManagedSystem.FromConfig(c), c))
  ];

  public async Task LoadAsync(IReadOnlyList<ServerStatus> servers, Action<int, ServerStatus> onProgress, CancellationToken cancellationToken = default)
  {
    var progressLock = new Lock();
    await Parallel.ForEachAsync(Enumerable.Range(0, servers.Count),
      new ParallelOptions {MaxDegreeOfParallelism = MaxConnections, CancellationToken = cancellationToken},
      async (index, token) => await LoadAsync(servers[index], status =>
      {
        lock (progressLock)
          onProgress(index, status);
      }, token));
  }

  private async Task LoadAsync(ServerStatus server, Action<ServerStatus> onProgress, CancellationToken cancellationToken)
  {
    CommandExecutorBase? executor = null;
    try
    {
      executor = server.Config is { } config ? provider.CreateSeparate(config) : provider.CreateSeparateLocal();
      var service = new DashboardService(executor, new PackageService(executor, loggerFactory.CreateLogger<PackageService>()),
        loggerFactory.CreateLogger<DashboardService>());

      // Parts of the connection setup block the thread and cannot be cancelled
      var health = await Task.Run(() => service.GetHealthAsync(cancellationToken), cancellationToken).WaitAsync(HealthTimeout, cancellationToken);
      var online = server with { State = ServerState.Online, Error = string.Empty, Health = health, Maintenance = null };
      onProgress(online);

      try
      {
        onProgress(online with { Maintenance = await service.GetMaintenanceAsync(cancellationToken).WaitAsync(MaintenanceTimeout, cancellationToken) });
      }
      catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
      {
        _logger.LogWarning("The updates of {System} are not known: {Error}", server.System.DisplayText, ex.Message);
        onProgress(online with { Maintenance = new MaintenanceState(null, null) });
      }
    }
    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
    {
      _logger.LogWarning("The state of {System} is not known: {Error}", server.System.DisplayText, ex.Message);
      var error = ex is TimeoutException ? "The system did not respond in time." : ex.Message;
      onProgress(server with { State = ServerState.Failed, Error = error, Health = null, Maintenance = null });
    }
    finally
    {
      executor?.Dispose();
    }
  }
}
