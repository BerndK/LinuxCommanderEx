using System.Globalization;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.BtrfsManagement;

/// <summary>
/// Implementation of Btrfs management service
/// </summary>
public partial class BtrfsManagementService : IBtrfsManagementService
{
  private static readonly ScriptOptions NoRoot = ScriptOptions.NoRoot with { RequiredTool = "btrfs" };
  private static readonly ScriptOptions RootRequired = ScriptOptions.RootRequired with { RequiredTool = "btrfs" };

  private readonly ICommandExecutor _executor;
  private readonly ILogger<BtrfsManagementService> _logger;

  public BtrfsManagementService(ICommandExecutor executor, ILogger<BtrfsManagementService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<List<BtrfsFilesystem>> GetAllFilesystemsAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving all Btrfs filesystems");

    var filesystems = await _executor.ExecuteOrThrowAsync("$s btrfs filesystem show", "Failed to list the filesystems", RootRequired, cancellationToken);
    // findmnt fails if there is no matching mount
    var mounts = await _executor.ExecuteOrThrowAsync("findmnt -P -n -t btrfs -o TARGET,SOURCE,FSROOT,UUID || true",
      "Failed to list the mount points", NoRoot, cancellationToken);

    return AddMounts(ParseFilesystems(filesystems), mounts);
  }

  public async Task<List<BtrfsSubvolume>> GetSubvolumesAsync(BtrfsFilesystem filesystem, CancellationToken cancellationToken = default)
  {
    if (filesystem.Mounts.Count == 0)
      return [];

    var mountPath = filesystem.Mounts[0].Target;
    _logger.LogInformation("Retrieving subvolumes for: {MountPath}", mountPath);

    var all = await ListSubvolumesAsync("-p", mountPath, cancellationToken);
    var creationTimes = (await ListSubvolumesAsync("-s", mountPath, cancellationToken))
      .ToDictionary(m => m.Groups["id"].Value, m => m.Groups["otime"].Value);
    var readOnlyIds = (await ListSubvolumesAsync("-r", mountPath, cancellationToken))
      .Select(m => m.Groups["id"].Value).ToHashSet();

    var subvolumes = all.Select(m => new BtrfsSubvolume
    {
      Id = m.Groups["id"].Value,
      ParentId = m.Groups["parent"].Value,
      Path = m.Groups["path"].Value,
      MountedPath = GetMountedPath(filesystem.Mounts, m.Groups["path"].Value),
      IsSnapshot = creationTimes.ContainsKey(m.Groups["id"].Value),
      IsReadOnly = readOnlyIds.Contains(m.Groups["id"].Value),
      CreationTime = creationTimes.GetValueOrDefault(m.Groups["id"].Value, string.Empty)
    });

    // btrfs does not list the top level, but it can be the source of a snapshot
    var topLevel = new BtrfsSubvolume
    {
      Id = BtrfsSubvolume.TopLevelId,
      MountedPath = GetMountedPath(filesystem.Mounts, string.Empty)
    };
    return [topLevel, .. subvolumes.OrderBy(s => s.Path, StringComparer.Ordinal)];
  }

  public async Task<BtrfsDiskUsage> GetDiskUsageAsync(string mountPath, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Getting disk usage for: {MountPath}", mountPath);

    var output = await _executor.ExecuteOrThrowAsync($"$s btrfs filesystem usage {QuotePath(mountPath)}",
      $"Failed to read the disk usage of {mountPath}", RootRequired, cancellationToken);
    return ParseDiskUsage(output);
  }

  public async Task CreateSubvolumeAsync(string path, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Creating subvolume: {Path}", path);

    await _executor.ExecuteOrThrowAsync($"$s btrfs subvolume create {QuotePath(path)}", $"Failed to create {path}", RootRequired, cancellationToken);
  }

  public async Task DeleteSubvolumeAsync(BtrfsSubvolume subvolume, CancellationToken cancellationToken = default)
  {
    if (subvolume.IsTopLevel || subvolume.MountedPath is not { } path)
      throw new InvalidOperationException("The top level and subvolumes that are not mounted cannot be deleted.");

    _logger.LogInformation("Deleting subvolume {Id}: {Path}", subvolume.Id, path);

    // Another mount may hide the path, so make sure that it still leads to the expected subvolume
    await _executor.ExecuteOrThrowAsync(
      $$"""
       p={{QuotePath(path)}}
       id=$($s btrfs inspect-internal rootid "$p") || exit 1
       [ "$id" = {{Quote(subvolume.Id)}} ] || { echo "The path belongs to another subvolume ($id)." >&2; exit 1; }
       $s btrfs subvolume delete "$p"
       """, $"Failed to delete {path}", RootRequired, cancellationToken);
  }

