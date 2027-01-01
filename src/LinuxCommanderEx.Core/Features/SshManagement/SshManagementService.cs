using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// Implementation of the service for the OpenSSH server
/// </summary>
public partial class SshManagementService : ISshManagementService
{
  // The user has 60 seconds; the rest is for activating and testing the configuration
  private const int RollbackSeconds = 90;
  private const int ReservedSeconds = 10;

  /// <summary>
  /// Activates the configuration. Connected clients stay connected.
  /// </summary>
  private const string ReloadFunction =
    """
    reload_sshd() {
      if [ -d /run/systemd/system ]; then
        systemctl daemon-reload
        for u in ssh sshd; do
          if systemctl is-active --quiet $u.socket; then
            systemctl stop $u.service 2> /dev/null
            systemctl restart $u.socket
            return
          fi
        done
        for u in sshd ssh; do
          if systemctl is-active --quiet $u.service; then systemctl reload $u.service; return; fi
        done
        echo "The SSH service is not running." >&2
        return 0
      fi
      if [ -s /run/sshd.pid ]; then kill -HUP "$(cat /run/sshd.pid)"; fi
    }
    """;

  // The service normally creates this folder, but not if a socket starts sshd for each connection
  private const string PrepareTest = "[ -d /run/sshd ] || $s mkdir -p -m 755 /run/sshd";

  [GeneratedRegex(@"^[A-Za-z0-9_./*?\[\]-]+\z")]
  private static partial Regex PatternRegex();

  [GeneratedRegex(@"^\s*(?<pid>\d+)\s+(?<ppid>\d+)\s+(?<start>\S+\s+\S+\s+\S+\s+\S+\s+\S+)\s+sshd(?:-session)?: (?<title>.+?)\s*$")]
  private static partial Regex ProcessRegex();

  [GeneratedRegex(@"^\S+\s+\S+\s+(?<local>\S+)\s+(?<peer>\S+):(?<port>\d+)\s+(?<users>users:.*)$")]
  private static partial Regex SocketRegex();

  [GeneratedRegex(@"pid=(?<pid>\d+),fd=(?<fd>\d+)")]
  private static partial Regex SocketUserRegex();

  private static readonly ScriptOptions RootOptional = ScriptOptions.RootOptional with { RequiredTool = "sshd" };
  private static readonly ScriptOptions RootRequired = ScriptOptions.RootRequired with { RequiredTool = "sshd" };

  private readonly ICommandExecutor _executor;
  private readonly ConfigFileStore _files;
  private readonly IUserManagementService _users;
  private readonly IConnectionTester _tester;
  private readonly ILogger<SshManagementService> _logger;

  public SshManagementService(ICommandExecutor executor, IUserManagementService users, IConnectionTester tester,
    ILogger<SshManagementService> logger)
  {
    _executor = executor;
    _files = new ConfigFileStore(executor);
    _users = users;
    _tester = tester;
    _logger = logger;
  }

  public async Task<SshdState> GetStateAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Reading the configuration of the SSH server");

    // Old versions need a client for Match blocks. This one does not exist, so that no block applies.
    var output = await _executor.ExecuteOrThrowAsync(
      $"""
       {PrepareTest}
       id -un
       $s sshd -T 2> /dev/null || $s sshd -T -C user=-,host=-,addr=192.0.2.1
       """, "Failed to read the settings of the SSH server", RootRequired, cancellationToken);
    var lines = SplitLines(output);
    var effective = lines.Skip(1).Select(l => l.Split(' ', 2)).ToLookup(p => p[0], p => p.ElementAtOrDefault(1) ?? string.Empty);

