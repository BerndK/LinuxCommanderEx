using System.Globalization;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.SystemInfo;

/// <summary>
/// Implementation of system information service
/// </summary>
public class SystemInfoService : ISystemInfoService
{
  /// <summary>
  /// Prints a line "name: version" for the distribution, the kernel and the C library. Missing files are skipped.
  /// </summary>
  private const string VersionScript = """
    print_version() { [ -z "$2" ] || printf '%s: %s\n' "$1" "$2"; }

    for file in /etc/os-release /usr/lib/os-release; do
      [ -r "$file" ] || continue
      (
        unset PRETTY_NAME NAME VERSION VERSION_ID VARIANT BUILD_ID
        . "$file"
        print_version 'Distribution' "${PRETTY_NAME:-$NAME}"
        print_version 'Version' "${VERSION:-$VERSION_ID}"
        print_version 'Variant' "$VARIANT"
        print_version 'Build' "$BUILD_ID"
      )
      break
    done
    # These contain the point release, which is often missing in os-release
    # Derived distributions like Ubuntu have a name like "bookworm/sid" there, which would be misleading
    print_version 'Debian version' "$(grep -m 1 '^[0-9]' /etc/debian_version 2> /dev/null)"
    [ ! -r /etc/redhat-release ] || print_version 'Red Hat release' "$(head -n 1 /etc/redhat-release)"

    print_version 'Kernel' "$(uname -r)"
    print_version 'Kernel build' "$(uname -v)"
    print_version 'Architecture' "$(uname -m)"

    libc=$(getconf GNU_LIBC_VERSION 2> /dev/null)
    # musl has no version option, but prints its version with the usage
    [ -n "$libc" ] || libc=$(ldd 2>&1 | sed -n 's/^Version /musl /p')
    print_version 'C library' "$libc"
    """;

  /// <summary>
  /// Prints a line "name: version" for each installed program. Some programs need a long time to start
  /// (e.g. pveversion and dnf), so all are started at once. The number restores the order of the lines.
  /// </summary>
  private const string ToolVersionScript = """
    tool_version() {
      number=$((number + 1))
      (
        name=$1; shift
        command -v "$1" > /dev/null || exit 0
        version=$("$@" 2> /dev/null | head -n 1)
        [ -z "$version" ] || printf '%s %s: %s\n' "$number" "$name" "$version"
      ) &
    }
    # ssh prints its version to the standard error
    ssh_version() { ! command -v ssh > /dev/null || ssh -V 2>&1; }

    {
    number=0
    tool_version 'Proxmox VE' pveversion
    tool_version 'systemd' systemctl --version
    tool_version 'Bash' bash --version
    tool_version 'OpenSSL' openssl version
    tool_version 'OpenSSH' ssh_version
    tool_version 'sudo' sudo -V
    tool_version 'APT' apt-get --version
    tool_version 'DNF' dnf --version
    tool_version 'Zypper' zypper --version
    tool_version 'Pacman' pacman -Q pacman
    tool_version 'apk' apk --version
    tool_version 'Btrfs' btrfs --version
    tool_version 'Snapper' snapper --version
    tool_version 'Samba' smbd --version
    wait
    } | sort -n | cut -d ' ' -f 2-
    """;

  private const string DistributionScript = """
    unset PRETTY_NAME NAME
    for file in /etc/os-release /usr/lib/os-release; do
      [ -r "$file" ] || continue
      . "$file"
      break
    done
    name=${PRETTY_NAME:-$NAME}
    [ -n "$name" ] || { echo 'os-release is missing or has no name' >&2; exit 1; }
    printf '%s\n' "$name"
    """;

  private readonly ICommandExecutor _executor;
  private readonly ILogger<SystemInfoService> _logger;

