using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.ServerOverview;

public enum ServerState
{
  Loading,
  Online,
  Failed
}

/// <param name="System">The system</param>
/// <param name="Config">Its connection, or null for the local system</param>
/// <param name="State">Whether it can be reached</param>
/// <param name="Error">Why it cannot be reached</param>
/// <param name="Health">Its health, or null if it is not known</param>
/// <param name="Maintenance">Updates and required reboots, or null while they are loading</param>
public record ServerStatus(ManagedSystem System, RemoteSystemConfig? Config, ServerState State = ServerState.Loading, string Error = "",
  SystemHealth? Health = null, MaintenanceState? Maintenance = null)
{
  /// <summary>The importance of the worst problem, or null if there is none</summary>
  public Severity? Worst => State == ServerState.Failed ? Severity.Critical
    : Health is null ? null
    : HealthEvaluator.Evaluate(Health, Maintenance).Select(i => (Severity?)i.Severity).FirstOrDefault(s => s != Severity.Info);
}
