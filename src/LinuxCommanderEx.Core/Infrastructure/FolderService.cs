using System.Text.RegularExpressions;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Owner and permissions of a folder
/// </summary>
/// <param name="Owner">Name of the user</param>
/// <param name="Group">Name of the group</param>
/// <param name="Mode">Octal permissions, e.g. 755</param>
public record FolderPermissions(string Owner, string Group, string Mode);

/// <summary>
/// A folder of the managed system
/// </summary>
public record FolderInfo
{
  public bool Exists { get; init; }
  public bool IsDirectory { get; init; }
  public bool IsEmpty { get; init; }
  public FolderPermissions? Permissions { get; init; }

  /// <summary>Permissions like drwxr-xr-x</summary>
  public string ModeText { get; init; } = string.Empty;

  /// <summary>Extended permissions; empty if there are none or if they cannot be read</summary>
  public string Acl { get; init; } = string.Empty;
}

/// <summary>
/// Reads and creates folders of the managed system
/// </summary>
public partial class FolderService(ICommandExecutor executor)
{
  [GeneratedRegex(@"^[0-7]{3,4}\z")]
  private static partial Regex ModeRegex();

  /// <summary>
  /// Reads a folder. Does not wait for a network filesystem that does not answer.
  /// </summary>
  public async Task<FolderInfo> GetAsync(string path, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync(
      $$"""
        p={{Quote(path)}}
        timeout 5 $s stat -L -c '%F|%U|%G|%a|%A' -- "$p" 2> /dev/null
        r=$?
        if [ $r = 124 ]; then echo "$p does not respond." >&2; exit 1; fi
        [ $r = 0 ] || exit 0
        if [ -z "$(timeout 5 $s ls -A -- "$p" 2> /dev/null | head -n 1)" ]; then echo empty; else echo filled; fi
        if command -v getfacl > /dev/null; then timeout 5 $s getfacl -cps -- "$p" 2> /dev/null; fi
        exit 0
        """, $"Failed to read {path}", ScriptOptions.RootOptional, cancellationToken);

    var lines = output.Split('\n', StringSplitOptions.TrimEntries);
    var parts = lines[0].Split('|');
    if (parts.Length != 5)
      return new FolderInfo();

    return new FolderInfo
    {
      Exists = true,
      IsDirectory = parts[0] == "directory",
      Permissions = new FolderPermissions(parts[1], parts[2], parts[3]),
      ModeText = parts[4],
      IsEmpty = lines.ElementAtOrDefault(1) == "empty",
      Acl = string.Join('\n', lines.Skip(2).Where(l => l.Length > 0))
    };
  }

  /// <summary>
  /// Creates a folder and its missing parents. The permissions apply to the folder itself.
  /// </summary>
  /// <returns>All folders that were created, the innermost first</returns>
  public async Task<IReadOnlyList<string>> CreateAsync(string path, FolderPermissions permissions, CancellationToken cancellationToken = default)
  {
    if ((ValidatePath(path) ?? Validate(permissions)) is { } error)
      throw new ArgumentException(error);

    var output = await executor.ExecuteOrThrowAsync(
      $$"""
        p={{Quote(path)}}
        $s true || exit 1
        d=$p
        while ! $s test -e "$d"; do echo "$d"; d=$(dirname "$d"); done
        $s mkdir -p -- "$p" || exit 1
        $s chown -- {{Quote($"{permissions.Owner}:{permissions.Group}")}} "$p" && $s chmod -- {{Quote(permissions.Mode)}} "$p" && exit 0
        $s rmdir -- "$p"
        exit 1
        """, $"Failed to create {path}", ScriptOptions.RootRequired, cancellationToken);
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
  }

  /// <summary>
  /// Deletes empty folders. Fails if one of them is not empty.
  /// </summary>
  public async Task DeleteEmptyAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
  {
    if (paths.Count > 0)
      await executor.ExecuteOrThrowAsync($"$s rmdir -- {string.Join(' ', paths.Select(Quote))}", $"Failed to delete {paths[0]}", ScriptOptions.RootRequired, cancellationToken);
  }

  /// <returns>An error message, or null if the path can be used</returns>
  public static string? ValidatePath(string path) =>
    !path.StartsWith('/') ? "Paths must start with a slash."
    : path.Any(char.IsControl) ? "Paths must not contain control characters."
    : path.Split('/').Contains("..") ? "Paths must not contain '..'."
    : null;

  /// <returns>An error message, or null if the permissions are valid</returns>
  public static string? Validate(FolderPermissions permissions) =>
    !ModeRegex().IsMatch(permissions.Mode) ? "The permissions must be an octal number, e.g. 755."
    : !AccountName.IsValid(permissions.Owner) || !AccountName.IsValid(permissions.Group) ? "Enter a valid owner and group."
    : null;
}
