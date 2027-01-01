using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.Containers;

/// <summary>
/// Service for containers of docker and podman
/// </summary>
public interface IContainerService
{
  /// <summary>
  /// Finds the engines that the user can use, directly or with root
  /// </summary>
  Task<IReadOnlyList<ContainerEngine>> GetEnginesAsync(CancellationToken cancellationToken = default);

  Task<ContainerState> GetStateAsync(ContainerEngine engine, CancellationToken cancellationToken = default);

  /// <summary>
  /// Measures the resource usage of the running containers, which takes some seconds
  /// </summary>
  Task<IReadOnlyList<ContainerUsage>> GetUsageAsync(ContainerEngine engine, CancellationToken cancellationToken = default);

  Task ChangeAsync(ContainerEngine engine, Container container, ContainerAction action, CancellationToken cancellationToken = default);

  /// <param name="engine">The engine</param>
  /// <param name="container">The container</param>
  /// <param name="lines">Number of the newest lines, or null for all</param>
  /// <param name="cancellationToken">Cancels reading</param>
  Task<string> GetLogsAsync(ContainerEngine engine, Container container, int? lines, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets the complete configuration of a container, image or volume as JSON
  /// </summary>
  Task<string> InspectAsync(ContainerEngine engine, string type, string id, CancellationToken cancellationToken = default);

  Task RemoveImageAsync(ContainerEngine engine, ContainerImage image, CancellationToken cancellationToken = default);

  Task RemoveVolumeAsync(ContainerEngine engine, ContainerVolume volume, CancellationToken cancellationToken = default);

  /// <summary>
  /// Removes images that have no name and are not used
  /// </summary>
  /// <returns>The output of the engine</returns>
  Task<string> PruneImagesAsync(ContainerEngine engine, CancellationToken cancellationToken = default);

  /// <summary>
  /// Downloads an image, or its newest version
  /// </summary>
  Task<BackgroundJob> PullImageAsync(ContainerEngine engine, string name, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns the command for a shell in a container, to be used in a terminal
  /// </summary>
  string GetShellCommand(ContainerEngine engine, Container container);
}
