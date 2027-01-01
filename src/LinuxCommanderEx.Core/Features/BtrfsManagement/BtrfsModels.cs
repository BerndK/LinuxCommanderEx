namespace LinuxCommanderEx.Core.Features.BtrfsManagement;

/// <summary>
/// Btrfs filesystem information
/// </summary>
public record BtrfsFilesystem
{
  /// <summary>Empty if the filesystem has no label</summary>
  public string Label { get; init; } = string.Empty;
  public string Uuid { get; init; } = string.Empty;
  public int TotalDevices { get; init; }
  public string Used { get; init; } = string.Empty;
  public List<string> Devices { get; init; } = new();

  /// <summary>Empty if the filesystem is not mounted</summary>
  public List<BtrfsMount> Mounts { get; init; } = new();
}

/// <summary>
/// A place where a Btrfs filesystem is mounted
/// </summary>
/// <param name="Target">The mount point</param>
/// <param name="Root">The path inside the filesystem that is mounted there, e.g. /@home</param>
public record BtrfsMount(string Target, string Root);

/// <summary>
/// Btrfs subvolume information. Snapshots are subvolumes, too.
/// </summary>
public record BtrfsSubvolume
{
  /// <summary>Id of the root of the filesystem, which always exists and cannot be deleted</summary>
  public const string TopLevelId = "5";

  public string Id { get; init; } = string.Empty;
  public string ParentId { get; init; } = string.Empty;

  /// <summary>Path inside the filesystem, without a leading slash. Empty for the top level.</summary>
  public string Path { get; init; } = string.Empty;

  /// <summary>Path in the directory tree of the system, or null if the subvolume is not mounted there</summary>
  public string? MountedPath { get; init; }
  public bool IsSnapshot { get; init; }
  public bool IsReadOnly { get; init; }

  /// <summary>Only set for snapshots</summary>
  public string CreationTime { get; init; } = string.Empty;

  public bool IsTopLevel => Id == TopLevelId;
}

/// <summary>
/// Btrfs disk usage information
/// </summary>
public record BtrfsDiskUsage
{
  public string DeviceSize { get; init; } = string.Empty;
  public string Unallocated { get; init; } = string.Empty;
  public string Used { get; init; } = string.Empty;

  /// <summary>Estimated free space</summary>
  public string Free { get; init; } = string.Empty;
  public List<BtrfsAllocation> Allocations { get; init; } = new();
}

/// <summary>
/// Space that is allocated for a type of data
/// </summary>
/// <param name="Type">Data, Metadata or System</param>
/// <param name="Profile">Redundancy, e.g. single, DUP or RAID1</param>
/// <param name="Size">The allocated space</param>
/// <param name="Used">The used part of it</param>
public record BtrfsAllocation(string Type, string Profile, string Size, string Used);
