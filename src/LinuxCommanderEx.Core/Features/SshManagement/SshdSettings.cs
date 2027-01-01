namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// Knowledge about the settings of the SSH server
/// </summary>
public static class SshdSettings
{
  private static readonly string[] YesNo = ["yes", "no"];

  /// <summary>
  /// The settings that are relevant for most servers
  /// </summary>
  public static IReadOnlyList<SshdSettingInfo> Common { get; } =
  [
    new("Port", "Ports of the server", [], true),
    new("ListenAddress", "Addresses of the server; empty for all", [], true),
    new("PermitRootLogin", "Login as root; prohibit-password: only with a key", ["yes", "prohibit-password", "forced-commands-only", "no"]),
    new("PasswordAuthentication", "Login with a password", YesNo),
    new("PubkeyAuthentication", "Login with a key", YesNo),
    new("KbdInteractiveAuthentication", "Login with questions, e.g. password or one-time code via PAM", YesNo),
    new("PermitEmptyPasswords", "Login of users without a password", YesNo),
    new("UsePAM", "Uses the login rules of the system", YesNo),
    new("AllowUsers", "If set, only these users can log in", [], true),
    new("DenyUsers", "These users cannot log in", [], true),
    new("AllowGroups", "If set, only members of these groups can log in", [], true),
    new("DenyGroups", "Members of these groups cannot log in", [], true),
    new("AuthorizedKeysFile", "Files with the keys of a user", [], true),
    new("MaxAuthTries", "Attempts to log in per connection", []),
    new("MaxSessions", "Sessions per connection", []),
    new("MaxStartups", "Connections that are logging in at the same time", []),
    new("LoginGraceTime", "Seconds for logging in", []),
    new("ClientAliveInterval", "Seconds without data until the client is checked; 0: never", []),
    new("ClientAliveCountMax", "Failed checks until the client is disconnected", []),
    new("X11Forwarding", "Shows graphical programs on the client", YesNo),
    new("AllowTcpForwarding", "Port forwarding", ["yes", "no", "local", "remote"]),
    new("AllowAgentForwarding", "Forwards the key agent of the client", YesNo),
    new("GatewayPorts", "Other computers can use forwarded ports", ["yes", "no", "clientspecified"]),
    new("PermitTunnel", "Network tunnels", ["yes", "no", "point-to-point", "ethernet"]),
    new("PrintMotd", "Shows the message of the day", YesNo),
    new("Banner", "File that is shown before the login", []),
    new("UseDNS", "Looks up the names of the clients", YesNo),
    new("LogLevel", "Details in the log", ["QUIET", "FATAL", "ERROR", "INFO", "VERBOSE", "DEBUG", "DEBUG1", "DEBUG2", "DEBUG3"]),
    new("Subsystem", "Command for SFTP, e.g. sftp internal-sftp", []),
  ];

  /// <summary>
  /// Combines the effective values with the lines that define them
  /// </summary>
  /// <param name="state">The configuration</param>
  /// <param name="isShowingAll">Whether to add the less common settings</param>
  public static IReadOnlyList<SshdSetting> GetSettings(SshdState state, bool isShowingAll)
  {
    var infos = Common.AsEnumerable();
    if (isShowingAll)
    {
      var known = Common.Select(i => i.Keyword.ToLowerInvariant()).ToHashSet();
      infos = infos.Concat(state.Effective.Select(e => e.Key).Where(k => !known.Contains(k)).Order()
        .Select(k => new SshdSettingInfo(state.Config.Find(k).FirstOrDefault()?.Keyword ?? k, string.Empty, [])));
    }

    return infos.Select(info => new SshdSetting(info, GetValue(state, info.Keyword), GetLocation(state.Config, info.Keyword))).ToList();
  }

  /// <summary>
  /// Gets the effective value; several values are separated by spaces
  /// </summary>
  public static string GetValue(SshdState state, string keyword)
  {
    // sshd reports the address together with the port, also if none is configured
    if (keyword.Equals("ListenAddress", StringComparison.OrdinalIgnoreCase))
      return string.Join(' ', state.Config.Find(keyword).Select(l => l.Value));

    var value = string.Join(' ', state.Effective[keyword.ToLowerInvariant()]);
    return value switch
    {
      "without-password" => "prohibit-password", // old name of the same value
      "none" when keyword is "Banner" => string.Empty,
      _ => value
    };
  }

  /// <returns>An error message, or null if the value may be valid. The final check is up to sshd.</returns>
  public static string? Validate(SshdSettingInfo info, string value)
  {
    if (value.Any(char.IsControl)) return "The value must not contain control characters.";
    if (info.Keyword == "Port" && value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(p => !ushort.TryParse(p, out var port) || port == 0))
      return "Ports must be numbers from 1 to 65535.";
    return value.Length > 0 && info.Values.Count > 0 && !info.Values.Contains(value) ? "Select one of the values." : null;
  }

  /// <summary>
  /// Lists the risks of a change
  /// </summary>
  /// <param name="state">The current configuration</param>
  /// <param name="users">The users with their keys</param>
  /// <param name="values">The new values by keyword</param>
  public static IReadOnlyList<string> GetWarnings(SshdState state, IReadOnlyList<SshUser> users, IReadOnlyDictionary<string, string> values)
  {
    var warnings = new List<string> {"A wrong setting can lock you out of the system."};

    if (values.ContainsKey("Port") || values.ContainsKey("ListenAddress"))
      warnings.Add("Port or address: the firewall and SELinux must allow the new one, and clients must be changed.");

    var isPasswordOff = values.GetValueOrDefault("PasswordAuthentication") == "no";
    if (isPasswordOff && users.All(u => u.KeyCount == 0))
      warnings.Add("Login with a password is switched off, but no user has a key.");
    else if (isPasswordOff && state.IsRemote && users.All(u => u.Name != state.CurrentUser || u.KeyCount == 0))
      warnings.Add($"Login with a password is switched off, but '{state.CurrentUser}' has no key.");
    if (values.GetValueOrDefault("PubkeyAuthentication") == "no")
      warnings.Add("Login with a key is switched off. Make sure that a login with a password is possible.");
    if (values.GetValueOrDefault("PermitEmptyPasswords") == "yes")
      warnings.Add("Users without a password can log in from the network.");

    if (state.IsRemote && users.FirstOrDefault(u => u.Name == state.CurrentUser) is { } current)
    {
      var (access, reason) = SshAccessEvaluator.Evaluate(current.Account, current.Groups, k => values.GetValueOrDefault(k) ?? GetValue(state, k));
      if (access != SshAccess.Allowed && (access, reason) != (current.Access, current.Reason))
        warnings.Add($"You are connected as '{current.Name}'. New access: {access.ToString().ToLowerInvariant()} ({reason}).");
    }

    if (state.Config.HasMatchBlocks)
      warnings.Add("There are Match blocks. They may still set other values for some users or addresses.");
    return warnings;
  }

  private static string GetLocation(SshdConfig config, string keyword) =>
    config.Find(keyword) is [var first, ..] ? $"{Path.GetFileName(first.File)}:{first.LineIndex + 1}" : string.Empty;
}
