using System.Text.Json;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.MountManagement;

/// <summary>
/// Implementation of the mount service, based on findmnt and mount of util-linux
/// </summary>
public partial class MountManagementService : IMountManagementService
{
  public const string FstabPath = "/etc/fstab";
  private const string CredentialsFolder = "/etc/cifs-credentials";

  private static readonly HashSet<string> VirtualTypes =
  [
    "autofs", "binfmt_misc", "bpf", "cgroup", "cgroup2", "configfs", "debugfs", "devpts", "devtmpfs", "efivarfs", "fusectl",
    "fuse.gvfsd-fuse", "fuse.lxcfs", "fuse.portal", "fuse.snapfuse", "hugetlbfs", "mqueue", "nsfs", "proc", "pstore", "ramfs",
    "rootfs", "rpc_pipefs", "securityfs", "selinuxfs", "squashfs", "sysfs", "tracefs"
  ];

  private static readonly string[] SystemFolders =
    ["/dev", "/proc", "/run", "/sys", "/snap", "/var/lib/docker", "/var/lib/containers", "/var/snap"];

  // Fails only for problems that the old content did not have
  private const string FstabCheck =
    """
    verify() { findmnt --verify --tab-file "$1" 2>&1 | awk '/^[^ ]/ {target = $0} /\[E\]/ {print target ": " $0}' | sort; }
    $s cat "$f" > "$t.f" 2> /dev/null
    verify "$t.f" > "$t.old"
    verify "$t" > "$t.new"
    comm -13 "$t.old" "$t.new" > "$t.errors"
    if [ -s "$t.errors" ]; then cat "$t.errors" >&2; exit 1; fi
    """;

