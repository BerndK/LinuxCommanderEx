using System.Globalization;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// Accesses files and folders of a Linux system with commands, for what .NET and SFTP do not offer: root permissions,
/// owners and special files
/// </summary>
public class UnixFileReader(ICommandExecutor executor)
{
  /// <summary>
  /// Reads the entries of a folder
  /// </summary>
  public async Task<IReadOnlyList<FileEntry>> ListAsync(string path, CancellationToken cancellationToken = default)
  {
    // Name and link target may contain any character except \0. Each entry consists of two parts that end with it.
    var output = await executor.ExecuteOrThrowAsync(
      $$"""
        p={{ShellHelper.Quote(path)}}
        $s find "$p/" -mindepth 1 -maxdepth 1 -printf '%y|%Y|%s|%T@|%A@|%m|%f\0%l\0'
        """, $"Failed to read {path}", ScriptOptions.RootRequired, cancellationToken).ConfigureAwait(false);

    // The executor may add a line break behind the last entry
    return output.Split('\0')[..^1].Chunk(2).Select(parts => Parse(path, parts[0], parts[1])).ToList();
  }

  /// <summary>
  /// Returns the names of the links in a folder and the paths that are stored in them
  /// </summary>
  public async Task<IReadOnlyDictionary<string, string>> GetLinkTargetsAsync(string path, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync(
      $$"""
        p={{ShellHelper.Quote(path)}}
        find "$p/" -mindepth 1 -maxdepth 1 -type l -printf '%f\0%l\0'
        """, $"Failed to read the links in {path}", cancellationToken: cancellationToken).ConfigureAwait(false);
    return output.Split('\0')[..^1].Chunk(2).ToDictionary(parts => parts[0], parts => parts[1]);
  }

  /// <summary>
  /// Returns the names of the devices, sockets and pipes in a folder, and of links to them
  /// </summary>
  public async Task<IReadOnlySet<string>> GetSpecialFilesAsync(string path, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync(
      $$"""
        p={{ShellHelper.Quote(path)}}
        find "$p/" -mindepth 1 -maxdepth 1 \( -xtype b -o -xtype c -o -xtype p -o -xtype s \) -printf '%f\0'
        """, $"Failed to read {path}", cancellationToken: cancellationToken).ConfigureAwait(false);
    return output.Split('\0')[..^1].ToHashSet();
  }

  /// <summary>
  /// Reads the first bytes of a file
  /// </summary>
  public async Task<byte[]> ReadStartAsync(string path, int maxBytes, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync(
      $$"""
        f={{ShellHelper.Quote(path)}}
        $s true || exit 1
        $s test -f "$f" || { echo 'This is not a regular file.' >&2; exit 1; }
        $s head -c {{maxBytes}} -- "$f" | base64
        """, $"Failed to read {path}", ScriptOptions.RootRequired with { IsSensitive = true }, cancellationToken).ConfigureAwait(false);
    return Convert.FromBase64String(output);
  }

  /// <summary>
  /// Reads owner, group and permissions; for a link those of its target
  /// </summary>
  public async Task<FilePermissions> GetPermissionsAsync(string path, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync($"$s stat -L -c '%U|%G|%a' -- {ShellHelper.Quote(path)}",
      $"Failed to read the permissions of {path}", ScriptOptions.RootOptional, cancellationToken).ConfigureAwait(false);
    var parts = output.Trim().Split('|');
    return parts.Length == 3 && FileModeText.ParseOctal(parts[2].PadLeft(3, '0')) is { } mode
      ? new FilePermissions(parts[0], parts[1], mode)
      : throw new IOException($"Failed to read the permissions of {path}.");
  }

