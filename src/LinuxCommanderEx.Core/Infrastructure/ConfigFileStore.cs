using System.Security.Cryptography;
using System.Text;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A planned change of a configuration file
/// </summary>
/// <param name="Path">Path of the file</param>
/// <param name="OldContent">The content the change is based on; empty for a missing file</param>
/// <param name="NewContent">The content to write</param>
public record FileChange(string Path, string OldContent, string NewContent)
{
  public bool HasChanges => OldContent != NewContent;

  /// <summary>
  /// The change that restores the old content
  /// </summary>
  public FileChange Invert() => new(Path, NewContent, OldContent);
}

/// <summary>
/// Reads and writes configuration files of the managed system. The contents are transferred Base64-encoded through
/// the standard input, so that the shell cannot change them, and they are not logged.
/// </summary>
public class ConfigFileStore(ICommandExecutor executor)
{
  public const string BackupSuffix = ".lxc-bak";

  // Throws for invalid bytes: writing back replacement characters would damage the file
  private static readonly UTF8Encoding StrictUtf8 = new(false, true);

  /// <summary>
  /// Reads a file. A missing file is treated as empty; any other problem is an error, because the content is written back.
  /// </summary>
  public async Task<string> ReadAsync(string path, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync(
      $"""
       f={ShellHelper.Quote(path)}
       if $s test -e "$f"; then $s base64 "$f"; fi
       """, $"Failed to read {path}", ScriptOptions.RootOptional with { IsSensitive = true }, cancellationToken);
    return Decode(output, path);
  }

  /// <summary>
  /// Replaces the content of a file. Owner, permissions and symbolic links are kept, and the old content is saved
  /// next to the file. Fails if the file was changed since it was read.
  /// </summary>
  /// <param name="change">The change to write</param>
  /// <param name="check">Commands that exit with an error if the new content in the file <c>$t</c> is not valid</param>
  /// <param name="cancellationToken">Cancels writing</param>
  public async Task WriteAsync(FileChange change, string check = ":", CancellationToken cancellationToken = default) =>
    await executor.ExecuteOrThrowAsync(
      $$"""
        f={{ShellHelper.Quote(change.Path)}}
        $s true || exit 1
        t=$(mktemp) || exit 1
        trap 'rm -f "$t" "$t".*' EXIT
        base64 -d > "$t" || exit 1
        {{GetUnchangedCheck(GetHash(change.OldContent))}}
        {{check}}
        if $s test -e "$f"; then $s cp -p "$f" "$f{{BackupSuffix}}" || exit 1; fi
        $s tee "$f" < "$t" > /dev/null
        """, $"Failed to write {change.Path}",
      ScriptOptions.RootRequired with { Input = EncodeInput(change.NewContent), IsSensitive = true }, cancellationToken);

  /// <summary>
  /// Commands that exit with an error if the file <c>$f</c> has another hash. A missing file counts as empty.
  /// </summary>
  internal static string GetUnchangedCheck(string hash) =>
    $$"""
      if $s test -e "$f"; then h=$($s cat "$f" | sha256sum); else h=$(printf '' | sha256sum); fi
      [ "${h%% *}" = {{hash}} ] || { echo "$f was changed in the meantime. Refresh and try again." >&2; exit 1; }
      """;

  internal static string GetHash(string content) => Convert.ToHexStringLower(SHA256.HashData(StrictUtf8.GetBytes(content)));

  internal static string Encode(string content) => Convert.ToBase64String(StrictUtf8.GetBytes(content));

  /// <summary>
  /// Encodes a content for the standard input. It is never empty, because the SSH library would not signal
  /// the end of an empty input, and the command would wait forever.
  /// </summary>
  internal static string EncodeInput(string content) => $"{Encode(content)}\n";

  internal static string Decode(string base64, string path)
  {
    try
    {
      return StrictUtf8.GetString(Convert.FromBase64String(base64));
    }
    catch (DecoderFallbackException)
    {
      throw new InvalidOperationException($"{path} is not encoded in UTF-8.");
    }
  }
}
