using System.Collections.Concurrent;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// The files of a remote system. The connection is opened when it is needed first.
/// </summary>
/// <remarks>
/// <see cref="SftpClient"/> resolves links before it does anything with a path: deleting or renaming a link with it
/// would affect the target. Only the entries returned by listing a folder can be deleted and renamed themselves.
/// </remarks>
public class SftpFileSystem : IFileSystem
{
  private readonly RemoteSystemConfig _config;
  private readonly ILogger<SftpFileSystem> _logger;
  private readonly SshCommandExecutor _executor;
  private readonly HostKeyVerifier _hostKeyVerifier;
  private readonly UnixFileReader _unixReader;
  private readonly SemaphoreSlim _connectSemaphore = new(1, 1);
  private readonly Lock _lock = new();
  private SftpClient? _client;
  private bool _isDisposed;

  /// <param name="config">The remote system</param>
  /// <param name="logger">The logger</param>
  /// <param name="executorLogger">The logger for commands, which are only used if SFTP is not sufficient</param>
  /// <param name="hostKeyVerifier">Checks the host key</param>
  public SftpFileSystem(RemoteSystemConfig config, ILogger<SftpFileSystem> logger, ILogger<SshCommandExecutor> executorLogger,
    HostKeyVerifier hostKeyVerifier)
  {
    _config = config;
    _logger = logger;
    _hostKeyVerifier = hostKeyVerifier;
    _executor = new SshCommandExecutor(executorLogger, config, hostKeyVerifier);
    _unixReader = new UnixFileReader(_executor);
    System = ManagedSystem.FromConfig(config);
    MachineId = $"{config.Host.Trim().ToLowerInvariant()}:{config.Port}";
  }

  public ManagedSystem System { get; }

  public string MachineId { get; }

  public bool SupportsPermissions => true;

  public StringComparison PathComparison => StringComparison.Ordinal;

  // The working directory at the start of the session
  public Task<string> GetHomeAsync(CancellationToken cancellationToken = default) =>
    RunAsync("the home folder", client => Task.FromResult(client.WorkingDirectory), cancellationToken);

  public async Task<FolderContent> ListAsync(string path, CancellationToken cancellationToken = default)
  {
    try
    {
      var entries = await RunAsync(path, client => ListAsync(client, path, cancellationToken), cancellationToken).ConfigureAwait(false);
      return new FolderContent(path, await AddLinkTargetsAsync(path, entries, cancellationToken).ConfigureAwait(false), false);
    }
    catch (UnauthorizedAccessException)
    {
      return new FolderContent(path, await _unixReader.ListAsync(path, cancellationToken).ConfigureAwait(false), true);
    }
  }