  public SystemInfoService(ICommandExecutor executor, ILogger<SystemInfoService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<SystemInfoData> GetSystemInfoAsync(Action<SystemInfoData>? onProgress = null, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving system information");
    var data = new SystemInfoData();

    var loads = new[]
    {
      TryLoadAsync(SystemInfoParts.Hostname, LoadHostnameAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.Uptime, LoadUptimeAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.Versions, LoadVersionsAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.ToolVersions, LoadToolVersionsAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.CpuUsage, LoadCpuUsageAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.Memory, LoadMemoryInfoAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.Disks, LoadDiskInfoAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.NetworkInterfaces, LoadNetworkInfoAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.TopProcesses, LoadTopProcessesAsync(data, cancellationToken)),
      TryLoadAsync(SystemInfoParts.IpAddresses, LoadIpAddressesAsync(data, cancellationToken))
    };

    await foreach (var load in Task.WhenEach(loads))
    {
      // Unexpected errors, e.g. a failed connection, are thrown below as soon as all commands have ended
      if (!load.IsCompletedSuccessfully) continue;

      data.LoadedParts |= load.Result.Part;
      onProgress?.Invoke(data);
    }

    var errors = (await Task.WhenAll(loads)).Select(r => r.Error).ToList();

    // If nothing works, the reason is not a missing command
    if (errors.All(e => e is not null))
      throw errors[0]!;

    _logger.LogInformation("System information retrieved, {Failed} of {Total} parts are missing", errors.Count(e => e is not null), errors.Count);
    return data;
  }

  public async Task<string> GetDistributionAsync(CancellationToken cancellationToken = default)
  {
    var output = await _executor.ExecuteOrThrowAsync(DistributionScript, "Failed to read the distribution", cancellationToken: cancellationToken);
    return output.Trim();
  }

  /// <summary>
  /// Waits for a part of the information. It stays empty if its command fails, e.g. because it is not installed.
  /// </summary>
  /// <returns>The part and its error, or null</returns>
  private async Task<(SystemInfoParts Part, CommandException? Error)> TryLoadAsync(SystemInfoParts part, Task load)
  {
    try
    {
      await load;
      return (part, null);
    }
    catch (CommandException ex)
    {
      _logger.LogWarning("Part of the system information is missing: {Error}", ex.Message);
      return (part, ex);
    }
  }

  /// <summary>
  /// Loads hostname information
  /// </summary>
  private async Task LoadHostnameAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync("hostname", "Failed to read the hostname", cancellationToken: cancellationToken);
    data.Hostname = output.Trim();
  }

