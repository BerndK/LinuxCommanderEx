namespace LinuxCommanderEx.Core.Features.DiskManagement;

/// <summary>
/// A disk, partition, logical volume or another block device. Texts are empty if they are not known.
/// </summary>
public record DiskDevice
{
  public string Name { get; init; } = string.Empty;
  public string Path { get; init; } = string.Empty;

  /// <summary>Type of the device, e.g. disk, part, lvm, crypt, raid1 or loop</summary>
  public string Type { get; init; } = string.Empty;

  /// <summary>Size in bytes</summary>
  public long Size { get; init; }
  public bool IsReadOnly { get; init; }
  public bool IsRemovable { get; init; }
  public string Model { get; init; } = string.Empty;
  public string Serial { get; init; } = string.Empty;

  /// <summary>How the device is connected, e.g. nvme, sata or usb</summary>
  public string Transport { get; init; } = string.Empty;

  public string FsType { get; init; } = string.Empty;
  public string Label { get; init; } = string.Empty;
  public string Uuid { get; init; } = string.Empty;
  public string PartitionType { get; init; } = string.Empty;
  public string PartitionLabel { get; init; } = string.Empty;
  public string PartitionUuid { get; init; } = string.Empty;

  /// <summary>Folders that show the content, or [SWAP]</summary>
  public IReadOnlyList<string> MountPoints { get; init; } = [];

  /// <summary>Usage of the filesystem; null if it is not mounted</summary>
  public DiskUsage? Usage { get; init; }

  /// <summary>
  /// The devices that are based on this one. A device that is based on several others belongs to the children of all of them.
  /// </summary>
  public IReadOnlyList<DiskDevice> Children { get; init; } = [];

  /// <summary>All attributes that blkid has found, e.g. TYPE and UUID_SUB</summary>
  public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();

  /// <summary>Whether it contains a mounted filesystem, not only active swap space</summary>
  public bool IsMounted => MountPoints.Any(m => m.StartsWith('/'));
}

/// <summary>
/// Usage of a filesystem in bytes. Used and available may be less than the size, as space can be reserved.
/// </summary>
public record DiskUsage(long Size, long Used, long Available)
{
  public int UsedPercent => Size <= 0 ? 0 : (int)Math.Round(100.0 * Used / Size);
}
