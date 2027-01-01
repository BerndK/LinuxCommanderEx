namespace LinuxCommanderEx.Core.Features.ServiceManagement;

/// <summary>
/// Systemd unit types
/// </summary>
public enum UnitType
{
  Service,
  Timer,
  Socket,
  Mount,
  Automount,
  Swap,
  Target,
  Device,
  Path,
  Scope,
  Slice
}

/// <summary>
/// Systemd unit information
/// </summary>
public record SystemdUnit
{
  public string Name { get; init; } = string.Empty;

  /// <summary>Empty if systemd has not loaded the unit, because nothing needs it</summary>
  public string LoadState { get; init; } = string.Empty;
  public string ActiveState { get; init; } = string.Empty;
  public string SubState { get; init; } = string.Empty;

  /// <summary>Whether the unit starts at boot, e.g. enabled, disabled, static or masked. Empty if there is no unit file.</summary>
  public string EnabledState { get; init; } = string.Empty;
  public string Description { get; init; } = string.Empty;
  public UnitType Type { get; init; }

  public bool IsFailed => ActiveState == "failed";
}

/// <summary>
/// Detailed service status information
/// </summary>
public record ServiceStatus
{
  public string Name { get; init; } = string.Empty;
  public string LoadState { get; init; } = string.Empty;
  public string ActiveState { get; init; } = string.Empty;
  public string SubState { get; init; } = string.Empty;
  public string EnabledState { get; init; } = string.Empty;
  public string Description { get; init; } = string.Empty;
  public string UnitFile { get; init; } = string.Empty;
  public string ActiveSince { get; init; } = string.Empty;

  /// <summary>Result of the last run, e.g. success or exit-code. Empty for units without processes.</summary>
  public string Result { get; init; } = string.Empty;

  /// <summary>Null if no process is running</summary>
  public int? MainPid { get; init; }

  /// <summary>Null if it is not measured</summary>
  public long? MemoryBytes { get; init; }

  /// <summary>Null if it is not measured</summary>
  public TimeSpan? CpuTime { get; init; }
  public List<string> RecentLogs { get; init; } = new();
}
