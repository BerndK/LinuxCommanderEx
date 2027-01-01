namespace LinuxCommanderEx.Core.Features.DiskUsage;

/// <summary>
/// The space that a file or a folder with its content needs
/// </summary>
/// <param name="Path">The full path</param>
/// <param name="Size">Used space in bytes, which can differ from the size of a file</param>
/// <param name="IsFolder">Whether it can be opened</param>
public record DiskUsageEntry(string Path, long Size, bool IsFolder)
{
  public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <param name="Path">The measured folder</param>
/// <param name="Size">Its size in bytes</param>
/// <param name="Entries">Its content, the largest entries first</param>
/// <param name="IsIncomplete">Whether parts could not be read</param>
public record FolderUsage(string Path, long Size, IReadOnlyList<DiskUsageEntry> Entries, bool IsIncomplete);
