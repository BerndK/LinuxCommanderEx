using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.Network;

/// <summary>
/// Implementation of the network service, based on ip and ss
/// </summary>
public partial class NetworkService(ICommandExecutor executor, ILogger<NetworkService> logger) : INetworkService
{
  private static readonly string StateScript =
    $"""
     {OutputSections.Start("addresses")}
     ip -j -s addr show || exit 1
     {OutputSections.Start("routes4")}
     ip -j -4 route show
     {OutputSections.Start("routes6")}
     ip -j -6 route show 2> /dev/null
     {OutputSections.Start("ports")}
     $s ss -H -tulpn
     {OutputSections.Start("resolvconf")}
     cat /etc/resolv.conf 2> /dev/null
     {OutputSections.Start("resolvectl")}
     resolvectl status --no-pager 2> /dev/null
     exit 0
     """;

  [GeneratedRegex(@"^[A-Za-z0-9_:][A-Za-z0-9_.:%-]*\z")]
  private static partial Regex HostRegex();

  [GeneratedRegex("""\("(?<name>[^"]*)",pid=(?<pid>\d+)""")]
  private static partial Regex ProcessRegex();

  public async Task<NetworkState> GetStateAsync(CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Reading the state of the network");
    var output = await executor.ExecuteOrThrowAsync(StateScript, "Failed to read the state of the network",
      ScriptOptions.RootOptional with { RequiredTool = "ip" }, cancellationToken);
    var sections = OutputSections.Parse(output);
    return new NetworkState(
      ParseInterfaces(sections.Get("addresses")),
      [.. ParseRoutes(sections.Get("routes4"), false), .. ParseRoutes(sections.Get("routes6"), true)],
      ParsePorts(sections.Get("ports")),
      ParseDns(sections.Get("resolvconf"), sections.Get("resolvectl")));
  }

  /// <returns>An error message, or null if it is a valid name or address</returns>
  public static string? ValidateHost(string host) => HostRegex().IsMatch(host) ? null : "Enter a host name or an IP address.";

  public async Task<string> PingAsync(string host, CancellationToken cancellationToken = default)
  {
    CheckHost(host);
    var result = await executor.ExecuteAsync($"ping -c 4 -w 10 -- {ShellHelper.Quote(host)} 2>&1",
      ScriptOptions.NoRoot with { RequiredTool = "ping" }, cancellationToken);
    return result.StandardOutput.Trim() is { Length: > 0 } output ? output : ShellScript.GetOutput(result, "Failed to ping");
  }

  public async Task<string> LookupAsync(string host, CancellationToken cancellationToken = default)
  {
    CheckHost(host);
    // For an address, "hosts" returns the name, but "ahosts" only the address itself
    var database = IPAddress.TryParse(host, out _) ? "hosts" : "ahosts";
    var result = await executor.ExecuteAsync($"getent {database} {ShellHelper.Quote(host)}",
      ScriptOptions.NoRoot with { RequiredTool = "getent" }, cancellationToken);
    if (result.ExitCode == 2) return $"{host} was not found.";

    // Each address is printed once for each type of socket
    var lines = OutputSections.SplitLines(ShellScript.GetOutput(result, $"Failed to look up {host}"))
      .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
      .Select(p => database == "hosts" ? string.Join("  ", p) : p[0])
      .Distinct();
    return string.Join('\n', lines);
  }

  private static void CheckHost(string host)
  {
    if (ValidateHost(host) is { } error) throw new ArgumentException(error, nameof(host));
  }

