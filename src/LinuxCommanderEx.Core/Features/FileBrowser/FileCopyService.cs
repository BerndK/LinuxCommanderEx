namespace LinuxCommanderEx.Core.Features.FileBrowser;

public enum ConflictAction
{
  Overwrite,
  OverwriteAll,
  Skip,
  SkipAll,
  Cancel
}

/// <param name="Source">The file to copy</param>
/// <param name="Target">The existing file with the same name</param>
public record CopyConflict(FileEntry Source, FileEntry Target);

/// <param name="Path">The file that is being copied</param>
/// <param name="FileBytes">Copied bytes of this file</param>
/// <param name="FileSize">Size of this file</param>
/// <param name="Files">Number of files that are complete</param>
/// <param name="TotalBytes">Copied bytes of all files</param>
public record CopyProgress(string Path, long FileBytes, long FileSize, int Files, long TotalBytes);

/// <param name="Files">Number of copied files</param>
/// <param name="Folders">Number of created folders</param>
/// <param name="IsCancelled">Whether the user has cancelled copying</param>
/// <param name="Messages">Entries that were not copied, and the reason</param>
public record CopyResult(int Files, int Folders, bool IsCancelled, IReadOnlyList<string> Messages);

/// <summary>
/// Copies files and folders within a system or between two systems. The data is streamed through the application.
/// </summary>
/// <param name="source">The system to read from</param>
/// <param name="target">The system to write to. May be the same object.</param>
/// <param name="resolveConflict">Asks what to do with an existing file</param>
/// <param name="reportProgress">Called very often and from any thread; may be null</param>
public class FileCopyService(IFileSystem source, IFileSystem target, Func<CopyConflict, Task<ConflictAction>> resolveConflict,
  Action<CopyProgress>? reportProgress = null)
{
  // As with cp, a copy does not get the special permissions, as it may have another owner
  private const UnixFileMode CopiedMode = (UnixFileMode)0x1FF;
  private const UnixFileMode FullAccess = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

  private readonly List<string> _messages = new();
  private ConflictAction? _actionForAll;
  private int _files;
  private int _folders;
  private long _totalBytes;

  private bool IsSameMachine => source.MachineId == target.MachineId;

  /// <summary>
  /// Copies entries into a folder. Existing folders are merged. Stops at the first error.
  /// </summary>
  /// <param name="entries">The entries to copy</param>
  /// <param name="targetFolder">An existing folder</param>
  /// <param name="newName">Another name if there is only one entry; otherwise null</param>
  /// <param name="cancellationToken">Cancels copying. This is not an error.</param>
  public async Task<CopyResult> CopyAsync(IReadOnlyList<FileEntry> entries, string targetFolder, string? newName = null, CancellationToken cancellationToken = default)
  {
    try
    {
      if (await target.FindAsync(targetFolder, cancellationToken).ConfigureAwait(false) is not { IsFolder: true } folder)
        throw new IOException($"The folder {targetFolder} does not exist.");

      var realTargetFolder = IsSameMachine ? await target.GetRealPathAsync(folder, cancellationToken).ConfigureAwait(false) : null;
      foreach (var entry in entries.Where(e => !e.IsParent))
      {
        if (realTargetFolder is not null && entry.Kind == FileKind.Folder)
          await ThrowIfInsideAsync(entry, target.Combine(realTargetFolder, newName ?? entry.Name), cancellationToken).ConfigureAwait(false);
        await CopyAsync(entry, targetFolder, newName ?? entry.Name, isSelected: true, cancellationToken).ConfigureAwait(false);
      }

      return CreateResult(false);
    }
    catch (OperationCanceledException)
    {
      return CreateResult(true);
    }
  }

  private CopyResult CreateResult(bool isCancelled) => new(_files, _folders, isCancelled, _messages);

  /// <summary>
  /// A folder that is copied into itself would never end
  /// </summary>
  private async Task ThrowIfInsideAsync(FileEntry folder, string newPath, CancellationToken cancellationToken)
  {
    var sourcePath = await source.GetRealPathAsync(folder, cancellationToken).ConfigureAwait(false);
    for (var path = newPath; path is not null; path = target.GetParent(path))
    {
      if (string.Equals(path, sourcePath, source.PathComparison))
        throw new IOException($"{folder.FullPath} cannot be copied into itself.");
    }
  }

  private async Task CopyAsync(FileEntry entry, string targetFolder, string name, bool isSelected, CancellationToken cancellationToken)
  {
    cancellationToken.ThrowIfCancellationRequested();
    if (target.ValidateName(name) is { } error)
    {
      _messages.Add($"{entry.FullPath}: {error}");
      return;
    }

    var newPath = target.Combine(targetFolder, name);
    switch (entry.Kind)
    {
      case FileKind.File:
        await CopyFileAsync(entry, newPath, cancellationToken).ConfigureAwait(false);
        break;
      case FileKind.Folder when entry.IsLink && !isSelected:
        // Could lead back to a folder that is being copied
        _messages.Add($"{entry.FullPath}: Links to folders are not copied.");
        break;
      case FileKind.Folder:
        await CopyFolderAsync(entry, newPath, cancellationToken).ConfigureAwait(false);
        break;
      default:
        _messages.Add($"{entry.FullPath}: {(entry.Kind == FileKind.BrokenLink ? "The target of the link is missing" : "This is not a regular file")}.");
        break;
    }
  }

  private async Task CopyFolderAsync(FileEntry folder, string newPath, CancellationToken cancellationToken)
  {
    var content = await source.ListAsync(folder.FullPath, cancellationToken).ConfigureAwait(false);
    var existing = await target.FindAsync(newPath, cancellationToken).ConfigureAwait(false);
    if (existing is { IsFolder: false })
      throw new IOException($"{newPath} already exists and is not a folder.");

    if (existing is null)
    {
      await target.CreateFolderAsync(newPath, cancellationToken).ConfigureAwait(false);
      _folders++;
    }

    var mode = existing is null && target.SupportsPermissions ? folder.Mode & CopiedMode : null;
    // Private from the start, but writable until the content is complete
    if (mode is { } initialMode)
      await target.SetModeAsync(newPath, initialMode | FullAccess, cancellationToken).ConfigureAwait(false);

    foreach (var entry in content.Entries)
      await CopyAsync(entry, newPath, entry.Name, isSelected: false, cancellationToken).ConfigureAwait(false);

    if (mode is { } finalMode && finalMode != (finalMode | FullAccess))
      await target.SetModeAsync(newPath, finalMode, cancellationToken).ConfigureAwait(false);
  }

  private async Task CopyFileAsync(FileEntry file, string newPath, CancellationToken cancellationToken)
  {
    var existing = await target.FindAsync(newPath, cancellationToken).ConfigureAwait(false);
    if (existing is not null)
    {
      if (existing.Kind != FileKind.File)
        throw new IOException($"{newPath} already exists and is not a file.");
      // Overwriting would delete the content before it is read
      if (IsSameMachine && string.Equals(await source.GetRealPathAsync(file, cancellationToken).ConfigureAwait(false),
            await target.GetRealPathAsync(existing, cancellationToken).ConfigureAwait(false), source.PathComparison))
        throw new IOException($"{file.FullPath} and {newPath} are the same file.");

      if (!await MayOverwriteAsync(new CopyConflict(file, existing)).ConfigureAwait(false))
      {
        _messages.Add($"{file.FullPath}: Skipped, as it already exists.");
        return;
      }
    }

    await using var sourceStream = await source.OpenReadAsync(file.FullPath, cancellationToken).ConfigureAwait(false);
    var bytesBefore = _totalBytes;
    Report(0);
    await using var content = new CountingStream(sourceStream, count =>
    {
      _totalBytes += count;
      Report(_totalBytes - bytesBefore);
    });

    if (existing is null)
      await target.CreateFileAsync(newPath, content, target.SupportsPermissions ? file.Mode & CopiedMode : null, cancellationToken).ConfigureAwait(false);
    else
      await OverwriteAsync(newPath, content, cancellationToken).ConfigureAwait(false);
    _files++;

    void Report(long fileBytes) => reportProgress?.Invoke(new CopyProgress(file.FullPath, fileBytes, file.Size, _files, _totalBytes));
  }

  private async Task OverwriteAsync(string path, Stream content, CancellationToken cancellationToken)
  {
    try
    {
      await target.OverwriteFileAsync(path, content, cancellationToken).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
      _messages.Add($"{path} is incomplete, because overwriting it was cancelled.");
      throw;
    }
    catch (UnauthorizedAccessException)
    {
      throw; // nothing was written
    }
    catch (Exception ex)
    {
      throw new IOException($"{ex.Message}\n{path} may be incomplete.", ex);
    }
  }

  private async Task<bool> MayOverwriteAsync(CopyConflict conflict)
  {
    var action = _actionForAll ?? await resolveConflict(conflict).ConfigureAwait(false);
    if (action is ConflictAction.OverwriteAll or ConflictAction.SkipAll)
      _actionForAll = action;

    return action switch
    {
      ConflictAction.Overwrite or ConflictAction.OverwriteAll => true,
      ConflictAction.Skip or ConflictAction.SkipAll => false,
      _ => throw new OperationCanceledException()
    };
  }

  /// <summary>
  /// Reads another stream and reports the number of bytes
  /// </summary>
  private sealed class CountingStream(Stream inner, Action<int> onRead) : Stream
  {
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
      Count(await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
      ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int Count(int count)
    {
      onRead(count);
      return count;
    }
  }
}
