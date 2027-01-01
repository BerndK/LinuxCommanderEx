using System.Globalization;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.DiskUsage;

/// <summary>
/// Implementation of the service for the disk usage, based on du
/// </summary>
public class DiskUsageService(ICommandExecutor executor, ILogger<DiskUsageService> logger) : IDiskUsageService
{
  private const int TimeoutSeconds = 900;

  // The system does not work without these folders. Their content can be deleted, except for the folders in the second list.
  private static readonly HashSet<string> ProtectedPaths =
  [
    "/", "/usr/bin", "/usr/sbin", "/usr/lib", "/usr/lib64", "/usr/libexec", "/usr/share", "/usr/local", "/var/lib", "/var/log", "/var/cache",
    "/var/spool", "/var/lib/dpkg", "/var/lib/rpm", "/var/lib/pacman", "/var/lib/systemd", "/etc/ssh", "/etc/systemd", "/etc/pam.d"
  ];

  // Everything below is part of the kernel or needed to start the system
  private static readonly string[] ProtectedTrees = ["/proc", "/sys", "/dev", "/boot", "/run", "/bin", "/sbin", "/lib", "/lib64"];

  public async Task<FolderUsage> GetUsageAsync(string path, CancellationToken cancellationToken = default)
  {
    CheckPath(path);
    logger.LogInformation("Measuring the disk usage of {Path}", path);

    // Names may contain line breaks, so they are separated by null characters. A folder that disappears is not an error.
    var output = await executor.ExecuteOrThrowAsync(
      $"""
       p={Quote(path)}
       $s test -d "$p" || (echo "$p is not a folder, or it is not accessible." >&2; exit 1) || exit 1
       $s find "$p" -mindepth 1 -maxdepth 1 -type d -print0 2> /dev/null
       printf '\0'
       $s timeout {TimeoutSeconds} du -0 -x -a -d 1 --block-size=1 -- "$p" 2> /dev/null
       c=$?
       [ $c != 124 ] || (echo 'This takes too long. Select a smaller folder.' >&2; exit 1) || exit 1
       printf '\0%s' $c
       """, $"Failed to measure {path}", ScriptOptions.RootOptional with { RequiredTool = "du" }, cancellationToken);
    return Parse(path, output);
  }

  public async Task DeleteAsync(DiskUsageEntry entry, CancellationToken cancellationToken = default)
  {
    CheckPath(entry.Path);
    if (IsProtected(entry.Path)) throw new InvalidOperationException($"{entry.Path} is needed by the system and cannot be deleted here.");

    logger.LogInformation("Deleting {Path}", entry.Path);
    await executor.ExecuteOrThrowAsync(
      $"""
       p={Quote(entry.Path)}
       if command -v mountpoint > /dev/null && $s mountpoint -q -- "$p"; then
         echo "Another filesystem is mounted there. Unmount it first." >&2
         exit 1
       fi
       $s rm -rf --one-file-system -- "$p"
       """, $"Failed to delete {entry.Path}", ScriptOptions.RootOptional, cancellationToken);
  }

  /// <summary>
  /// Whether the system needs a folder or file, so that it must not be deleted
  /// </summary>
  public static bool IsProtected(string path) =>
    ProtectedPaths.Contains(path)
    || path.LastIndexOf('/') == 0 && IsTopLevelFolder(path[1..])
    || ProtectedTrees.Any(t => path == t || path.StartsWith($"{t}/"));

  private static bool IsTopLevelFolder(string name) =>
    name is "etc" or "usr" or "var" or "home" or "root" or "opt" or "srv" or "mnt" or "media" or "tmp";

  private static void CheckPath(string path)
  {
    if (!path.StartsWith('/') || path.Split('/').Any(p => p is "." or "..") || path.Length > 1 && path.EndsWith('/') || path.Contains("//") || path.Contains('\0'))
      throw new ArgumentException("Enter a complete path without '.' and '..'.", nameof(path));
  }

  /// <summary>
  /// Parses the folders, an empty entry, then "size TAB path" for each entry and the folder itself, an empty entry and the exit code of du
  /// </summary>
  private static FolderUsage Parse(string path, string output)
  {
    var items = output.Split('\0');
    var separator = Array.IndexOf(items, string.Empty);
    var folders = items.Take(Math.Max(0, separator)).ToHashSet();
    var sizes = items.Skip(separator + 1)
      .Select(i => i.Split('\t', 2))
      .Where(p => p.Length == 2 && long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out _))
      .Select(p => new DiskUsageEntry(p[1], long.Parse(p[0], CultureInfo.InvariantCulture), folders.Contains(p[1])))
      .ToList();
    return new FolderUsage(path, sizes.FirstOrDefault(s => s.Path == path)?.Size ?? 0,
      sizes.Where(s => s.Path != path).OrderByDescending(s => s.Size).ToList(),
      items[^1].Trim() != "0");
  }
}
