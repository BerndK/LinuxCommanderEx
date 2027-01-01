using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.SambaManagement;

/// <summary>
/// Implementation of the Samba service
/// </summary>
public partial class SambaManagementService : ISambaManagementService
{
  private const string DefaultConfigPath = "/etc/samba/smb.conf";
  private const string Separator = "=== lcx ===";

  [GeneratedRegex(@"^(?<pid>\d+)\s+(?<user>\S+)\s+(?<group>.+?)\s+(?<machine>\S+) \((?<address>.+?)\)\s+(?<protocol>\S+)\s*(?<encryption>\S*)")]
  private static partial Regex SessionRegex();

  [GeneratedRegex(@"^(?<share>\S.*?)\s+(?<pid>\d+)\s+(?<machine>\S+)\s+\S")]
  private static partial Regex ShareRegex();

  [GeneratedRegex(@"^(?<pid>\d+)\s+(?<uid>\d+)\s+(?<deny>[A-Z]+_\S+)\s+(?<access>0x\S+)\s+(?<mode>\S+)\s+(?<oplock>\S+)\s+(?<folder>/.*?)\s{2,}(?<file>\S.*?)\s{2,}(?<since>.+)$")]
  private static partial Regex OpenFileRegex();

  private readonly ICommandExecutor _executor;
  private readonly ConfigFileStore _files;
  private readonly FolderService _folders;
  private readonly ILogger<SambaManagementService> _logger;

  public SambaManagementService(ICommandExecutor executor, ILogger<SambaManagementService> logger)
  {
    _executor = executor;
    _files = new ConfigFileStore(executor);
    _folders = new FolderService(executor);
    _logger = logger;
  }

  public async Task<SambaState> GetStateAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Reading the Samba configuration");

    var output = await _executor.ExecuteOrThrowAsync(
      $"""
       command -v smbd > /dev/null || exit 0
       smbd -b | awk '$1 == "CONFIGFILE:" {"{print $2}"}'
       echo '{Separator}'
       $s testparm -s 2> /dev/null
       echo '{Separator}'
       $s testparm -sv --section-name=global 2> /dev/null
       true
       """, "Failed to read the Samba configuration", ScriptOptions.RootOptional with { IsSensitive = true }, cancellationToken);
    var parts = output.Split(Separator);
    if (parts.Length != 3)
      return new SambaState();

    var path = parts[0].Trim() is { Length: > 0 } found ? found : DefaultConfigPath;
    var content = await _files.ReadAsync(path, cancellationToken);
    var sections = SmbConfEditor.Parse(content);
    var names = sections.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var others = SmbConfEditor.Parse(parts[1]).Where(s => !names.Contains(s.Name));