  private static List<NetworkInterface> ParseInterfaces(string json)
  {
    using var document = ParseArray(json);
    return document.RootElement.EnumerateArray().Where(i => GetText(i, "ifname").Length > 0).Select(i =>
    {
      var addresses = i.TryGetProperty("addr_info", out var list) && list.ValueKind == JsonValueKind.Array
        ? list.EnumerateArray().Where(a => GetText(a, "local").Length > 0)
          .Select(a => (Family: GetText(a, "family"), Text: $"{GetText(a, "local")}/{GetText(a, "prefixlen")}")).ToList()
        : [];
      // Old versions only have the names stats and stats64, depending on the kernel
      var hasStatistics = i.TryGetProperty("stats64", out var statistics) || i.TryGetProperty("stats", out statistics);
      return new NetworkInterface(GetText(i, "ifname"), GetText(i, "operstate"),
        addresses.Where(a => a.Family == "inet").Select(a => a.Text).ToList(),
        addresses.Where(a => a.Family == "inet6").Select(a => a.Text).ToList(),
        GetText(i, "address"), (int)GetNumber(i, "mtu"),
        hasStatistics ? GetBytes(statistics, "rx") : 0, hasStatistics ? GetBytes(statistics, "tx") : 0);
    }).ToList();

    static long GetBytes(JsonElement statistics, string direction) =>
      statistics.TryGetProperty(direction, out var values) ? GetNumber(values, "bytes") : 0;
  }

  private static List<NetworkRoute> ParseRoutes(string json, bool isIPv6)
  {
    using var document = ParseArray(json);
    return document.RootElement.EnumerateArray().Where(r => GetText(r, "dst").Length > 0).Select(r =>
    {
      // Routes with several gateways
      var hops = r.TryGetProperty("nexthops", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : [];
      return new NetworkRoute(GetText(r, "dst"),
        hops.Count > 0 ? string.Join(", ", hops.Select(h => GetText(h, "gateway"))) : GetText(r, "gateway"),
        hops.Count > 0 ? string.Join(", ", hops.Select(h => GetText(h, "dev")).Distinct()) : GetText(r, "dev"),
        GetText(r, "prefsrc"), GetText(r, "protocol"), (int)GetNumber(r, "metric"), isIPv6);
    }).ToList();
  }

  private static JsonDocument ParseArray(string json) => JsonDocument.Parse(json.TrimStart().StartsWith('[') ? json : "[]");

  private static string GetText(JsonElement element, string name) =>
    element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : string.Empty;

  private static long GetNumber(JsonElement element, string name) =>
    long.TryParse(GetText(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

  /// <summary>
  /// Parses lines like: tcp LISTEN 0 128 127.0.0.1:631 0.0.0.0:* users:(("cupsd",pid=812,fd=7))
  /// </summary>
  private static List<OpenPort> ParsePorts(string output) =>
    OutputSections.SplitLines(output)
      .Select(l => l.Split(' ', 7, StringSplitOptions.RemoveEmptyEntries))
      .Where(p => p.Length >= 6)
      .SelectMany(p =>
      {
        var separator = p[4].LastIndexOf(':');
        if (separator < 0 || !int.TryParse(p[4][(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port)) return [];

        var address = p[4][..separator].Trim('[', ']').Split('%')[0];
        if (address is "0.0.0.0" or "::")
          address = address == "::" ? "* (IPv6)" : "*";
        // A process may have opened the port several times
        var processes = ProcessRegex().Matches(p.ElementAtOrDefault(6) ?? string.Empty)
          .Select(m => (Name: m.Groups["name"].Value, Pid: int.Parse(m.Groups["pid"].Value, CultureInfo.InvariantCulture)))
          .DistinctBy(x => x.Name).ToList();
        return processes.Count == 0
          ? [new OpenPort(p[0], address, port, string.Empty, null)]
          : processes.Select(x => new OpenPort(p[0], address, port, x.Name, x.Pid));
      })
      .Distinct()
      .OrderBy(p => p.Port).ThenBy(p => p.Protocol).ThenBy(p => p.Address, StringComparer.Ordinal)
      .ToList();

  private static DnsState ParseDns(string resolvConf, string resolvectl)
  {
    var lines = OutputSections.SplitLines(resolvConf).Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToList();
    var servers = lines.Where(p => p[0] == "nameserver" && p.Length > 1).Select(p => p[1]).ToList();
    var domains = lines.Where(p => p[0] is "search" or "domain").SelectMany(p => p.Skip(1)).Distinct().ToList();
    var details = $"/etc/resolv.conf:\n{resolvConf.Trim()}" + (resolvectl.Trim().Length > 0 ? $"\n\nresolvectl status:\n{resolvectl.Trim()}" : string.Empty);
    return new DnsState(servers, domains, details);
  }
}
