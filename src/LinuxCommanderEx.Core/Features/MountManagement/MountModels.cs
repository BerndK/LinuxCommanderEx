using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.MountManagement;

/// <summary>
/// Defines where a mount comes from
/// </summary>
public enum MountOrigin
{
  /// <summary>Mounted by a command or a program, lost after a reboot</summary>
  Temporary,

  /// <summary>Defined in /etc/fstab</summary>
  Fstab,

  /// <summary>Defined in a systemd unit file</summary>
  SystemdUnit,

  /// <summary>Mounted on access</summary>
  Automount
}

public enum MountState
{
  Mounted,
  NotMounted,

  /// <summary>Mounted, but not as defined in /etc/fstab</summary>
  Different
}

/// <summary>
/// The data that defines a mount
/// </summary>
/// <param name="Source">Device, UUID=..., LABEL=..., network share or folder</param>
/// <param name="Target">Folder that shows the content</param>
/// <param name="FsType">Filesystem type, or auto</param>
/// <param name="Options">Options that are separated by commas</param>
/// <param name="Dump">Whether the dump command saves the filesystem</param>
/// <param name="Pass">Order of the check at boot; 0 for no check</param>
public record MountData(string Source, string Target, string FsType, string Options, int Dump = 0, int Pass = 0)
{
  public IReadOnlyList<string> OptionList => Options.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// A line of /etc/fstab
/// </summary>
public record FstabEntry(MountData Data, int LineIndex, string RawLine)
{
  public bool IsSwap => Data.FsType == "swap";
}

/// <summary>
/// A mount that is active, defined in /etc/fstab, or both
/// </summary>
public record MountEntry
{
  /// <summary>Identifies the mount, as several may use the same target</summary>
  public string Id { get; init; } = string.Empty;

  /// <summary>The active mount; null if it is not mounted</summary>
  public MountData? Active { get; init; }

  public FstabEntry? Fstab { get; init; }
  public string Propagation { get; init; } = string.Empty;
  public string Uuid { get; init; } = string.Empty;
  public string Label { get; init; } = string.Empty;
  public MountOrigin Origin { get; init; }
  public MountState State { get; init; }

  /// <summary>Path of the systemd unit file, if there is one</summary>
  public string UnitFile { get; init; } = string.Empty;

  /// <summary>Whether it is a virtual filesystem that belongs to the system</summary>
  public bool IsSystem { get; init; }

  public MountData Data => Active ?? Fstab!.Data;
  public string Target => Data.Target;
  public bool IsMounted => Active is not null;
  public bool IsSwap => Fstab?.IsSwap == true;

  /// <summary>Whether it is a folder that is shown at another place, not a filesystem of its own</summary>
  public bool IsBind => Active is { FsType: not "btrfs" } active && active.Source.EndsWith(']');
}

/// <summary>
/// All mounts, and the content of /etc/fstab they were read from
/// </summary>
public record MountOverview(IReadOnlyList<MountEntry> Mounts, string Fstab);

/// <summary>
/// Data that may be slow to read, e.g. from a network filesystem
/// </summary>
/// <param name="Usage">Size and usage as text; empty if not available</param>
/// <param name="Folder">The target folder</param>
public record MountDetails(string Usage, FolderInfo Folder);

/// <summary>
/// A device that can be mounted
/// </summary>
public record BlockDevice(string Path, string FsType, string Size, string Label, string Uuid, string MountPoint)
{
  /// <summary>The name that stays the same after a reboot</summary>
  public string StableSource => Uuid.Length > 0 ? $"UUID={Uuid}" : Path;
}

/// <summary>
/// User and password for a Windows share
/// </summary>
public record CifsCredentials(string Username, string Password, string Domain = "");

/// <summary>
/// A mount to add
/// </summary>
/// <param name="Data">The mount</param>
/// <param name="MountNow">Whether to mount it</param>
/// <param name="FstabChange">The new content of /etc/fstab, or null for a temporary mount</param>
/// <param name="NewFolder">Set if the target has to be created</param>
public record NewMount(MountData Data, bool MountNow, FileChange? FstabChange, FolderPermissions? NewFolder);

/// <summary>
/// The target is in use
/// </summary>
public class MountBusyException(string target, IReadOnlyList<string> processes)
  : InvalidOperationException($"{target} is in use" + (processes.Count > 0 ? $" by:\n{string.Join('\n', processes)}" : "."))
{
  public IReadOnlyList<string> Processes { get; } = processes;
}
