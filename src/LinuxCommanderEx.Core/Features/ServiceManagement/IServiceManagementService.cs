namespace LinuxCommanderEx.Core.Features.ServiceManagement;

/// <summary>
/// Service interface for systemd service management.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails.
/// </summary>
public interface IServiceManagementService
{
  /// <summary>
  /// Lists all systemd units, including installed units that are not loaded
  /// </summary>
  Task<List<SystemdUnit>> GetAllUnitsAsync(UnitType? filterType = null, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets detailed status for a specific service
  /// </summary>
  Task<ServiceStatus> GetServiceStatusAsync(string serviceName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets logs for a specific service
  /// </summary>
  /// <param name="serviceName">Name of the unit</param>
  /// <param name="lines">Number of the newest entries to read, or null for all</param>
  /// <param name="cancellationToken">Cancels reading</param>
  Task<List<string>> GetServiceLogsAsync(string serviceName, int? lines = 100, CancellationToken cancellationToken = default);

  /// <summary>
  /// Starts a service
  /// </summary>
  Task StartServiceAsync(string serviceName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Stops a service
  /// </summary>
  Task StopServiceAsync(string serviceName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Restarts a service
  /// </summary>
  Task RestartServiceAsync(string serviceName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Enables a service
  /// </summary>
  Task EnableServiceAsync(string serviceName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Disables a service
  /// </summary>
  Task DisableServiceAsync(string serviceName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets the content of a service file, including its drop-in files
  /// </summary>
  Task<string> GetServiceFileContentAsync(string serviceName, CancellationToken cancellationToken = default);
}