  public async Task CreateSnapshotAsync(
    string sourcePath,
    string snapshotPath,
    bool readOnly = false,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Creating snapshot from {Source} to {Snapshot}", sourcePath, snapshotPath);

    await _executor.ExecuteOrThrowAsync(
      $"$s btrfs subvolume snapshot {(readOnly ? "-r " : "")}{QuotePath(sourcePath)} {QuotePath(snapshotPath)}",
      $"Failed to create the snapshot {snapshotPath}", RootRequired, cancellationToken);
  }

  public async Task SendSnapshotAsync(
    string snapshotPath,
    string destinationPath,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Sending snapshot from {Source} to {Destination}", snapshotPath, destinationPath);

    // The exit code of a pipe is that of the last command, so the one of btrfs send is passed on separately
    await _executor.ExecuteOrThrowAsync(
      $$"""
        r=$({ { $s btrfs send {{QuotePath(snapshotPath)}}; echo $? >&3; } | $s btrfs receive {{QuotePath(destinationPath)}} >&2; } 3>&1) || exit 1
        [ "$r" = 0 ]
        """, $"Failed to send {snapshotPath}", RootRequired, cancellationToken);
  }

  public async Task ReceiveSnapshotAsync(
    string sourceFile,
    string destinationPath,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Receiving snapshot from {Source} to {Destination}", sourceFile, destinationPath);

    await _executor.ExecuteOrThrowAsync($"$s btrfs receive -f {QuotePath(sourceFile)} {QuotePath(destinationPath)}",
      $"Failed to receive {sourceFile}", RootRequired, cancellationToken);
  }

  private async Task<List<Match>> ListSubvolumesAsync(string options, string mountPath, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync($"$s btrfs subvolume list {options} {QuotePath(mountPath)}",
      $"Failed to list the subvolumes of {mountPath}", RootRequired, cancellationToken);
    return SplitLines(output).Select(line => SubvolumeRegex().Match(line)).Where(m => m.Success).ToList();
  }

  /// <summary>
  /// An absolute path can neither be taken for an option nor depend on the current directory
  /// </summary>
  private static string QuotePath(string path) => path.StartsWith('/')
    ? Quote(path)
    : throw new ArgumentException($"The path '{path}' must start with a slash.");

  /// <summary>
  /// Parses btrfs filesystem show output
  /// </summary>
  private static List<BtrfsFilesystem> ParseFilesystems(string output)
  {
    var filesystems = new List<BtrfsFilesystem>();
    foreach (var line in SplitLines(output))
    {
      if (LabelRegex().Match(line) is { Success: true } label)
      {
        filesystems.Add(new BtrfsFilesystem { Label = label.Groups["label"].Value, Uuid = label.Groups["uuid"].Value });
      }
      else if (filesystems.Count > 0 && TotalRegex().Match(line) is { Success: true } total)
      {
        filesystems[^1] = filesystems[^1] with
        {
          TotalDevices = int.Parse(total.Groups["devices"].Value, CultureInfo.InvariantCulture),
          Used = total.Groups["used"].Value
        };
      }
      else if (filesystems.Count > 0 && DeviceRegex().Match(line) is { Success: true } device)
      {
        filesystems[^1].Devices.Add(device.Groups["path"].Value);
      }
    }

    return filesystems;
  }

  /// <summary>
  /// Assigns lines like TARGET="/home" SOURCE="/dev/sda2[/@home]" FSROOT="/@home" UUID="..." to the filesystems
  /// </summary>
  private static List<BtrfsFilesystem> AddMounts(List<BtrfsFilesystem> filesystems, string mounts)
  {
    foreach (var line in SplitLines(mounts))
    {
      var values = PairRegex().Matches(line).ToDictionary(m => m.Groups[1].Value, m => Unescape(m.Groups[2].Value));
      var target = values.GetValueOrDefault("TARGET", string.Empty);
      if (target.Length == 0) continue;

      // The UUID may be missing, e.g. in containers
      var uuid = values.GetValueOrDefault("UUID", string.Empty);
      var device = values.GetValueOrDefault("SOURCE", string.Empty).Split('[')[0];
      var filesystem = filesystems.Find(f => uuid.Length > 0 ? f.Uuid == uuid : f.Devices.Contains(device));
      filesystem?.Mounts.Add(new BtrfsMount(target, values.GetValueOrDefault("FSROOT", "/")));
    }

    return filesystems;
  }

