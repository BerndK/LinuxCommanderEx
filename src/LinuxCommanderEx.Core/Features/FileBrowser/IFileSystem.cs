using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// The files of the local or a remote system. Changes are made with the rights of the current user. Listing folders,
/// reading the start of a file and changing owners also use root permissions if they are needed and available.
/// </summary>
/// <remarks>
/// Missing rights cause an <see cref="UnauthorizedAccessException"/>, other problems an <see cref="IOException"/>
/// or an exception of the connection. All messages can be shown to the user.
/// </remarks>
public interface IFileSystem : IDisposable
{
  ManagedSystem System { get; }

  /// <summary>
  /// Identifies the computer: two file systems with the same value contain the same files
  /// </summary>
  string MachineId { get; }

  /// <summary>
  /// Whether files have Unix permissions
  /// </summary>
  bool SupportsPermissions { get; }

  /// <summary>
  /// How paths are compared
  /// </summary>
  StringComparison PathComparison { get; }

  /// <summary>
  /// Returns the home folder of the user
  /// </summary>
  Task<string> GetHomeAsync(CancellationToken cancellationToken = default);

  Task<FolderContent> ListAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns an entry, or null if it does not exist
  /// </summary>
  Task<FileEntry?> FindAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns the path of an existing entry without links, to find out whether two paths lead to the same entry
  /// </summary>
  Task<string> GetRealPathAsync(FileEntry entry, CancellationToken cancellationToken = default);

  Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads the first part of a file
  /// </summary>
  Task<FileStart> ReadStartAsync(string path, int maxBytes, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a file. It is deleted again if writing fails or is cancelled. An existing file is an error.
  /// </summary>
  /// <param name="path">Path of the new file</param>
  /// <param name="content">The content</param>
  /// <param name="mode">The permissions, or null for the default. The file never has more than these.</param>
  /// <param name="cancellationToken">Cancels writing</param>
  Task CreateFileAsync(string path, Stream content, UnixFileMode? mode, CancellationToken cancellationToken = default);

  /// <summary>
  /// Replaces the content of an existing file. Its owner and permissions are kept.
  /// </summary>
  Task OverwriteFileAsync(string path, Stream content, CancellationToken cancellationToken = default);

  Task CreateFolderAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Renames or moves an entry within this system. A link itself is moved, not its target. Fails if the new path exists.
  /// </summary>
  Task MoveAsync(FileEntry entry, string newPath, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes an entry, folders with their content. Links are deleted themselves, never their targets.
  /// </summary>
  Task DeleteAsync(FileEntry entry, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads the properties that <see cref="ListAsync"/> does not return; for a link those of its target, if it exists
  /// </summary>
  Task<FileDetails> GetDetailsAsync(FileEntry entry, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads owner and permissions; for a link those of its target
  /// </summary>
  Task<FilePermissions> GetPermissionsAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns the users and groups that can own files. Not every system lists all users of a directory service.
  /// </summary>
  Task<FileOwners> GetOwnersAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes the permissions; for a link those of its target
  /// </summary>
  Task SetModeAsync(string path, UnixFileMode mode, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes owner, group and permissions in one step, as only the owner may change the permissions;
  /// for a link those of its target. The content of a folder is not changed.
  /// </summary>
  /// <param name="path">Path of the entry</param>
  /// <param name="owner">Name or number of the new owner, or null to keep it</param>
  /// <param name="group">Name or number of the new group, or null to keep it</param>
  /// <param name="mode">The new permissions, or null to keep them</param>
  /// <param name="cancellationToken">Cancels waiting for the change</param>
  Task SetOwnerAsync(string path, string? owner, string? group, UnixFileMode? mode, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns an error message, or null if a file or folder can have this name
  /// </summary>
  string? ValidateName(string name);

  string Combine(string folder, string name);

  /// <summary>
  /// Returns the complete path for user input, which may be relative to a folder and may contain ".."
  /// </summary>
  string GetFullPath(string folder, string input);

  /// <summary>
  /// Returns the parent folder, or null for the topmost one
  /// </summary>
  string? GetParent(string path);

  string GetName(string path);
}
