using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// The files of the system that runs the application, which may also be Windows
/// </summary>
/// <param name="unixReader">Executes commands on this system; null if it is not Linux</param>
public class LocalFileSystem(UnixFileReader? unixReader) : IFileSystem
{
  /// <summary>
  /// Path of the list of drives on Windows
  /// </summary>
  public const string DrivesPath = "";

  private static readonly string[] ReservedNames =
    ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];

  public ManagedSystem System => ManagedSystem.Local;

  public string MachineId => "local";

  public bool SupportsPermissions => !OperatingSystem.IsWindows();

  public StringComparison PathComparison =>
    OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

  public Task<string> GetHomeAsync(CancellationToken cancellationToken = default)
  {
    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    return Task.FromResult(home.Length > 0 ? home : Path.GetPathRoot(Environment.CurrentDirectory)!);
  }

  public async Task<FolderContent> ListAsync(string path, CancellationToken cancellationToken = default)
  {
    try
    {
      var entries = await Task.Run(() => path.Length == 0 ? GetDrives() : GetEntries(path, cancellationToken), cancellationToken).ConfigureAwait(false);
      if (unixReader is not null && entries.Any(MayBeSpecial))
      {
        var special = await unixReader.GetSpecialFilesAsync(path, cancellationToken).ConfigureAwait(false);
        entries = entries.Select(e => MayBeSpecial(e) && special.Contains(e.Name) ? e with { Kind = FileKind.Special } : e).ToList();
      }

      return new FolderContent(path, entries, false);
    }
    catch (UnauthorizedAccessException) when (unixReader is not null)
    {
      return new FolderContent(path, await unixReader.ListAsync(path, cancellationToken).ConfigureAwait(false), true);
    }
  }

  public Task<FileEntry?> FindAsync(string path, CancellationToken cancellationToken = default) =>
    Task.Run(() => Find(path), cancellationToken);

  public Task<string> GetRealPathAsync(FileEntry entry, CancellationToken cancellationToken = default) =>
    Task.Run(() => GetRealPath(entry.FullPath), cancellationToken);

  public Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default) =>
    Task.Run<Stream>(() => new FileStream(path, new FileStreamOptions
    {
      Access = FileAccess.Read, Mode = FileMode.Open, Share = FileShare.ReadWrite | FileShare.Delete,
      Options = FileOptions.Asynchronous | FileOptions.SequentialScan
    }), cancellationToken);

  public async Task<FileStart> ReadStartAsync(string path, int maxBytes, CancellationToken cancellationToken = default)
  {
    byte[] bytes;
    try
    {
      await using var stream = await OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
      bytes = await stream.ReadStartAsync(maxBytes + 1, cancellationToken).ConfigureAwait(false);
    }
    catch (UnauthorizedAccessException) when (unixReader is not null)
    {
      bytes = await unixReader.ReadStartAsync(path, maxBytes + 1, cancellationToken).ConfigureAwait(false);
    }

    return StreamHelper.CreateFileStart(bytes, maxBytes);
  }

  public async Task CreateFileAsync(string path, Stream content, UnixFileMode? mode, CancellationToken cancellationToken = default)
  {
    var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Options = FileOptions.Asynchronous };
    if (!OperatingSystem.IsWindows() && mode is not null)
      options.UnixCreateMode = mode;

    // Failing here must not delete the file: it may belong to somebody else
    var file = new FileStream(path, options);
    try
    {
      await using (file)
        await content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
      if (!OperatingSystem.IsWindows() && mode is { } value)
        File.SetUnixFileMode(path, value); // the system may have reduced them
    }
    catch
    {
      File.Delete(path);
      throw;
    }
  }

  public async Task OverwriteFileAsync(string path, Stream content, CancellationToken cancellationToken = default)
  {
    await using var file = new FileStream(path, new FileStreamOptions
    {
      Access = FileAccess.Write, Mode = FileMode.Truncate, Options = FileOptions.Asynchronous
    });
    await content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
  }

  public Task CreateFolderAsync(string path, CancellationToken cancellationToken = default) => Task.Run(() =>
  {
    ThrowIfExists(path);
    Directory.CreateDirectory(path);
  }, cancellationToken);

  public Task MoveAsync(FileEntry entry, string newPath, CancellationToken cancellationToken = default) => Task.Run(() =>
  {
    ThrowIfNotChangeable(entry);
    // Changing only the case of a name finds the entry itself on Windows
    if (!string.Equals(entry.FullPath, newPath, PathComparison))
      ThrowIfExists(newPath);

    if (IsRealFolder(entry) || (entry.IsLink && entry.IsFolder))
      Directory.Move(entry.FullPath, newPath);
    else
      File.Move(entry.FullPath, newPath, overwrite: false);
  }, cancellationToken);

  public Task DeleteAsync(FileEntry entry, CancellationToken cancellationToken = default) => Task.Run(() =>
  {
    ThrowIfNotChangeable(entry);
    if (IsRealFolder(entry))
      Directory.Delete(entry.FullPath, recursive: true); // does not follow links
    else if (OperatingSystem.IsWindows() && File.GetAttributes(entry.FullPath).HasFlag(FileAttributes.Directory))
      Directory.Delete(entry.FullPath, recursive: false); // link to a folder
    else
      File.Delete(entry.FullPath);
  }, cancellationToken);

  public Task<FileDetails> GetDetailsAsync(FileEntry entry, CancellationToken cancellationToken = default)
  {
    if (unixReader is not null)
      return unixReader.GetDetailsAsync(entry, cancellationToken);

    return Task.Run(() => new FileDetails(OperatingSystem.IsWindows() ? GetWindowsOwner(entry.FullPath) : null, null, entry.Created), cancellationToken);
  }

  public Task<FilePermissions> GetPermissionsAsync(string path, CancellationToken cancellationToken = default) =>
    unixReader?.GetPermissionsAsync(path, cancellationToken)
    ?? throw new NotSupportedException("Permissions are not supported on this system.");

  public Task<FileOwners> GetOwnersAsync(CancellationToken cancellationToken = default) =>
    unixReader?.GetOwnersAsync(cancellationToken)
    ?? throw new NotSupportedException("Owners cannot be changed on this system.");

  public Task SetModeAsync(string path, UnixFileMode mode, CancellationToken cancellationToken = default)
  {
    if (OperatingSystem.IsWindows())
      throw new NotSupportedException("Permissions are not supported on this system.");

    File.SetUnixFileMode(path, mode);
    return Task.CompletedTask;
  }

  public Task SetOwnerAsync(string path, string? owner, string? group, UnixFileMode? mode, CancellationToken cancellationToken = default) =>
    unixReader?.SetOwnerAsync(path, owner, group, mode, cancellationToken)
    ?? throw new NotSupportedException("Owners cannot be changed on this system.");

  public string? ValidateName(string name)
  {
    if (UnixPath.ValidateName(name) is { } error) return error;
    if (!OperatingSystem.IsWindows()) return null;

    // Files of a Linux system can have names that Windows would interpret as something else, e.g. "..\x" or "a:b"
    return name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || name.EndsWith(' ')
           || ReservedNames.Contains(name.Split('.')[0].Trim(), StringComparer.OrdinalIgnoreCase)
      ? $"The name '{name}' is not allowed on Windows."
      : null;
  }

  public string Combine(string folder, string name) => Path.Combine(folder, name);

  public string GetFullPath(string folder, string input) =>
    folder.Length == 0 && !Path.IsPathFullyQualified(input)
      ? throw new IOException("Enter a complete path.")
      : RemoveTrailingSeparator(Path.GetFullPath(input, folder.Length == 0 ? input : folder));

  public string? GetParent(string path) =>
    path.Length == 0 ? null
    : Path.GetDirectoryName(RemoveTrailingSeparator(path)) ?? (OperatingSystem.IsWindows() ? DrivesPath : null);

  public string GetName(string path) => Path.GetFileName(RemoveTrailingSeparator(path));

  public void Dispose() => GC.SuppressFinalize(this);

  [SupportedOSPlatform("windows")]
  private static string? GetWindowsOwner(string path)
  {
    var owner = new FileInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
    try
    {
      return owner?.Translate(typeof(NTAccount)).Value;
    }
    catch (IdentityNotMappedException)
    {
      return owner?.Value; // e.g. a deleted user
    }
  }

  private static string RemoveTrailingSeparator(string path) => Path.TrimEndingDirectorySeparator(path);

  private static bool IsRealFolder(FileEntry entry) => entry is { Kind: FileKind.Folder, IsLink: false };

  private static void ThrowIfNotChangeable(FileEntry entry)
  {
    if (entry.IsParent || entry.Kind == FileKind.Drive)
      throw new IOException($"{entry.FullPath} cannot be changed.");
  }

  private static void ThrowIfExists(string path)
  {
    if (Find(path) is not null)
      throw new IOException($"{path} already exists.");
  }

  private static List<FileEntry> GetDrives() => DriveInfo.GetDrives()
    .Select(d => new FileEntry(d.Name, d.Name, FileKind.Drive))
    .ToList();

  private static List<FileEntry> GetEntries(string path, CancellationToken cancellationToken)
  {
    var entries = new List<FileEntry>();
    // By default, hidden entries and those without access would be left out
    foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
    {
      cancellationToken.ThrowIfCancellationRequested();
      entries.Add(CreateEntry(info));
    }

    return entries;
  }

  private static FileEntry? Find(string path)
  {
    if (path.Length == 0) return null;

    FileSystemInfo info = new DirectoryInfo(path);
    if (!info.Exists)
      info = new FileInfo(path);
    return info.Exists || info.LinkTarget is not null ? CreateEntry(info) : null;
  }

  private static FileEntry CreateEntry(FileSystemInfo info)
  {
    string? linkTarget = null;
    var isLink = false;
    try
    {
      linkTarget = info.LinkTarget;
      isLink = linkTarget is not null;
      var target = isLink ? info.ResolveLinkTarget(returnFinalTarget: true) : info;
      if (target is not { Exists: true })
        return new FileEntry(info.Name, info.FullName, FileKind.BrokenLink) { IsLink = isLink, LinkTarget = linkTarget };

      // Exists is also true for a file that is accessed as a folder
      var isFolder = target.Attributes.HasFlag(FileAttributes.Directory);
      UnixFileMode? mode = OperatingSystem.IsWindows() ? null : target.UnixFileMode;
      return new FileEntry(info.Name, info.FullName, isFolder ? FileKind.Folder : FileKind.File)
      {
        IsLink = isLink,
        LinkTarget = linkTarget,
        Size = isFolder ? 0 : new FileInfo(target.FullName).Length,
        Modified = target.LastWriteTime,
        Accessed = target.LastAccessTime,
        // On Linux, .NET returns another date if the file system does not store this one
        Created = OperatingSystem.IsWindows() ? target.CreationTime : null,
        Mode = mode
      };
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      // Deleted in the meantime, or no access to the target of the link
      return new FileEntry(info.Name, info.FullName, isLink ? FileKind.BrokenLink : FileKind.Special) { IsLink = isLink, LinkTarget = linkTarget };
    }
  }

  /// <summary>
  /// .NET cannot distinguish devices, sockets and pipes from empty files. Opening a pipe would wait forever.
  /// </summary>
  private static bool MayBeSpecial(FileEntry entry) => entry is { Kind: FileKind.File, Size: 0 };

  /// <summary>
  /// Resolves the links in all parts of a path
  /// </summary>
  private static string GetRealPath(string path)
  {
    path = Path.GetFullPath(path);
    for (var i = 0; i < 40; i++) // the limit of Linux
    {
      var changed = false;
      for (var part = path; Path.GetDirectoryName(part) is { } parent; part = parent)
      {
        if (new FileInfo(part).LinkTarget is not { } target) continue;

        path = Path.GetFullPath(Path.Combine(parent, target) + path[part.Length..]);
        changed = true;
        break;
      }

      if (!changed) break;
    }

    return RemoveTrailingSeparator(path);
  }
}
