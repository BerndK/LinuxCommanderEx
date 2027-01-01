namespace LinuxCommanderEx.Core.Features.Network;

/// <param name="Name">Name, e.g. eth0</param>
/// <param name="State">State, e.g. UP or DOWN. Virtual interfaces are often UNKNOWN.</param>
/// <param name="IPv4">Addresses with their prefix length</param>
/// <param name="IPv6">Addresses with their prefix length</param>
/// <param name="MacAddress">Hardware address, may be empty</param>
/// <param name="Mtu">Maximum size of a packet</param>
/// <param name="ReceivedBytes">Received data since the start of the system</param>
/// <param name="SentBytes">Sent data since the start of the system</param>
public record NetworkInterface(string Name, string State, IReadOnlyList<string> IPv4, IReadOnlyList<string> IPv6, string MacAddress,
  int Mtu, long ReceivedBytes, long SentBytes);

/// <param name="Destination">Network, or "default"</param>
/// <param name="Gateway">Empty if the network is connected directly</param>
/// <param name="Interface">Name of the interface</param>
/// <param name="Source">Own address for this route, may be empty</param>
/// <param name="Protocol">What has created the route, e.g. kernel, dhcp or static</param>
/// <param name="Metric">The route with the lowest value is used</param>
/// <param name="IsIPv6">Whether it is a route for IPv6</param>
public record NetworkRoute(string Destination, string Gateway, string Interface, string Source, string Protocol, int Metric, bool IsIPv6);

/// <summary>
/// A port that accepts connections or packets
/// </summary>
/// <param name="Protocol">tcp or udp</param>
/// <param name="Address">Own address, or * for all</param>
/// <param name="Port">Number of the port</param>
/// <param name="Process">Name of the process; empty if it is not known, e.g. without root</param>
/// <param name="Pid">Number of the process, or null</param>
public record OpenPort(string Protocol, string Address, int Port, string Process, int? Pid)
{
  /// <summary>Whether only programs on the same system can connect</summary>
  public bool IsLocalOnly => Address.StartsWith("127.") || Address == "::1";
}

/// <param name="Servers">Addresses of the name servers</param>
/// <param name="SearchDomains">Domains that are added to short names</param>
/// <param name="Details">Complete output of the system, for reading</param>
public record DnsState(IReadOnlyList<string> Servers, IReadOnlyList<string> SearchDomains, string Details);

public record NetworkState(IReadOnlyList<NetworkInterface> Interfaces, IReadOnlyList<NetworkRoute> Routes, IReadOnlyList<OpenPort> Ports, DnsState Dns);
