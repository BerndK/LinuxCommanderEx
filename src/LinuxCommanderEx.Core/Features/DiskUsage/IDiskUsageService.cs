namespace LinuxCommanderEx.Core.Features.DiskUsage;

/// <summary>
/// Service for finding out what fills a disk
/// </summary>
public interface IDiskUsageService
{
  /// <summary>
  /// Measures the content of a folder. Other filesystems that are mounted in it are not included.
  /// </summary>
  Task<FolderUsage> GetUsageAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a file, or a folder with its content
  /// </summary>
  Task DeleteAsync(DiskUsageEntry entry, CancellationToken cancellationToken = default);
}