  /// <summary>
  /// Reads owner, group and creation time; for a link those of its target, if it exists
  /// </summary>
  public async Task<FileDetails> GetDetailsAsync(FileEntry entry, CancellationToken cancellationToken = default)
  {
    var option = entry.Kind == FileKind.BrokenLink ? "" : "-L ";
    var output = await executor.ExecuteOrThrowAsync($"$s stat {option}-c '%U|%G|%W' -- {ShellHelper.Quote(entry.FullPath)}",
      $"Failed to read the details of {entry.FullPath}", ScriptOptions.RootOptional, cancellationToken).ConfigureAwait(false);
    var parts = output.Trim().Split('|');
    if (parts.Length != 3)
      throw new IOException($"Failed to read the details of {entry.FullPath}.");

    // 0, or another text with old versions of stat, if the time is unknown
    DateTime? created = long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
      ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime
      : null;
    return new FileDetails(parts[0], parts[1], created);
  }

  /// <summary>
  /// Returns the names of all users and groups, sorted
  /// </summary>
  public async Task<FileOwners> GetOwnersAsync(CancellationToken cancellationToken = default)
  {
    // getent also returns users of directory services. Names cannot contain a colon, so it separates the lists.
    var output = await executor.ExecuteOrThrowAsync(
      """
      { getent passwd || cat /etc/passwd; } | cut -d: -f1
      echo :
      { getent group || cat /etc/group; } | cut -d: -f1
      """, "Failed to read the users and groups", cancellationToken: cancellationToken).ConfigureAwait(false);
    var lists = output.Split(':');
    return lists.Length == 2
      ? new FileOwners(GetNames(lists[0]), GetNames(lists[1]))
      : throw new IOException("Failed to read the users and groups.");

    static List<string> GetNames(string lines) =>
      lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
  }

  /// <summary>
  /// Changes owner, group and permissions; for a link those of its target
  /// </summary>
  /// <inheritdoc cref="IFileSystem.SetOwnerAsync"/>
  public async Task SetOwnerAsync(string path, string? owner, string? group, UnixFileMode? mode, CancellationToken cancellationToken = default)
  {
    // The permissions are always set, as changing the owner removes SetUID and SetGID. With five digits, chmod also
    // removes the special permissions of folders.
    var getMode = mode is { } value
      ? $"m=0{FileModeText.ToFourDigits(value)}"
      : "m=$(stat -L -c %a -- \"$p\" 2> /dev/null || $s stat -L -c %a -- \"$p\") || exit 1";
    var newOwner = ShellHelper.Quote(group is null ? owner ?? "" : $"{owner}:{group}");
    // Root is not needed to change the group of an own file to another group of the user
    await executor.ExecuteOrThrowAsync(
      $$"""
        p={{ShellHelper.Quote(path)}}
        {{getMode}}
        chown -- {{newOwner}} "$p" 2> /dev/null && chmod -- "$m" "$p" 2> /dev/null && exit 0
        $s chown -- {{newOwner}} "$p" && $s chmod -- "$m" "$p"
        """, $"Failed to change the owner of {path}", ScriptOptions.RootRequired, cancellationToken).ConfigureAwait(false);
  }

  private static FileEntry Parse(string folder, string line, string linkTarget)
  {
    var parts = line.Split('|', 7);
    var isLink = parts[0] == "l";
    var kind = parts[1] switch
    {
      "f" => FileKind.File,
      "d" => FileKind.Folder,
      "N" or "L" or "?" => FileKind.BrokenLink,
      _ => FileKind.Special
    };
    return new FileEntry(parts[6], UnixPath.Combine(folder, parts[6]), kind)
    {
      IsLink = isLink,
      LinkTarget = isLink ? linkTarget : null,
      Size = kind == FileKind.File && !isLink ? long.Parse(parts[2], CultureInfo.InvariantCulture) : 0,
      Modified = ParseTime(parts[3]),
      Accessed = ParseTime(parts[4]),
      Mode = isLink ? null : (UnixFileMode)Convert.ToInt32(parts[5], 8)
    };
  }

  private static DateTime ParseTime(string seconds) =>
    DateTimeOffset.FromUnixTimeMilliseconds((long)(double.Parse(seconds, CultureInfo.InvariantCulture) * 1000)).LocalDateTime;
}
