using LinuxCommanderEx.Core.Features.Logs;
using LinuxCommanderEx.Core.Features.Packages;

namespace LinuxCommanderEx.Core.Features.Dashboard;

/// <summary>
/// Usage of a filesystem in bytes
/// </summary>
/// <param name="MountPoint">The folder that shows the filesystem</param>
/// <param name="Type">Type, e.g. ext4</param>
/// <param name="Size">Size that can be used, without the space that is reserved for root</param>
/// <param name="Used">Used space</param>
public record FilesystemUsage(string MountPoint, string Type, long Size, long Used)
{
  public double Percent => Size > 0 ? 100.0 * Used / Size : 0;
}

/// <summary>
/// Health of a system. Parts that could not be read are null.
/// </summary>
public record SystemHealth
{
  public string HostName { get; init; } = string.Empty;
  public TimeSpan Uptime { get; init; }

  /// <summary>Usage of all processor cores together</summary>
  public double? CpuPercent { get; init; }
  public int Cores { get; init; }

  /// <summary>Average number of processes that want to run, for 1, 5 and 15 minutes</summary>
  public string Load { get; init; } = string.Empty;

  public long MemoryTotal { get; init; }

  /// <summary>Memory that is not available for programs. Caches are not included.</summary>
  public long MemoryUsed { get; init; }
  public long SwapTotal { get; init; }
  public long SwapUsed { get; init; }
  public IReadOnlyList<FilesystemUsage> Filesystems { get; init; } = [];

  /// <summary>Null without systemd</summary>
  public IReadOnlyList<string>? FailedUnits { get; init; }

  /// <summary>The last errors of this day; null if the journal cannot be read</summary>
  public IReadOnlyList<LogEntry>? Errors { get; init; }

  public double MemoryPercent => MemoryTotal > 0 ? 100.0 * MemoryUsed / MemoryTotal : 0;
  public double SwapPercent => SwapTotal > 0 ? 100.0 * SwapUsed / SwapTotal : 0;
}

/// <param name="Updates">Null if they could not be read</param>
/// <param name="IsRebootRequired">Null if it could not be found out</param>
public record MaintenanceState(PackageUpdates? Updates, bool? IsRebootRequired);

public enum Severity
{
  Critical,
  Warning,
  Info
}

/// <summary>
/// Where the cause of a problem can be found
/// </summary>
public enum HealthArea
{
  Processor,
  Memory,
  Filesystem,
  Service,
  Updates,
  Reboot,
  Log
}

/// <summary>
/// Something an administrator should look at
/// </summary>
/// <param name="Severity">Importance</param>
/// <param name="Area">Kind of the problem</param>
/// <param name="Subject">What is affected, e.g. the name of a unit or a mount point</param>
/// <param name="Text">Description</param>
public record HealthIssue(Severity Severity, HealthArea Area, string Subject, string Text);
