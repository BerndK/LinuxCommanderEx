namespace LinuxCommanderEx.Core.Features.ServerOverview;

/// <summary>
/// Service for the health of all stored systems
/// </summary>
public interface IServerOverviewService
{
  /// <summary>
  /// Returns the local system, if it can be managed, and the stored systems without connecting to them
  /// </summary>
  IReadOnlyList<ServerStatus> GetServers();

  /// <summary>
  /// Connects to the systems at the same time and reads their health. A system that is not available does not affect the others.
  /// </summary>
  /// <param name="servers">The systems</param>
  /// <param name="onProgress">Called for each new state, one call at a time but from any thread. The number is the index of the system.</param>
  /// <param name="cancellationToken">Cancels reading and closes the connections</param>
  Task LoadAsync(IReadOnlyList<ServerStatus> servers, Action<int, ServerStatus> onProgress, CancellationToken cancellationToken = default);
}