  /// <summary>
  /// Replaces sequences like \x20
  /// </summary>
  private static string Unescape(string value)
  {
    if (!value.Contains(@"\x")) return value;

    // The sequences are bytes, so that several of them can form one character
    var bytes = new List<byte>();
    for (var i = 0; i < value.Length; i++)
    {
      if (value[i] == '\\' && i + 3 < value.Length && value[i + 1] == 'x'
          && byte.TryParse(value.AsSpan(i + 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
      {
        bytes.Add(code);
        i += 3;
      }
      else
      {
        bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(value[i].ToString()));
      }
    }

    return System.Text.Encoding.UTF8.GetString(bytes.ToArray());
  }

  /// <summary>
  /// Finds the path of a subvolume in the directory tree, using the mount that is closest to it
  /// </summary>
  private static string? GetMountedPath(IEnumerable<BtrfsMount> mounts, string subvolumePath)
  {
    var path = $"/{subvolumePath}";
    var mount = mounts
      .Where(m => m.Root == path || path.StartsWith(m.Root.TrimEnd('/') + "/", StringComparison.Ordinal))
      .MaxBy(m => m.Root.Length);
    if (mount is null) return null;

    var relativePath = path[mount.Root.Length..].Trim('/');
    return relativePath.Length == 0 ? mount.Target : $"{mount.Target.TrimEnd('/')}/{relativePath}";
  }

  /// <summary>
  /// Parses btrfs filesystem usage output
  /// </summary>
  private static BtrfsDiskUsage ParseDiskUsage(string output)
  {
    var lines = SplitLines(output);
    return new BtrfsDiskUsage
    {
      DeviceSize = Get("Device size:"),
      Unallocated = Get("Device unallocated:"),
      Used = Get("Used:"),
      Free = Get("Free (estimated):"),
      Allocations = lines.Select(line => AllocationRegex().Match(line)).Where(m => m.Success)
        .Select(m => new BtrfsAllocation(m.Groups["type"].Value, m.Groups["profile"].Value, m.Groups["size"].Value, m.Groups["used"].Value))
        .ToList()
    };

    // The value may be followed by a remark, e.g. (min: 5.00GiB)
    string Get(string name) =>
      lines.FirstOrDefault(line => line.StartsWith(name))?[name.Length..].Trim().Split('\t', ' ')[0] ?? string.Empty;
  }

  private static string[] SplitLines(string output) =>
    output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

  [GeneratedRegex(@"^Label:\s+(?:none|'(?<label>.*)')\s+uuid:\s+(?<uuid>\S+)")]
  private static partial Regex LabelRegex();

  [GeneratedRegex(@"^Total devices (?<devices>\d+) FS bytes used (?<used>\S+)")]
  private static partial Regex TotalRegex();

  [GeneratedRegex(@"^devid\s+\d+\s+size\s+\S+\s+used\s+\S+\s+path\s+(?<path>.+)$")]
  private static partial Regex DeviceRegex();

  [GeneratedRegex("""(\w+)="([^"]*)" """, RegexOptions.IgnorePatternWhitespace)]
  private static partial Regex PairRegex();

  // The columns depend on the options, e.g.
  // ID 257 gen 9 parent 5 top level 5 path @home
  // ID 258 gen 9 cgen 9 top level 5 otime 2026-01-02 10:00:00 path snapshots/home 1
  [GeneratedRegex(@"^ID (?<id>\d+) gen \d+ (?:cgen \d+ )?(?:parent (?<parent>\d+) )?top level \d+ (?:otime (?<otime>\S+ \S+) )?path (?<path>.+)$")]
  private static partial Regex SubvolumeRegex();

  [GeneratedRegex(@"^(?<type>\w+),(?<profile>\w+):\s*Size:(?<size>[^,]+),\s*Used:(?<used>\S+)")]
  private static partial Regex AllocationRegex();
}
