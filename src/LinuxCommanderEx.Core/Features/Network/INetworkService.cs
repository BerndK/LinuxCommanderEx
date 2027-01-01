namespace LinuxCommanderEx.Core.Features.Network;

/// <summary>
/// Service for showing and testing the network
/// </summary>
public interface INetworkService
{
  Task<NetworkState> GetStateAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Pings another system from the managed one
  /// </summary>
  /// <returns>The output, also if there is no answer</returns>
  Task<string> PingAsync(string host, CancellationToken cancellationToken = default);

  /// <summary>
  /// Finds the addresses of a name, or the name of an address, like the programs of the managed system do
  /// </summary>
  Task<string> LookupAsync(string host, CancellationToken cancellationToken = default);
}
