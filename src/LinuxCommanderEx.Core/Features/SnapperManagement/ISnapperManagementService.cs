namespace LinuxCommanderEx.Core.Features.SnapperManagement;

/// <summary>
/// Service interface for Snapper management operations.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails.
/// </summary>
public interface ISnapperManagementService
{
  /// <summary>
  /// Lists all Snapper configurations
  /// </summary>
  Task<List<SnapperConfig>> GetAllConfigsAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a new Snapper configuration
  /// </summary>
  Task CreateConfigAsync(string name, string subvolume, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a Snapper configuration including all its snapshots
  /// </summary>
  Task DeleteConfigAsync(string name, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns the settings of a configuration, e.g. how many snapshots are kept
  /// </summary>
  Task<List<SnapperSetting>> GetSettingsAsync(string config, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes a setting of a configuration
  /// </summary>
  /// <exception cref="ArgumentException">The value is not valid</exception>
  Task SetSettingAsync(string config, string name, string value, CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists all snapshots for a configuration
  /// </summary>
  Task<List<SnapperSnapshot>> GetSnapshotsAsync(string config, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a new snapshot
  /// </summary>
  /// <param name="config">Name of the configuration</param>
  /// <param name="description">Any text, may be empty</param>
  /// <param name="cleanup">Algorithm that deletes the snapshot later, e.g. number or timeline; null keeps it</param>
  /// <param name="cancellationToken">Cancels waiting for the command</param>
  Task CreateSnapshotAsync(string config, string description, string? cleanup = null, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a snapshot
  /// </summary>
  Task DeleteSnapshotAsync(string config, int snapshotNumber, CancellationToken cancellationToken = default);

  /// <summary>
  /// Shows differences between two snapshots. <see cref="SnapperSnapshot.Current"/> stands for the current state.
  /// </summary>
  Task<List<SnapshotDifference>> GetDifferencesAsync(
    string config,
    int snapshot1,
    int snapshot2,
    CancellationToken cancellationToken = default);
}