    return new SshdState(await ReadConfigAsync(cancellationToken), effective, lines[0], _tester.IsRemote);
  }

  public async Task<IReadOnlyList<SshConnection>> GetConnectionsAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving SSH connections");

    var output = await _executor.ExecuteOrThrowAsync(
      """
      echo "$SSH_CONNECTION"
      ps -eo pid=,ppid=,lstart=,args=
      echo ---
      $s ss -Htnp state established 2> /dev/null
      """, "Failed to list the connections", RootOptional, cancellationToken);
    var parts = output.ReplaceLineEndings("\n").Split("\n---\n", 2);
    return ParseConnections(parts[0].Split('\n', 2), parts.ElementAtOrDefault(1) ?? string.Empty);
  }

  public async Task<IReadOnlyList<SshUser>> GetUsersAsync(SshdState state, CancellationToken cancellationToken = default)
  {
    var allGroups = await _users.GetAllGroupsAsync(cancellationToken);
    var accounts = (await _users.GetAllUsersAsync(cancellationToken))
      .Where(u => !u.Shell.EndsWith("/nologin") && !u.Shell.EndsWith("/false") && !u.Shell.EndsWith("/sync"))
      .ToList();

    var script = new StringBuilder("count() { timeout 5 $s grep -cE '^[[:space:]]*[^#[:space:]]' \"$1\" 2> /dev/null || echo 0; }\n");
    foreach (var account in accounts)
      script.Append($"count {Quote(GetKeysPath(state, account))} | head -n 1\n");
    var counts = SplitLines(await _executor.ExecuteOrThrowAsync(script.ToString(), "Failed to count the keys", RootOptional, cancellationToken));

    return accounts.Select((account, index) =>
    {
      var groups = allGroups.Where(g => g.Gid == account.Gid || g.Members.Contains(account.Username)).Select(g => g.GroupName).ToList();
      var (access, reason) = SshAccessEvaluator.Evaluate(account, groups, k => SshdSettings.GetValue(state, k));
      return new SshUser(account, groups, access, reason, int.TryParse(counts.ElementAtOrDefault(index), out var count) ? count : 0);
    }).ToList();
  }

  public async Task<PendingSshdChange> ApplyAsync(IReadOnlyList<FileChange> changes, CancellationToken cancellationToken = default)
  {
    var id = Guid.NewGuid().ToString("N")[..12];
    _logger.LogInformation("Changing the configuration of the SSH server ({Id}): {Files}", id, string.Join(", ", changes.Select(c => c.Path)));

    var started = DateTime.UtcNow;
    var input = string.Concat(changes.Select(c =>
      $"{ConfigFileStore.Encode(c.Path)} {ConfigFileStore.GetHash(c.OldContent)} {ConfigFileStore.Encode(c.NewContent)}\n"));

    // Everything runs in one script, so that a lost connection cannot leave a half-changed configuration behind.
    // The rollback is started first, and it takes the marker "pending", so that it cannot run twice or after Keep.
    await _executor.ExecuteOrThrowAsync(
      $$"""
        d={{GetFolder(id)}}
        $s mkdir -m 700 "$d" || exit 1
        trap '$s rm -rf "$d"' EXIT
        n=0
        while read -r path hash content; do
          f=$(printf %s "$path" | base64 -d)
          {{ConfigFileStore.GetUnchangedCheck("\"$hash\"")}}
          n=$((n + 1))
          $s cp -p "$f" "$d/$n.old" && printf %s "$f" | $s tee "$d/$n.path" > /dev/null &&
            printf %s "$content" | base64 -d | $s tee "$d/$n.new" > /dev/null || exit 1
        done
        $s tee "$d/restore.sh" > /dev/null << 'END_OF_SCRIPT'
        {{ReloadFunction}}
        d={{GetFolder(id)}}
        mv "$d/pending" "$d/undone" 2> /dev/null || exit 3
        for p in "$d"/*.path; do cat "${p%.path}.old" > "$(cat "$p")"; done
        [ "$1" = no-reload ] || reload_sshd
        sh "$d/cleanup.sh"
        END_OF_SCRIPT
        $s tee "$d/cleanup.sh" > /dev/null << 'END_OF_SCRIPT'
        rm -rf {{GetFolder(id)}}
        if [ -e {{GetBootUnit(id)}} ]; then
          systemctl disable --quiet lcx-sshd-{{id}}-boot.service 2> /dev/null
          rm -f {{GetBootUnit(id)}}
          systemctl daemon-reload
        fi
        END_OF_SCRIPT
        $s tee "$d/activate.sh" > /dev/null << 'END_OF_SCRIPT'
        {{ReloadFunction}}
        reload_sshd
        END_OF_SCRIPT
        $s touch "$d/pending" || exit 1
        trap - EXIT

        # The timer does not survive a reboot
        if [ -d /run/systemd/system ]; then
          $s tee {{GetBootUnit(id)}} > /dev/null << 'END_OF_UNIT'
        [Unit]
        Description=Restore the SSH configuration that was not confirmed in LinuxCommanderEx
        After=ssh.service sshd.service ssh.socket sshd.socket

        [Service]
        Type=oneshot
        ExecStart=/bin/sh {{GetFolder(id)}}/restore.sh

        [Install]
        WantedBy=multi-user.target
        END_OF_UNIT
          $s systemctl enable --quiet lcx-sshd-{{id}}-boot.service 2> /dev/null
        fi

        if ! $s systemd-run --quiet --collect --unit=lcx-sshd-{{id}} --on-active={{RollbackSeconds}} --timer-property=AccuracySec=1s \
          /bin/sh "$d/restore.sh" 2> /dev/null; then
          $s sh -c "nohup setsid sh -c 'sleep {{RollbackSeconds}}; sh $d/restore.sh' > /dev/null 2>&1 < /dev/null &"
        fi

        i=0
        while [ $i -lt $n ]; do
          i=$((i + 1))
          f=$($s cat "$d/$i.path")
          $s cp -p "$f" "$f{{ConfigFileStore.BackupSuffix}}" && $s cat "$d/$i.new" | $s tee "$f" > /dev/null || failed=1
        done
        {{PrepareTest}}
        if [ -n "$failed" ] || ! $s sshd -t; then
          $s sh "$d/restore.sh" no-reload
          $s systemctl stop lcx-sshd-{{id}}.timer 2> /dev/null
          echo "Nothing was changed." >&2
          exit 1
        fi
        $s sh "$d/activate.sh" || { $s sh "$d/restore.sh"; echo "The old configuration was restored." >&2; exit 1; }
        """, "The new configuration cannot be used", RootRequired with { Input = input, IsSensitive = true }, cancellationToken);

    return new PendingSshdChange(id, started.AddSeconds(RollbackSeconds - ReservedSeconds));
  }

  public async Task<string?> TestConnectionAsync(int? port, CancellationToken cancellationToken = default)
  {
    // The server needs a moment to activate the configuration
    if (_tester.IsRemote)
      await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
    return await _tester.TestAsync(port, cancellationToken);
  }

  public async Task KeepAsync(PendingSshdChange change, int? port, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Keeping the configuration of the SSH server ({Id})", change.Id);
    await _executor.ExecuteOrThrowAsync(
      $$"""
        d={{GetFolder(change.Id)}}
        $s true || exit 1
        $s mv "$d/pending" "$d/kept" 2> /dev/null || { echo "The time was over. The old configuration was restored." >&2; exit 1; }
        $s systemctl stop lcx-sshd-{{change.Id}}.timer 2> /dev/null
        $s sh "$d/cleanup.sh"
        """, "The new configuration was not kept", RootRequired, cancellationToken);
    if (port is { } newPort)
      _tester.ChangePort(newPort);
  }

  public async Task UndoAsync(PendingSshdChange change, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Restoring the configuration of the SSH server ({Id})", change.Id);

    // Without the folder, the rollback has already done it
    await _executor.ExecuteOrThrowAsync(
      $$"""
        d={{GetFolder(change.Id)}}
        $s true || exit 1
        if $s test -e "$d/pending"; then $s sh "$d/restore.sh"; fi
        $s systemctl stop lcx-sshd-{{change.Id}}.timer 2> /dev/null
        exit 0
        """, "Failed to restore the old configuration", RootRequired, cancellationToken);
  }

  public async Task DisconnectAsync(SshConnection connection, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Disconnecting {User} (process {Pid})", connection.User, connection.Pid);

    // The number may belong to another process in the meantime
    await _executor.ExecuteOrThrowAsync(
      $$"""
        started=$(ps -o lstart= -p {{connection.Pid}})
        if ps -o args= -p {{connection.Pid}} | grep -Eq '^sshd(-session)?: ' && [ "$(echo $started)" = {{Quote(connection.Since)}} ]; then
          $s kill {{connection.Pid}}
        else
          echo "The connection does not exist any more." >&2
          exit 1
        fi
        """, $"Failed to disconnect {connection.User}", RootRequired, cancellationToken);
  }

  public async Task<string> GetLogAsync(int? lines, CancellationToken cancellationToken = default) =>
    await _executor.ExecuteOrThrowAsync(
      $"$s journalctl --no-pager --lines={lines?.ToString(CultureInfo.InvariantCulture) ?? "all"} -t sshd -t sshd-session -t sshd-auth",
      "Failed to read the log", RootOptional, cancellationToken);

  public async Task<AuthorizedKeysFile> GetKeysAsync(SshdState state, SshUser user, CancellationToken cancellationToken = default)
  {
    var path = GetKeysPath(state, user.Account);
    return new AuthorizedKeysFile(path, await _files.ReadAsync(path, cancellationToken));
  }

  public async Task SaveKeysAsync(SshUser user, FileChange change, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Changing the keys of {User} in {Path}", user.Name, change.Path);

    var script =
      $$"""
        s=
        f={{Quote(change.Path)}}
        {{ConfigFileStore.GetUnchangedCheck(ConfigFileStore.GetHash(change.OldContent))}}
        umask 077
        mkdir -p "$(dirname "$f")" || exit 1
        if [ -e "$f" ]; then cp -p "$f" "$f{{ConfigFileStore.BackupSuffix}}" || exit 1; fi
        base64 -d > "$f" || exit 1
        if command -v restorecon > /dev/null; then restorecon -R "$(dirname "$f")" 2> /dev/null; fi
        exit 0
        """.ReplaceLineEndings("\n");

    // Within the home directory, the commands run as this user: root would follow links to other files
    var isInHome = user.Account.HomeDirectory.Length > 1 && change.Path.StartsWith($"{user.Account.HomeDirectory.TrimEnd('/')}/");
    var command = isInHome && user.Account.Uid != 0
      ? $"$s su -s /bin/sh -c {Quote(script)} -- {Quote(user.Name)}"
      : $"$s sh -c {Quote(script)}";
    await _executor.ExecuteOrThrowAsync(command, $"Failed to save the keys of {user.Name}",
      RootRequired with { Input = ConfigFileStore.EncodeInput(change.NewContent), IsSensitive = true }, cancellationToken);
  }

  // Restores the old configuration after a reboot
  private static string GetBootUnit(string id) => $"/etc/systemd/system/lcx-sshd-{id}-boot.service";

  private static string GetFolder(string id) => $"/var/lib/lcx-sshd-{id}";

  private async Task<SshdConfig> ReadConfigAsync(CancellationToken cancellationToken)
  {
    var files = new Dictionary<string, string>();
    var includes = new Dictionary<string, IReadOnlyList<string>>();
    var paths = new Queue<string>([SshdConfig.MainPath]);
    while (paths.TryDequeue(out var path))
    {
      if (files.ContainsKey(path)) continue;

      files[path] = await _files.ReadAsync(path, cancellationToken);
      foreach (var pattern in SshdConfig.GetIncludePatterns(files[path]).Where(p => !includes.ContainsKey(p)))
      {
        includes[pattern] = await FindFilesAsync(pattern, cancellationToken);
        foreach (var file in includes[pattern])
          paths.Enqueue(file);
      }
    }

    return files[SshdConfig.MainPath].Length > 0
      ? new SshdConfig(files, includes)
      : throw new InvalidOperationException($"{SshdConfig.MainPath} does not exist or is empty.");
  }

  private async Task<IReadOnlyList<string>> FindFilesAsync(string pattern, CancellationToken cancellationToken)
  {
    // The pattern must not be quoted, so it must not contain anything that is special for the shell
    if (!PatternRegex().IsMatch(pattern))
      throw new InvalidOperationException($"The include '{pattern}' of the SSH configuration is not supported.");

    var script = $"for f in {pattern}; do if [ -f \"$f\" ]; then echo \"$f\"; fi; done";
    return SplitLines(await _executor.ExecuteOrThrowAsync($"$s sh -c {Quote(script)}", $"Failed to find {pattern}", RootRequired, cancellationToken));
  }

  private static string GetKeysPath(SshdState state, UserAccount account)
  {
    var pattern = SshdSettings.GetValue(state, "AuthorizedKeysFile").Split(' ')[0];
    if (pattern.Length == 0 || pattern == "none")
      pattern = ".ssh/authorized_keys";

    var path = pattern.Replace("%%", "\0")
      .Replace("%h", account.HomeDirectory)
      .Replace("%u", account.Username)
      .Replace("%U", account.Uid.ToString(CultureInfo.InvariantCulture))
      .Replace("\0", "%");
    return path.StartsWith('/') ? path : $"{account.HomeDirectory.TrimEnd('/')}/{path}";
  }

  /// <summary>
  /// Combines the processes, whose titles contain the user and the terminal, with the network connections.
  /// Each client has a process of root, e.g. "sshd: bob [priv]", with a child of the user, e.g. "sshd: bob@pts/0".
  /// For root there is only one process.
  /// </summary>
  private static List<SshConnection> ParseConnections(string[] processOutput, string socketOutput)
  {
    var own = processOutput[0].Split(' '); // client address and port, server address and port
    var processes = SplitLines(processOutput.ElementAtOrDefault(1) ?? string.Empty)
      .Select(l => ProcessRegex().Match(l))
      .Where(m => m.Success)
      .Select(m => new
      {
        Pid = GetNumber(m, "pid"),
        ParentPid = GetNumber(m, "ppid"),
        Since = string.Join(' ', m.Groups["start"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
        Title = m.Groups["title"].Value
      })
      .Where(p => !p.Title.Contains("[listener]") && !p.Title.StartsWith('/'))
      .ToDictionary(p => p.Pid);

    // Forwarded ports also belong to the process, but the client connection was opened first
    var sockets = SplitLines(socketOutput)
      .Select(l => SocketRegex().Match(l))
      .Where(m => m.Success)
      .SelectMany(m => SocketUserRegex().Matches(m.Groups["users"].Value).Select(u => new
      {
        Pid = GetNumber(u, "pid"),
        Descriptor = GetNumber(u, "fd"),
        Address = NormalizeAddress(m.Groups["peer"].Value),
        Port = GetNumber(m, "port")
      }))
      .GroupBy(s => s.Pid)
      .ToDictionary(g => g.Key, g => g.MinBy(s => s.Descriptor)!);

    return processes.Values
      .Where(p => !processes.ContainsKey(p.ParentPid) && !p.Title.EndsWith("[net]"))
      .Select(p =>
      {
        var titles = processes.Values.Where(c => c.ParentPid == p.Pid).Select(c => c.Title).Prepend(p.Title)
          .Where(t => t.Contains('@')).Select(t => t.Split('@', 2)).ToList();
        var user = titles.Count > 0 ? titles[0][0] : p.Title.EndsWith("[priv]") ? p.Title.Split(' ')[0] : string.Empty;
        var socket = sockets.GetValueOrDefault(p.Pid);
        return new SshConnection
        {
          Pid = p.Pid,
          User = user is "unknown" ? string.Empty : user,
          Terminals = string.Join(", ", titles.Select(t => t[1]).Distinct()),
          Since = p.Since,
          ClientAddress = socket?.Address ?? string.Empty,
          ClientPort = socket?.Port ?? 0,
          IsOwn = socket is not null && own.Length == 4 && NormalizeAddress(own[0]) == socket.Address
                  && own[1] == socket.Port.ToString(CultureInfo.InvariantCulture)
        };
      })
      .OrderBy(c => c.User)
      .ThenBy(c => c.Pid)
      .ToList();

    static int GetNumber(Match match, string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    // IPv4 clients of an IPv6 socket
    static string NormalizeAddress(string address)
    {
      address = address.Trim('[', ']');
      return address.StartsWith("::ffff:") ? address[7..] : address;
    }
  }

  private static string[] SplitLines(string output) =>
    output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
