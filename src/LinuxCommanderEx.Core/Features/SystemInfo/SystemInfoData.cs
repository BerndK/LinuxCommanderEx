namespace LinuxCommanderEx.Core.Features.SystemInfo;

/// <summary>
/// The parts of the system information that are loaded independently of each other
/// </summary>
[Flags]
public enum SystemInfoParts
{
  None = 0,
  Hostname = 1 << 0,
  Uptime = 1 << 1,
  Versions = 1 << 2,
  ToolVersions = 1 << 3,
  CpuUsage = 1 << 4,
  Memory = 1 << 5,
  Disks = 1 << 6,
  NetworkInterfaces = 1 << 7,
  TopProcesses = 1 << 8,
  IpAddresses = 1 << 9
}

/// <summary>
/// System information data
/// </summary>
public class SystemInfoData
{
  /// <summary>
  /// The parts whose loading has ended. A part that could not be loaded is included, but has no data.
  /// </summary>
  public SystemInfoParts LoadedParts { get; set; }

  public string Hostname { get; set; } = string.Empty;
  public string Uptime { get; set; } = string.Empty;
  /// <summary>Versions of the distribution and the kernel</summary>
  public List<VersionInfo>? Versions { get; set; }
  /// <summary>Versions of installed programs</summary>
  public List<VersionInfo>? ToolVersions { get; set; }
  public double CpuUsage { get; set; }
  public MemoryInfo Memory { get; set; } = new();
  public List<DiskInfo>? Disks { get; set; }
  public List<NetworkInfo>? NetworkInterfaces { get; set; }
  public List<ProcessInfo>? TopProcessesByCpu { get; set; }
  public List<ProcessInfo>? TopProcessesByMemory { get; set; }
  public List<IpAddressInfo>? IpAddresses { get; set; }
}

/// <summary>
/// Version of the distribution, the kernel or an installed program
/// </summary>
public class VersionInfo
{
  public string Name { get; set; } = string.Empty;
  public string Version { get; set; } = string.Empty;
}

public class MemoryInfo
{
  public long Total { get; set; }
  public long Used { get; set; }
  public long Free { get; set; }
  public double UsagePercent => Total > 0 ? (double)Used / Total * 100 : 0;
}

public class DiskInfo
{
  public string Filesystem { get; set; } = string.Empty;
  public string Type { get; set; } = string.Empty;
  public string Size { get; set; } = string.Empty;
  public string Used { get; set; } = string.Empty;
  public string Available { get; set; } = string.Empty;
  public string UsePercent { get; set; } = string.Empty;
  public string MountPoint { get; set; } = string.Empty;
}

public class NetworkInfo
{
  public string Interface { get; set; } = string.Empty;
  public long RxBytes { get; set; }
  public long TxBytes { get; set; }
}

public class ProcessInfo
{
  public string Pid { get; set; } = string.Empty;
  public string User { get; set; } = string.Empty;
  public string CpuPercent { get; set; } = string.Empty;
  public string MemPercent { get; set; } = string.Empty;
  public string Command { get; set; } = string.Empty;
}

public class IpAddressInfo
{
  public string Interface { get; set; } = string.Empty;
  public string Address { get; set; } = string.Empty;
}
