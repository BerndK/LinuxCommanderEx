namespace LinuxCommanderEx.Core.Features.BtrfsManagement;

/// <summary>
/// Service interface for Btrfs management operations.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails,
/// and an <see cref="ArgumentException"/> if a path is not absolute.
/// </summary>
public interface IBtrfsManagementService
{
  /// <summary>
  /// Lists all Btrfs filesystems
  /// </summary>
  Task<List<BtrfsFilesystem>> GetAllFilesystemsAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists all subvolumes and snapshots of a mounted filesystem
  /// </summary>
  Task<List<BtrfsSubvolume>> GetSubvolumesAsync(BtrfsFilesystem filesystem, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets disk usage for a filesystem
  /// </summary>
  Task<BtrfsDiskUsage> GetDiskUsageAsync(string mountPath, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a new subvolume
  /// </summary>
  Task CreateSubvolumeAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a subvolume or snapshot
  /// </summary>
  Task DeleteSubvolumeAsync(BtrfsSubvolume subvolume, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a snapshot
  /// </summary>
  Task CreateSnapshotAsync(string sourcePath, string snapshotPath, bool readOnly = false, CancellationToken cancellationToken = default);

  /// <summary>
  /// Copies a read-only snapshot to a directory of another Btrfs filesystem
  /// </summary>
  Task SendSnapshotAsync(string snapshotPath, string destinationPath, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a snapshot from a file that was written by btrfs send
  /// </summary>
  Task ReceiveSnapshotAsync(string sourceFile, string destinationPath, CancellationToken cancellationToken = default);
}