    return new SambaState
    {
      IsInstalled = true,
      ConfigPath = path,
      Config = content,
      Global = sections.Find(s => s.IsGlobal) ?? new SmbSection(SmbConfEditor.GlobalSection, []),
      EffectiveGlobal = SmbConfEditor.Parse(parts[2]).Find(s => s.IsGlobal) ?? new SmbSection(SmbConfEditor.GlobalSection, []),
      Shares = sections.Select(s => new SambaShare(s, true)).Concat(others.Select(s => new SambaShare(s, false)))
        .Where(s => !s.Section.IsGlobal)
        .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
        .ToList()
    };
  }

  public async Task InstallAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Installing Samba");
    await _executor.ExecuteOrThrowAsync(
      """
      if command -v apt-get > /dev/null; then
        $s apt-get -q update && $s env DEBIAN_FRONTEND=noninteractive apt-get -q -y install samba
      elif command -v dnf > /dev/null; then $s dnf -q -y install samba samba-client
      elif command -v zypper > /dev/null; then $s zypper --non-interactive install samba samba-client
      elif command -v pacman > /dev/null; then $s pacman -S --noconfirm samba
      else echo "No supported package manager was found (apt, dnf, zypper, pacman)." >&2; exit 1
      fi < /dev/null
      """, "Failed to install Samba", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task<IReadOnlyList<string>> CheckAsync(FileChange change, CancellationToken cancellationToken = default)
  {
    var oldProblems = await GetProblemsAsync(change.OldContent, cancellationToken);
    return (await GetProblemsAsync(change.NewContent, cancellationToken)).Except(oldProblems).ToList();
  }

  public async Task SaveAsync(FileChange change, (string Path, FolderPermissions Permissions)? newFolder = null,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Changing {Path}", change.Path);

    IReadOnlyList<string> created = [];
    if (newFolder is { } folder)
      created = await _folders.CreateAsync(folder.Path, folder.Permissions, cancellationToken);

    try
    {
      await _files.WriteAsync(change, "testparm -s \"$t\" > /dev/null 2> \"$t.err\" || { cat \"$t.err\" >&2; exit 1; }", cancellationToken);
    }
    catch
    {
      await _folders.DeleteEmptyAsync(created, CancellationToken.None);
      throw;
    }

    // Fails if the server is not running. Then it reads the file when it is started.
    await _executor.ExecuteOrThrowAsync("$s smbcontrol all reload-config > /dev/null 2>&1; true",
      "The file was saved, but the server could not read it", ScriptOptions.RootRequired, cancellationToken);
  }

  public Task<FolderInfo> GetFolderAsync(string path, CancellationToken cancellationToken = default) =>
    _folders.GetAsync(path, cancellationToken);

  public async Task<IReadOnlyList<SambaUser>> GetUsersAsync(CancellationToken cancellationToken = default)
  {
    var output = await _executor.ExecuteOrThrowAsync("$s pdbedit -L -v 2> /dev/null || $s pdbedit -L -v", "Failed to list the Samba users", ScriptOptions.RootRequired, cancellationToken);
    return output.ReplaceLineEndings("\n").Split("---------------\n", StringSplitOptions.RemoveEmptyEntries)
      .Select(block => block.Split('\n').Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
        .ToLookup(p => p[0].Trim(), p => p[1].Trim()))
      .Where(values => values.Contains("Unix username"))
      .Select(values => new SambaUser
      {
        Name = Get(values, "Unix username"),
        FullName = Get(values, "Full Name"),
        IsEnabled = !Get(values, "Account Flags").Contains('D'),
        IsPasswordEmpty = Get(values, "Account Flags").Contains('N'),
        PasswordLastSet = Get(values, "Password last set")
      })
      .OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
      .ToList();

    static string Get(ILookup<string, string> values, string name) => values[name].FirstOrDefault() ?? string.Empty;
  }

  public async Task SetPasswordAsync(string username, string password, CancellationToken cancellationToken = default)
  {
    // smbpasswd reads one password per line
    if (password.Length == 0 || password.Any(char.IsControl))
      throw new ArgumentException("The password must not be empty or contain control characters.");
    ValidateUsername(username);

    _logger.LogInformation("Setting the Samba password of {Username}", username);
    await _executor.ExecuteOrThrowAsync($"$s smbpasswd -s -a {Quote(username)}", $"Failed to set the password of {username}",
      ScriptOptions.RootRequired with { Input = $"{password}\n{password}\n", IsSensitive = true }, cancellationToken);
  }

  public Task EnableUserAsync(string username, bool isEnabled, CancellationToken cancellationToken = default) =>
    ChangeUserAsync(username, isEnabled ? "-e" : "-d", isEnabled ? "enable" : "disable", cancellationToken);

  public Task DeleteUserAsync(string username, CancellationToken cancellationToken = default) =>
    ChangeUserAsync(username, "-x", "delete", cancellationToken);

  public async Task<SambaConnections> GetConnectionsAsync(CancellationToken cancellationToken = default)
  {
    // The first command fails before version 4.17
    var output = await _executor.ExecuteOrThrowAsync(
      $"""
       $s smbstatus --json 2> /dev/null && exit 0
       $s smbstatus -p 2> /dev/null
       echo '{Separator}'
       $s smbstatus -S 2> /dev/null
       echo '{Separator}'
       $s smbstatus -L 2> /dev/null
       true
       """, "Failed to list the connections", ScriptOptions.RootOptional, cancellationToken);
    return output.TrimStart().StartsWith('{') ? ParseJsonStatus(output) : ParseTextStatus(output);
  }

  public async Task DisconnectAsync(SambaSession session, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Disconnecting {User} (process {Pid})", session.User, session.Pid);

    // The number may belong to another process in the meantime
    await _executor.ExecuteOrThrowAsync(
      $$"""
        case "$(ps -o comm= -p {{session.Pid}})" in
          smbd*) $s kill {{session.Pid}};;
          *) echo "The connection does not exist any more." >&2; exit 1;;
        esac
        """, $"Failed to disconnect {session.User}", ScriptOptions.RootRequired, cancellationToken);
  }

  private async Task ChangeUserAsync(string username, string option, string verb, CancellationToken cancellationToken)
  {
    ValidateUsername(username);
    _logger.LogInformation("Samba user {Username}: {Verb}", username, verb);
    await _executor.ExecuteOrThrowAsync($"$s smbpasswd {option} {Quote(username)}", $"Failed to {verb} {username}", ScriptOptions.RootRequired, cancellationToken);
  }

  private static void ValidateUsername(string username)
  {
    // smbpasswd would take it as an option
    if (username.Length == 0 || username.StartsWith('-'))
      throw new ArgumentException("Enter a valid user name.");
  }

  private async Task<IReadOnlyList<string>> GetProblemsAsync(string content, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync(
      """
      t=$(mktemp) || exit 1
      trap 'rm -f "$t"' EXIT
      base64 -d > "$t"
      testparm -s "$t" 2>&1 > /dev/null
      true
      """, "Failed to check the configuration", new ScriptOptions { Input = ConfigFileStore.EncodeInput(content), IsSensitive = true }, cancellationToken);
    string[] signs = ["unknown parameter", "warning", "error", "ignoring", "invalid", "not valid"];
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Where(l => signs.Any(s => l.Contains(s, StringComparison.OrdinalIgnoreCase)))
      .Distinct()
      .ToList();
  }

  private static SambaConnections ParseJsonStatus(string json)
  {
    using var document = JsonDocument.Parse(json);
    var root = document.RootElement;

    var shares = GetItems(root, "tcons").ToLookup(GetPid, t => Get(t, "service"));
    var sessions = GetItems(root, "sessions").Select(s => new SambaSession
    {
      Pid = GetPid(s),
      User = Get(s, "username"),
      Client = Get(s, "remote_machine"),
      Protocol = Get(s, "session_dialect"),
      Encryption = s.TryGetProperty("encryption", out var encryption) ? Get(encryption, "cipher") : string.Empty,
      Shares = shares[GetPid(s)].Distinct().ToList()
    }).ToList();

    var users = sessions.ToLookup(s => s.Pid, s => s.User);
    var files = GetItems(root, "open_files").SelectMany(f => GetItems(f, "opens").Select(o => new SambaOpenFile(
      GetPid(o), users[GetPid(o)].FirstOrDefault() ?? string.Empty, CombinePath(Get(f, "service_path"), Get(f, "filename")),
      o.TryGetProperty("access_mask", out var access) ? Get(access, "text") : string.Empty, Get(o, "opened_at")))).ToList();
    return new SambaConnections(sessions, files);

    static IEnumerable<JsonElement> GetItems(JsonElement parent, string name) =>
      parent.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Object ? items.EnumerateObject().Select(p => p.Value) : [];

    static string Get(JsonElement item, string name) => item.TryGetProperty(name, out var value) ? value.ToString() : string.Empty;

    static int GetPid(JsonElement item) => item.TryGetProperty("server_id", out var id) ? ParseNumber(Get(id, "pid")) : 0;
  }

  private static SambaConnections ParseTextStatus(string output)
  {
    var parts = output.Split(Separator).Select(p => p.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
    if (parts.Count != 3) return new SambaConnections([], []);

    var shares = Match(parts[1], ShareRegex()).ToLookup(GetPid, m => m.Groups["share"].Value);
    var sessions = Match(parts[0], SessionRegex()).Select(m => new SambaSession
    {
      Pid = GetPid(m),
      User = m.Groups["user"].Value,
      Client = m.Groups["machine"].Value,
      Protocol = m.Groups["protocol"].Value,
      Encryption = m.Groups["encryption"].Value,
      Shares = shares[GetPid(m)].Distinct().ToList()
    }).ToList();

    var users = sessions.ToLookup(s => s.Pid, s => s.User);
    var files = Match(parts[2], OpenFileRegex()).Select(m => new SambaOpenFile(GetPid(m), users[GetPid(m)].FirstOrDefault() ?? string.Empty,
      CombinePath(m.Groups["folder"].Value, m.Groups["file"].Value), m.Groups["mode"].Value, m.Groups["since"].Value)).ToList();
    return new SambaConnections(sessions, files);

    static IEnumerable<Match> Match(string[] lines, Regex regex) => lines.Select(l => regex.Match(l)).Where(m => m.Success);

    static int GetPid(Match match) => ParseNumber(match.Groups["pid"].Value);
  }

  private static string CombinePath(string folder, string file) => file is "." or "" ? folder : $"{folder.TrimEnd('/')}/{file}";

  private static int ParseNumber(string text) =>
    int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
}
