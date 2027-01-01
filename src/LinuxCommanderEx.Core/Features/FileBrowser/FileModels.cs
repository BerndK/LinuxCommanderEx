namespace LinuxCommanderEx.Core.Features.FileBrowser;

public enum FileKind
{
  File,
  Folder,

  /// <summary>Drive of a Windows system</summary>
  Drive,

  /// <summary>Link whose target does not exist or cannot be accessed</summary>
  BrokenLink,

  /// <summary>Device, socket or pipe: it has no content that could be viewed or copied</summary>
  Special
}

/// <summary>
/// An entry of a folder
/// </summary>
/// <param name="Name">The name without path</param>
/// <param name="FullPath">The complete path</param>
/// <param name="Kind">The kind; for a link that of its target</param>
public record FileEntry(string Name, string FullPath, FileKind Kind)
{
  /// <summary>Size in bytes; for a link that of its target</summary>
  public long Size { get; init; }

  /// <summary>Time of the last change; for a link that of its target</summary>
  public DateTime? Modified { get; init; }

  /// <summary>Time of the last access; for a link that of its target</summary>
  public DateTime? Accessed { get; init; }

  /// <summary>Time of the creation; for a link that of its target. Only set on Windows, see <see cref="FileDetails"/>.</summary>
  public DateTime? Created { get; init; }

  /// <summary>The permissions; for a link those of its target. Null if they are unknown or not supported.</summary>
  public UnixFileMode? Mode { get; init; }

  public bool IsLink { get; init; }

  /// <summary>The path a link leads to, as it is stored in the link. Null if unknown, or if this is not a link.</summary>
  public string? LinkTarget { get; init; }

  /// <summary>Whether this is the entry ".." for the parent folder. It cannot be changed or copied.</summary>
  public bool IsParent { get; init; }

  public bool IsFolder => Kind is FileKind.Folder or FileKind.Drive;

  public static FileEntry CreateParent(string fullPath) => new("..", fullPath, FileKind.Folder) { IsParent = true };
}

/// <summary>
/// The entries of a folder
/// </summary>
/// <param name="Path">Path of the folder</param>
/// <param name="Entries">The entries, without the parent folder</param>
/// <param name="IsElevated">Whether root permissions were needed to read them</param>
public record FolderContent(string Path, IReadOnlyList<FileEntry> Entries, bool IsElevated);

/// <summary>
/// The first part of a file
/// </summary>
/// <param name="Content">The bytes</param>
/// <param name="IsCutOff">Whether the file is longer</param>
public record FileStart(byte[] Content, bool IsCutOff);

/// <summary>
/// Properties that are not read with a folder, as this would take too long. They are null if they are unknown.
/// </summary>
/// <param name="Owner">Name of the user</param>
/// <param name="Group">Name of the group; null on Windows</param>
/// <param name="Created">Time of the creation. Not every Linux system and file system provides it.</param>
public record FileDetails(string? Owner, string? Group, DateTime? Created);

/// <param name="Owner">Name of the user</param>
/// <param name="Group">Name of the group</param>
/// <param name="Mode">The permissions</param>
public record FilePermissions(string Owner, string Group, UnixFileMode Mode);

/// <summary>
/// The names of the users and groups of a system, which can own files
/// </summary>
public record FileOwners(IReadOnlyList<string> Users, IReadOnlyList<string> Groups)
{
  public static FileOwners Empty { get; } = new([], []);
}