  public async Task<FileEntry?> FindAsync(string path, CancellationToken cancellationToken = default)
  {
    try
    {
      return await RunAsync(path, async client =>
        CreateEntry(path, await client.GetAttributesAsync(path, cancellationToken).ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
    }
    catch (FileNotFoundException)
    {
      return null;
    }
  }

  public Task<string> GetRealPathAsync(FileEntry entry, CancellationToken cancellationToken = default) =>
    // The library resolves the links of the path before it reads the entry
    RunAsync(entry.FullPath, async client => (await client.GetAsync(entry.FullPath, cancellationToken).ConfigureAwait(false)).FullName, cancellationToken);

  public Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default) =>
    RunAsync<Stream>(path, async client =>
      await client.OpenAsync(path, FileMode.Open, FileAccess.Read, cancellationToken).ConfigureAwait(false), cancellationToken);

  public async Task<FileStart> ReadStartAsync(string path, int maxBytes, CancellationToken cancellationToken = default)
  {
    byte[] bytes;
    try
    {
      bytes = await RunAsync(path, async client =>
      {
        await using var stream = await client.OpenAsync(path, FileMode.Open, FileAccess.Read, cancellationToken).ConfigureAwait(false);
        return await stream.ReadStartAsync(maxBytes + 1, cancellationToken).ConfigureAwait(false);
      }, cancellationToken).ConfigureAwait(false);
    }
    catch (UnauthorizedAccessException)
    {
      bytes = await _unixReader.ReadStartAsync(path, maxBytes + 1, cancellationToken).ConfigureAwait(false);
    }

    return StreamHelper.CreateFileStart(bytes, maxBytes);
  }

  public Task CreateFileAsync(string path, Stream content, UnixFileMode? mode, CancellationToken cancellationToken = default) =>
    RunAsync(path, async client =>
    {
      // Failing here must not delete the file: it may belong to somebody else
      await using (await client.OpenAsync(path, FileMode.CreateNew, FileAccess.Write, cancellationToken).ConfigureAwait(false))
      {
        // Creates an empty file
      }

      try
      {
        // Set before writing, so that nobody else can read a private file. It must be writable until the end.
        var writableMode = mode | UnixFileMode.UserWrite;
        if (writableMode is { } initialMode)
          await ChangeModeAsync(client, path, initialMode).ConfigureAwait(false);
        await client.UploadFileAsync(content, path, canOverride: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (mode is { } finalMode && finalMode != writableMode)
          await ChangeModeAsync(client, path, finalMode).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        await DeleteIncompleteAsync(client, path, ex).ConfigureAwait(false);
        throw;
      }

      return true;
    }, cancellationToken);

  public Task OverwriteFileAsync(string path, Stream content, CancellationToken cancellationToken = default) =>
    RunAsync(path, async client =>
    {
      await client.UploadFileAsync(content, path, canOverride: true, cancellationToken: cancellationToken).ConfigureAwait(false);
      return true;
    }, cancellationToken);

  public Task CreateFolderAsync(string path, CancellationToken cancellationToken = default) =>
    RunAsync(path, async client =>
    {
      if (await client.ExistsAsync(path, cancellationToken).ConfigureAwait(false))
        throw new IOException($"{path} already exists.");

      await client.CreateDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
      return true;
    }, cancellationToken);

  public Task MoveAsync(FileEntry entry, string newPath, CancellationToken cancellationToken = default) =>
    RunAsync(entry.FullPath, async client =>
    {
      if (await client.ExistsAsync(newPath, cancellationToken).ConfigureAwait(false))
        throw new IOException($"{newPath} already exists.");

      var file = await GetFileAsync(client, entry, cancellationToken).ConfigureAwait(false);
      await Task.Run(() => file.MoveTo(newPath), CancellationToken.None).ConfigureAwait(false);
      return true;
    }, cancellationToken);

  public Task DeleteAsync(FileEntry entry, CancellationToken cancellationToken = default) =>
    RunAsync(entry.FullPath, async client =>
    {
      var file = await GetFileAsync(client, entry, cancellationToken).ConfigureAwait(false);
      await DeleteAsync(client, file, cancellationToken).ConfigureAwait(false);
      return true;
    }, cancellationToken);

  public Task<FileDetails> GetDetailsAsync(FileEntry entry, CancellationToken cancellationToken = default) =>
    _unixReader.GetDetailsAsync(entry, cancellationToken);

  public Task<FilePermissions> GetPermissionsAsync(string path, CancellationToken cancellationToken = default) =>
    _unixReader.GetPermissionsAsync(path, cancellationToken);

  public Task<FileOwners> GetOwnersAsync(CancellationToken cancellationToken = default) =>
    _unixReader.GetOwnersAsync(cancellationToken);

  public Task SetModeAsync(string path, UnixFileMode mode, CancellationToken cancellationToken = default) =>
    RunAsync(path, async client =>
    {
      await ChangeModeAsync(client, path, mode).ConfigureAwait(false);
      return true;
    }, cancellationToken);

  public Task SetOwnerAsync(string path, string? owner, string? group, UnixFileMode? mode, CancellationToken cancellationToken = default) =>
    _unixReader.SetOwnerAsync(path, owner, group, mode, cancellationToken);

  public string? ValidateName(string name) => UnixPath.ValidateName(name);

  public string Combine(string folder, string name) => UnixPath.Combine(folder, name);

  public string GetFullPath(string folder, string input) => UnixPath.GetFullPath(folder, input);

  public string? GetParent(string path) => UnixPath.GetParent(path);

  public string GetName(string path) => UnixPath.GetName(path);

  public void Dispose()
  {
    lock (_lock)
    {
      _isDisposed = true;
      _client?.Dispose();
      _client = null;
    }

    _executor.Dispose();
    GC.SuppressFinalize(this);
  }

  private static async Task<IReadOnlyList<FileEntry>> ListAsync(SftpClient client, string path, CancellationToken cancellationToken)
  {
    var entries = new ConcurrentBag<FileEntry>();
    var links = new List<string>();
    await foreach (var file in client.ListDirectoryAsync(path, cancellationToken).ConfigureAwait(false))
    {
      if (file.Name is "." or "..") continue;

      // The path as the user knows it: that of the file has no links in it
      var fullPath = UnixPath.Combine(path, file.Name);
      if (file.Attributes.IsSymbolicLink)
        links.Add(fullPath);
      else
        entries.Add(CreateEntry(fullPath, file.Attributes));
    }

    // Reading the attributes of a path resolves links
    await Parallel.ForEachAsync(links, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = cancellationToken }, async (link, token) =>
    {
      FileEntry entry;
      try
      {
        entry = CreateEntry(link, await client.GetAttributesAsync(link, token).ConfigureAwait(false));
        if (entry.Kind == FileKind.BrokenLink) // the link itself was returned
          entry = new FileEntry(entry.Name, link, FileKind.BrokenLink);
      }
      catch (Exception ex) when (ex is SftpPathNotFoundException or SftpPermissionDeniedException or SftpException)
      {
        entry = new FileEntry(UnixPath.GetName(link), link, FileKind.BrokenLink);
      }

      entries.Add(entry with { IsLink = true });
    }).ConfigureAwait(false);

    return entries.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
  }

  /// <summary>
  /// The library cannot read the targets of links. They are only for information: without them, the folder is shown anyway.
  /// </summary>
  private async Task<IReadOnlyList<FileEntry>> AddLinkTargetsAsync(string path, IReadOnlyList<FileEntry> entries, CancellationToken cancellationToken)
  {
    if (!entries.Any(e => e.IsLink)) return entries;

    try
    {
      var targets = await _unixReader.GetLinkTargetsAsync(path, cancellationToken).ConfigureAwait(false);
      return entries.Select(e => e.IsLink ? e with { LinkTarget = targets.GetValueOrDefault(e.Name) } : e).ToList();
    }
    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
    {
      _logger.LogWarning(ex, "The targets of the links in {Path} are not available", path);
      return entries;
    }
  }

  private static FileEntry CreateEntry(string path, SftpFileAttributes attributes)
  {
    var kind = attributes.IsSymbolicLink ? FileKind.BrokenLink
      : attributes.IsDirectory ? FileKind.Folder
      : attributes.IsRegularFile ? FileKind.File
      : FileKind.Special;
    return new FileEntry(UnixPath.GetName(path), path, kind)
    {
      Size = kind == FileKind.File ? attributes.Size : 0,
      Modified = attributes.LastWriteTime,
      Accessed = attributes.LastAccessTime,
      Mode = GetMode(attributes)
    };
  }

  private static UnixFileMode GetMode(SftpFileAttributes attributes)
  {
    var mode = UnixFileMode.None;
    Add(attributes.OwnerCanRead, UnixFileMode.UserRead);
    Add(attributes.OwnerCanWrite, UnixFileMode.UserWrite);
    Add(attributes.OwnerCanExecute, UnixFileMode.UserExecute);
    Add(attributes.GroupCanRead, UnixFileMode.GroupRead);
    Add(attributes.GroupCanWrite, UnixFileMode.GroupWrite);
    Add(attributes.GroupCanExecute, UnixFileMode.GroupExecute);
    Add(attributes.OthersCanRead, UnixFileMode.OtherRead);
    Add(attributes.OthersCanWrite, UnixFileMode.OtherWrite);
    Add(attributes.OthersCanExecute, UnixFileMode.OtherExecute);
    Add(attributes.IsUIDBitSet, UnixFileMode.SetUser);
    Add(attributes.IsGroupIDBitSet, UnixFileMode.SetGroup);
    Add(attributes.IsStickyBitSet, UnixFileMode.StickyBit);
    return mode;

    void Add(bool isSet, UnixFileMode flag)
    {
      if (isSet)
        mode |= flag;
    }
  }

  // The library expects the octal digits as a decimal number
  private static Task ChangeModeAsync(SftpClient client, string path, UnixFileMode mode) =>
    Task.Run(() => client.ChangePermissions(path, short.Parse(FileModeText.ToOctal(mode))));

  /// <summary>
  /// Returns the entry itself, also if it is a link
  /// </summary>
  private static async Task<ISftpFile> GetFileAsync(SftpClient client, FileEntry entry, CancellationToken cancellationToken)
  {
    if (entry.IsParent || UnixPath.GetParent(entry.FullPath) is not { } folder)
      throw new IOException($"{entry.FullPath} cannot be changed.");

    await foreach (var file in client.ListDirectoryAsync(folder, cancellationToken).ConfigureAwait(false))
    {
      if (file.Name == entry.Name)
        return file;
    }

    throw new FileNotFoundException($"{entry.FullPath} does not exist any more.");
  }

  private static async Task DeleteAsync(SftpClient client, ISftpFile file, CancellationToken cancellationToken)
  {
    if (file.Attributes is { IsDirectory: true, IsSymbolicLink: false })
    {
      var children = new List<ISftpFile>();
      await foreach (var child in client.ListDirectoryAsync(file.FullName, cancellationToken).ConfigureAwait(false))
      {
        if (child.Name is not ("." or ".."))
          children.Add(child);
      }

      foreach (var child in children)
        await DeleteAsync(client, child, cancellationToken).ConfigureAwait(false);
    }

    await file.DeleteAsync(cancellationToken).ConfigureAwait(false);
  }

  private async Task DeleteIncompleteAsync(SftpClient client, string path, Exception reason)
  {
    try
    {
      await client.DeleteFileAsync(path, CancellationToken.None).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error deleting the incomplete file {Path}", path);
      throw new IOException($"{reason.Message}\n{path} is incomplete and could not be deleted.", reason);
    }
  }

  /// <summary>
  /// Executes an action with an open connection. Its exceptions get messages that contain the path.
  /// </summary>
  private async Task<T> RunAsync<T>(string path, Func<SftpClient, Task<T>> action, CancellationToken cancellationToken)
  {
    var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
    try
    {
      return await action(client).ConfigureAwait(false);
    }
    catch (SftpPermissionDeniedException ex)
    {
      throw new UnauthorizedAccessException($"Access to {path} was denied.", ex);
    }
    catch (SftpPathNotFoundException ex)
    {
      throw new FileNotFoundException($"{path} does not exist.", ex);
    }
    catch (SftpException ex)
    {
      throw new IOException($"{path}: {ex.Message}", ex);
    }
  }

  private async Task<SftpClient> GetClientAsync(CancellationToken cancellationToken)
  {
    // ConfigureAwait(false) is required here, see SshCommandExecutor.EnsureConnectedAsync
    await _connectSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
    try
    {
      if (_client is { IsConnected: true } connected)
        return connected;

      _logger.LogInformation("Connecting to SFTP server {Host}:{Port}", _config.Host, _config.Port);
      var client = new SftpClient(SshConnection.CreateInfo(_config));
      lock (_lock)
      {
        if (_isDisposed)
        {
          client.Dispose();
          throw new ObjectDisposedException(nameof(SftpFileSystem));
        }

        _client?.Dispose(); // an old connection that was lost
        _client = client;
      }

      await _hostKeyVerifier.ConnectAsync(client, _config, cancellationToken).ConfigureAwait(false);
      return client;
    }
    finally
    {
      _connectSemaphore.Release();
    }
  }
}
