using System.Net;
using System.Net.Sockets;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Finds the full names of hosts
/// </summary>
public static class HostNames
{
  private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

  /// <summary>
  /// Whether this is a host name without a domain, e.g. "server". Its lookup can take more than a second, because the
  /// system may try several domains and protocols.
  /// </summary>
  public static bool IsShortName(string host) =>
    host.Length > 0 && !host.Contains('.') && !IPAddress.TryParse(host, out _)
    && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase);

  /// <summary>
  /// Returns the full name of a host, e.g. "server.fritz.box" for "server"
  /// </summary>
  /// <param name="host">The host name</param>
  /// <param name="lookup">Replaces the DNS lookup in tests</param>
  /// <returns>Null if the name is not short, or if no full name with the same address was found in time</returns>
  public static async Task<string?> FindFullNameAsync(string host, Func<string, CancellationToken, Task<IPHostEntry>>? lookup = null)
  {
    if (!IsShortName(host)) return null;

    lookup ??= Dns.GetHostEntryAsync;
    using var timeout = new CancellationTokenSource(Timeout);
    try
    {
      var entry = await lookup(host, timeout.Token).WaitAsync(timeout.Token);
      var fullName = entry.HostName.TrimEnd('.');
      // An alias or another name of the same address may be intended for something else
      if (!fullName.StartsWith(host + ".", StringComparison.OrdinalIgnoreCase)) return null;

      var fullEntry = await lookup(fullName, timeout.Token).WaitAsync(timeout.Token);
      return fullEntry.AddressList.Intersect(entry.AddressList).Any() ? fullName : null;
    }
    catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
    {
      return null;
    }
  }
}
