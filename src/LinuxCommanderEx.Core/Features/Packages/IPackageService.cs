using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.Packages;

/// <summary>
/// Service for updating, installing and removing packages with apt, dnf, zypper or pacman
/// </summary>
public interface IPackageService
{
  /// <summary>
  /// Lists the available updates, without loading the package lists again
  /// </summary>
  Task<PackageUpdates> GetUpdatesAsync(CancellationToken cancellationToken = default);

  Task<IReadOnlyList<Package>> GetInstalledAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Searches the repositories
  /// </summary>
  Task<IReadOnlyList<Package>> SearchAsync(string text, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets the services to restart, and whether a reboot is needed
  /// </summary>
  Task<RestartState> GetRestartStateAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Whether single packages can be updated. Some distributions only support updating everything.
  /// </summary>
  Task<bool> CanUpdateSingleAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns what the package manager would do, without changing anything
  /// </summary>
  Task<string> PreviewAsync(PackageAction action, IReadOnlyCollection<string> packages, CancellationToken cancellationToken = default);

  /// <summary>
  /// Starts a change. It is completed even if the connection is lost.
  /// </summary>
  Task<BackgroundJob> StartAsync(PackageAction action, IReadOnlyCollection<string> packages, CancellationToken cancellationToken = default);
}
