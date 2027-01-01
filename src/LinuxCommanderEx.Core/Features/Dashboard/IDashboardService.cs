namespace LinuxCommanderEx.Core.Features.Dashboard;

/// <summary>
/// Service for the health of a system at a glance
/// </summary>
public interface IDashboardService
{
  /// <summary>
  /// Reads everything that is fast, with a single command
  /// </summary>
  Task<SystemHealth> GetHealthAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads updates and required reboots, which takes several seconds on some systems. Missing parts are not an error.
  /// </summary>
  Task<MaintenanceState> GetMaintenanceAsync(CancellationToken cancellationToken = default);
}