  [GeneratedRegex("(?<name>[A-Z]+)=\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"")]
  private static partial Regex PairRegex();

  private static readonly ScriptOptions NoRoot = ScriptOptions.NoRoot with { RequiredTool = "findmnt" };
  private static readonly ScriptOptions RootOptional = ScriptOptions.RootOptional with { RequiredTool = "findmnt" };
  private static readonly ScriptOptions RootRequired = ScriptOptions.RootRequired with { RequiredTool = "findmnt" };

  private readonly ICommandExecutor _executor;
  private readonly ConfigFileStore _files;
  private readonly FolderService _folders;
  private readonly ILogger<MountManagementService> _logger;

  public MountManagementService(ICommandExecutor executor, ILogger<MountManagementService> logger)
  {
    _executor = executor;
    _files = new ConfigFileStore(executor);
    _folders = new FolderService(executor);
    _logger = logger;
  }

  public async Task<MountOverview> GetAllAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving mounts");

    var active = await _executor.ExecuteOrThrowAsync(
      "findmnt --kernel --json --list --output ID,TARGET,SOURCE,FSTYPE,OPTIONS,PROPAGATION,UUID,LABEL",
      "Failed to read the mounts", NoRoot, cancellationToken);
    var units = await _executor.ExecuteOrThrowAsync(
      "systemctl show --no-pager --property=Where,FragmentPath,SourcePath '*.mount' 2> /dev/null || true",
      "Failed to read the systemd units", NoRoot, cancellationToken);
    var fstab = await _files.ReadAsync(FstabPath, cancellationToken);

    return new MountOverview(Merge(ParseActive(active), FstabEditor.Parse(fstab), ParseUnits(units)), fstab);
  }

  public async Task<MountDetails> GetDetailsAsync(MountEntry mount, CancellationToken cancellationToken = default)
  {
    if (mount.IsSwap)
      return new MountDetails(string.Empty, new FolderInfo());

    var usage = !mount.IsMounted ? string.Empty : await _executor.ExecuteOrThrowAsync(
      $"timeout 5 $s df -hPT -- {Quote(mount.Target)} 2> /dev/null | awk 'NR == 2 {{print $4 \" of \" $3 \" used (\" $6 \"), \" $5 \" free\"}}'",
      $"Failed to read the usage of {mount.Target}", RootOptional, cancellationToken);
    return new MountDetails(usage.Trim(), await _folders.GetAsync(mount.Target, cancellationToken));
  }

  public Task<FolderInfo> GetFolderAsync(string path, CancellationToken cancellationToken = default) =>
    _folders.GetAsync(path, cancellationToken);

  public async Task<IReadOnlyList<BlockDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
  {
    var output = await _executor.ExecuteOrThrowAsync("$s lsblk --pairs --paths --output NAME,FSTYPE,SIZE,LABEL,UUID,MOUNTPOINT 2> /dev/null || true",
      "Failed to list the devices", RootOptional, cancellationToken);
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
      .Select(line => PairRegex().Matches(line).ToLookup(m => m.Groups["name"].Value, m => m.Groups["value"].Value))
      .Select(d => new BlockDevice(Get(d, "NAME"), Get(d, "FSTYPE"), Get(d, "SIZE"), Get(d, "LABEL"), Get(d, "UUID"), Get(d, "MOUNTPOINT")))
      .Where(d => d.FsType.Length > 0 && d.FsType is not ("swap" or "LVM2_member" or "crypto_LUKS" or "linux_raid_member" or "zfs_member" or "squashfs"))
      .DistinctBy(d => d.Path)
      .ToList();

    static string Get(ILookup<string, string> values, string name) => values[name].FirstOrDefault() ?? string.Empty;
  }

  public async Task<string> SaveCredentialsAsync(string target, CifsCredentials credentials, CancellationToken cancellationToken = default)
  {
    if (new[] { credentials.Username, credentials.Password, credentials.Domain }.Any(v => v.Any(char.IsControl)))
      throw new ArgumentException("User and password must not contain control characters.");

    // The hash keeps targets apart that only differ in special characters
    var name = string.Concat(target.Trim('/').Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
    var path = $"{CredentialsFolder}/{name}-{ConfigFileStore.GetHash(target)[..8]}";
    _logger.LogInformation("Writing the credentials file {Path}", path);

    var content = $"username={credentials.Username}\npassword={credentials.Password}\n";
    if (credentials.Domain.Length > 0)
      content += $"domain={credentials.Domain}\n";
    await _executor.ExecuteOrThrowAsync(
      $$"""
        $s mkdir -p -m 700 {{CredentialsFolder}} || exit 1
        $s rm -f {{Quote(path)}}
        $s sh -c 'umask 077; cat > "$1"' sh {{Quote(path)}}
        """, "Failed to save the password", RootRequired with { Input = content, IsSensitive = true }, cancellationToken);
    return path;
  }

  public async Task AddAsync(NewMount mount, CancellationToken cancellationToken = default)
  {
    FstabEditor.Validate(mount.Data);
    _logger.LogInformation("Adding mount {Source} at {Target}", mount.Data.Source, mount.Data.Target);

    var undo = new Stack<Func<Task>>();
    try
    {
      if (mount.NewFolder is { } permissions)
        await CreateFolderAsync(mount.Data.Target, permissions, undo, cancellationToken);
      if (mount.FstabChange is { } change)
        await SaveFstabAsync(change, undo, cancellationToken);
      if (mount.MountNow)
        await MountAsync(mount.Data, cancellationToken);
    }
    catch (Exception ex)
    {
      undo.Push(() => DeleteCredentialsAsync(GetCredentials(mount.Data), CancellationToken.None));
      throw await UndoAsync(ex, undo);
    }

    // Only needed for mounting
    if (mount.FstabChange is null)
      await DeleteCredentialsAsync(GetCredentials(mount.Data), cancellationToken);
  }

  public async Task UpdateAsync(MountEntry mount, MountData data, FileChange? fstabChange, bool applyNow, FolderPermissions? newFolder,
    CancellationToken cancellationToken = default)
  {
    FstabEditor.Validate(data);
    _logger.LogInformation("Changing the mount at {Target}", mount.Target);

    var undo = new Stack<Func<Task>>();
    try
    {
      if (newFolder is not null)
        await CreateFolderAsync(data.Target, newFolder, undo, cancellationToken);
      if (fstabChange is not null)
        await SaveFstabAsync(fstabChange, undo, cancellationToken);
      if (!applyNow)
        return;

      if (mount.Active is not { } active)
        await MountAsync(data, cancellationToken);
      else if (IsRemountPossible(mount, data))
        await RemountAsync(mount, data, cancellationToken);
      else
      {
        await UnmountAsync(active.Target, false, cancellationToken);
        undo.Push(() => MountAsync(mount.Fstab?.Data ?? active, CancellationToken.None));
        await MountAsync(data, cancellationToken);
      }
    }
    catch (Exception ex)
    {
      throw await UndoAsync(ex, undo);
    }
  }

  /// <summary>
  /// Whether only the options have changed, so that the filesystem can stay mounted
  /// </summary>
  public static bool IsRemountPossible(MountEntry mount, MountData data)
  {
    if (mount.Active is not { } active || active.Target != data.Target) return false;

    var old = mount.Fstab?.Data ?? active;
    return (data.Source == old.Source || data.Source == active.Source)
           && (data.FsType == old.FsType || data.FsType == active.FsType || data.FsType == "auto");
  }

  public async Task MountAsync(FstabEntry entry, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Mounting {Target}", entry.Data.Target);
    await _executor.ExecuteOrThrowAsync($"$s mount -- {Quote(entry.Data.Target)} < /dev/null", $"Failed to mount {entry.Data.Target}", RootRequired, cancellationToken);
  }

  public async Task UnmountAsync(string target, bool isLazy = false, CancellationToken cancellationToken = default)
  {
    if (target == "/")
      throw new InvalidOperationException("The root filesystem cannot be unmounted.");

    _logger.LogInformation("Unmounting {Target}", target);
    try
    {
      await _executor.ExecuteOrThrowAsync($"$s umount {(isLazy ? "--lazy " : "")}-- {Quote(target)}", $"Failed to unmount {target}", RootRequired, cancellationToken);
    }
    catch (CommandException ex) when (ex.Result.StandardError.Contains("is busy"))
    {
      throw new MountBusyException(target, await GetProcessesAsync(target, cancellationToken));
    }
  }

  public async Task SaveFstabAsync(FileChange change, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Changing {Path}", FstabPath);
    await _files.WriteAsync(change, FstabCheck, cancellationToken);
    await _executor.ExecuteOrThrowAsync("if [ -d /run/systemd/system ]; then $s systemctl daemon-reload; fi",
      $"{FstabPath} was saved, but systemd could not read it", RootRequired, cancellationToken);
    await DeleteUnusedCredentialsAsync(change, cancellationToken);
  }

  public Task DeleteFolderAsync(string path, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Deleting the folder {Path}", path);
    return _folders.DeleteEmptyAsync([path], cancellationToken);
  }

  private async Task CreateFolderAsync(string path, FolderPermissions permissions, Stack<Func<Task>> undo, CancellationToken cancellationToken)
  {
    var created = await _folders.CreateAsync(path, permissions, cancellationToken);
    undo.Push(() => _folders.DeleteEmptyAsync(created));
  }

  private async Task SaveFstabAsync(FileChange change, Stack<Func<Task>> undo, CancellationToken cancellationToken)
  {
    await SaveFstabAsync(change, cancellationToken);
    undo.Push(async () =>
    {
      await _files.WriteAsync(change.Invert());
      await _executor.ExecuteOrThrowAsync("if [ -d /run/systemd/system ]; then $s systemctl daemon-reload; fi", "Failed to reload systemd", RootRequired);
    });
  }

  /// <summary>
  /// Undoes the completed steps, the last one first
  /// </summary>
  /// <returns>The exception to throw</returns>
  private async Task<Exception> UndoAsync(Exception error, Stack<Func<Task>> undo)
  {
    var problems = new List<string>();
    foreach (var step in undo)
    {
      try
      {
        await step();
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "Error undoing a step");
        problems.Add(ex.Message);
      }
    }

    return problems.Count == 0
      ? error
      : new InvalidOperationException($"{error.Message}\n\nThis could not be undone:\n{string.Join('\n', problems)}", error);
  }

  private Task MountAsync(MountData data, CancellationToken cancellationToken)
  {
    var options = string.Join(',', data.OptionList.Where(o => o != "defaults"));
    return _executor.ExecuteOrThrowAsync(
      $"$s mount -t {Quote(data.FsType)} {(options.Length > 0 ? $"-o {Quote(options)} " : "")}-- {Quote(data.Source)} {Quote(data.Target)} < /dev/null",
      $"Failed to mount {data.Target}", RootRequired, cancellationToken);
  }

  private Task RemountAsync(MountEntry mount, MountData data, CancellationToken cancellationToken)
  {
    // With source and target, mount does not add the options from fstab
    var options = MountOptions.GetRemountOptions(mount.Active!, data with
    {
      Options = string.Join(',', data.OptionList.Where(o => o is not ("defaults" or "bind" or "rbind")))
    });
    var source = mount.Active!.Source.Split('[')[0];
    return _executor.ExecuteOrThrowAsync(
      $"$s mount -o {Quote($"remount{(mount.IsBind ? ",bind" : "")}{(options.Length > 0 ? "," : "")}{options}")} -- {Quote(source)} {Quote(data.Target)} < /dev/null",
      $"Failed to change the options of {data.Target}", RootRequired, cancellationToken);
  }

  /// <summary>
  /// Finds the processes that have an open file, or their working directory, on a filesystem
  /// </summary>
  private async Task<IReadOnlyList<string>> GetProcessesAsync(string target, CancellationToken cancellationToken)
  {
    const string script =
      """
      for p in /proc/[0-9]*; do
        if ls -l "$p/cwd" "$p/root" "$p/exe" "$p/fd" 2> /dev/null | awk -v t="$1" '
          {i = index($0, " -> "); if (!i) next; f = substr($0, i + 4); if (f == t || index(f, t "/") == 1) found = 1}
          END {exit !found}'; then
          ps -o pid=,user=,args= -p "${p#/proc/}" | cut -c 1-70
        fi
      done
      """;
    var output = await _executor.ExecuteOrThrowAsync($"$s sh -c {Quote(script)} sh {Quote(target)} || true", "Failed to list the processes", RootOptional, cancellationToken);
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
  }

  /// <summary>
  /// Deletes the password files of this service that are no longer used in /etc/fstab
  /// </summary>
  private Task DeleteUnusedCredentialsAsync(FileChange change, CancellationToken cancellationToken) =>
    DeleteCredentialsAsync(
      FstabEditor.Parse(change.OldContent).SelectMany(e => GetCredentials(e.Data))
        .Except(FstabEditor.Parse(change.NewContent).SelectMany(e => GetCredentials(e.Data))),
      cancellationToken);

  private async Task DeleteCredentialsAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
  {
    var arguments = string.Join(' ', paths.Select(Quote));
    if (arguments.Length > 0)
      await _executor.ExecuteOrThrowAsync($"$s rm -f -- {arguments}", "Failed to delete the password file", RootRequired, cancellationToken);
  }

  /// <summary>
  /// The password files that were written by this service
  /// </summary>
  private static IEnumerable<string> GetCredentials(MountData data) =>
    data.OptionList
      .Where(o => o.StartsWith($"credentials={CredentialsFolder}/") && !o.Contains(".."))
      .Select(o => o["credentials=".Length..]);

  private static List<MountEntry> ParseActive(string json)
  {
    var mounts = new List<MountEntry>();
    if (json.Trim().Length == 0) return mounts;

    using var document = JsonDocument.Parse(json);
    foreach (var item in document.RootElement.GetProperty("filesystems").EnumerateArray())
    {
      mounts.Add(new MountEntry
      {
        Id = Get(item, "id"),
        Active = new MountData(Get(item, "source"), Get(item, "target"), Get(item, "fstype"), Get(item, "options")),
        Propagation = Get(item, "propagation"),
        Uuid = Get(item, "uuid"),
        Label = Get(item, "label")
      });
    }

    return mounts;

    static string Get(JsonElement item, string name) =>
      item.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : string.Empty;
  }

  /// <summary>
  /// Parses blocks of Name=Value lines and returns the unit files by target
  /// </summary>
  private static Dictionary<string, string> ParseUnits(string output)
  {
    var units = new Dictionary<string, string>();
    foreach (var block in output.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
    {
      var values = block.Split('\n').Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToLookup(p => p[0], p => p[1]);
      var file = values["FragmentPath"].FirstOrDefault() ?? string.Empty;
      // Units that were generated from fstab or by systemd-mount are not defined in a file
      if (values["Where"].FirstOrDefault() is { Length: > 0 } target && file.Length > 0 && !file.StartsWith("/run/"))
        units[target] = file;
    }

    return units;
  }

  private static List<MountEntry> Merge(List<MountEntry> active, List<FstabEntry> fstab, Dictionary<string, string> units)
  {
    // The last mount of a target hides the others
    var visible = active.GroupBy(m => m.Target).ToDictionary(g => g.Key, g => g.Last().Id);
    var definitions = fstab.Where(e => !e.IsSwap).GroupBy(e => e.Data.Target).ToDictionary(g => g.Key, g => g.Last());

    var merged = active.Select(mount =>
    {
      var isAutomount = mount.Active!.FsType == "autofs";
      var isVisible = visible[mount.Target] == mount.Id;
      var definition = isVisible ? definitions.GetValueOrDefault(mount.Target) : null;
      var unitFile = units.GetValueOrDefault(mount.Target, string.Empty);
      return mount with
      {
        Fstab = definition,
        UnitFile = unitFile,
        Origin = definition is not null ? MountOrigin.Fstab
          : isAutomount ? MountOrigin.Automount
          : unitFile.Length > 0 ? MountOrigin.SystemdUnit
          : MountOrigin.Temporary,
        State = definition is null || isAutomount || IsAsDefined(definition.Data, mount) ? MountState.Mounted : MountState.Different,
        IsSystem = definition is null && IsSystemMount(mount.Active)
      };
    }).ToList();

    var mounted = merged.Where(m => m.Fstab is not null).Select(m => m.Fstab!.LineIndex).ToHashSet();
    merged.AddRange(fstab.Where(e => !mounted.Contains(e.LineIndex)).Select(e => new MountEntry
    {
      Id = $"fstab-{e.LineIndex}",
      Fstab = e,
      Origin = MountOrigin.Fstab,
      State = MountState.NotMounted
    }));

    return merged.OrderBy(m => m.IsSwap).ThenBy(m => m.Target, StringComparer.Ordinal).ToList();
  }

  private static bool IsAsDefined(MountData definition, MountEntry mount)
  {
    var isOtherSource =
      definition.Source.StartsWith("UUID=") && mount.Uuid.Length > 0 && !IsSame(definition.Source[5..], mount.Uuid)
      || definition.Source.StartsWith("LABEL=") && mount.Label.Length > 0 && definition.Source[6..].Trim('"') != mount.Label;
    return !isOtherSource && MountOptions.Matches(definition, mount.Active!);

    static bool IsSame(string a, string b) => string.Equals(a.Trim('"'), b, StringComparison.OrdinalIgnoreCase);
  }

  private static bool IsSystemMount(MountData mount) =>
    VirtualTypes.Contains(mount.FsType)
    || SystemFolders.Any(f => mount.Target == f || mount.Target.StartsWith($"{f}/"))
    && mount.FsType is "tmpfs" or "overlay";
}