  /// <summary>
  /// Loads uptime information
  /// </summary>
  private async Task LoadUptimeAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync("uptime -p", "Failed to read the uptime", cancellationToken: cancellationToken);
    data.Uptime = output.Trim();
  }

  /// <summary>
  /// Loads the versions of the distribution and the kernel
  /// </summary>
  private async Task LoadVersionsAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    data.Versions = await _executor.ExecuteAndParseAsync<VersionInfo>(
      VersionScript,
      @"^(?<Name>[^:]+): (?<Version>.+)$",
      "Failed to read the versions", cancellationToken: cancellationToken);
  }

  /// <summary>
  /// Loads the versions of important programs
  /// </summary>
  private async Task LoadToolVersionsAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    data.ToolVersions = await _executor.ExecuteAndParseAsync<VersionInfo>(
      ToolVersionScript,
      @"^(?<Name>[^:]+): (?<Version>.+)$",
      "Failed to read the versions of the programs", cancellationToken: cancellationToken);
  }

  /// <summary>
  /// Loads CPU usage information
  /// </summary>
  private async Task LoadCpuUsageAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync(
      "top -bn1 | grep 'Cpu(s)' | sed 's/.*, *\\([0-9.]*\\)%* id.*/\\1/' | awk '{print 100 - $1}'",
      "Failed to read the CPU usage", cancellationToken: cancellationToken);

    if (double.TryParse(output.Trim(), CultureInfo.InvariantCulture, out var cpuUsage))
    {
      data.CpuUsage = cpuUsage;
    }
  }

  /// <summary>
  /// Loads memory information
  /// </summary>
  private async Task LoadMemoryInfoAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync("free -b | grep Mem", "Failed to read the memory usage", cancellationToken: cancellationToken);
    var parts = output.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    if (parts.Length >= 3)
    {
      data.Memory = new MemoryInfo
      {
        Total = long.TryParse(parts[1], out var total) ? total : 0,
        Used = long.TryParse(parts[2], out var used) ? used : 0,
        Free = long.TryParse(parts[3], out var free) ? free : 0
      };
    }
  }

  /// <summary>
  /// Loads disk information
  /// </summary>
  private async Task LoadDiskInfoAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var disks = await _executor.ExecuteAndParseAsync<DiskInfo>(
      //'tail -n +2' skips header line
      "df -hT | tail -n +2",
      @"^(?<Filesystem>\S+)\s+(?<Type>\S+)\s+(?<Size>\S+)\s+(?<Used>\S+)\s+(?<Available>\S+)\s+(?<UsePercent>\S+)\s+(?<MountPoint>.+)$",
      "Failed to read the disk usage", cancellationToken: cancellationToken);

    data.Disks = disks;
  }

  /// <summary>
  /// Loads network interface information
  /// </summary>
  private async Task LoadNetworkInfoAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync("cat /proc/net/dev | tail -n +3", "Failed to read the network interfaces", cancellationToken: cancellationToken);
    var networks = new List<NetworkInfo>();

    foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
    {
      var parts = line.Split(':', StringSplitOptions.RemoveEmptyEntries);
      if (parts.Length < 2) continue;

      var iface = parts[0].Trim();
      var stats = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);

      if (stats.Length >= 9)
      {
        networks.Add(new NetworkInfo
        {
          Interface = iface,
          RxBytes = long.TryParse(stats[0], out var rx) ? rx : 0,
          TxBytes = long.TryParse(stats[8], out var tx) ? tx : 0
        });
      }
    }

    data.NetworkInterfaces = networks;
  }

  /// <summary>
  /// Loads top processes by CPU and memory
  /// </summary>
  private async Task LoadTopProcessesAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var topByCpu = await _executor.ExecuteAndParseAsync<ProcessInfo>(
      "ps aux --sort=-%cpu | head -n 6 | tail -n 5",
      @"^(?<User>\S+)\s+(?<Pid>\d+)\s+(?<CpuPercent>\S+)\s+(?<MemPercent>\S+)\s+\S+\s+\S+\s+\S+\s+\S+\s+\S+\s+\S+\s+(?<Command>.+)$",
      "Failed to list the processes", cancellationToken: cancellationToken);

    var topByMem = await _executor.ExecuteAndParseAsync<ProcessInfo>(
      "ps aux --sort=-%mem | head -n 6 | tail -n 5",
      @"^(?<User>\S+)\s+(?<Pid>\d+)\s+(?<CpuPercent>\S+)\s+(?<MemPercent>\S+)\s+\S+\s+\S+\s+\S+\s+\S+\s+\S+\s+\S+\s+(?<Command>.+)$",
      "Failed to list the processes", cancellationToken: cancellationToken);

    data.TopProcessesByCpu = topByCpu;
    data.TopProcessesByMemory = topByMem;
  }

  /// <summary>
  /// Loads IP addresses
  /// </summary>
  private async Task LoadIpAddressesAsync(SystemInfoData data, CancellationToken cancellationToken)
  {
    var ipAddresses = await _executor.ExecuteAndParseAsync<IpAddressInfo>(
      "ip -4 addr show | grep inet | grep -v '127.0.0.1'",
      @"^\s+inet\s+(?<Address>\S+)\s+.*\s+(?<Interface>\S+)$",
      "Failed to read the IP addresses", cancellationToken: cancellationToken);

    data.IpAddresses = ipAddresses;
  }
}
