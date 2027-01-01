namespace LinuxCommanderEx.Core.Features.DiskManagement;

/// <summary>
/// Service for reading the disks and the partitions, volumes and filesystems on them
/// </summary>
public interface IDiskManagementService
{
  /// <summary>
  /// Gets the devices that are not based on others, usually the disks. The others are their children.
  /// </summary>
  Task<IReadOnlyList<DiskDevice>> GetDevicesAsync(CancellationToken cancellationToken = default);
}
