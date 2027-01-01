namespace LinuxCommanderEx.Core.Features.SambaManagement;

/// <summary>
/// Knowledge about the global settings of Samba
/// </summary>
public static class SambaSettings
{
  private static readonly string[] YesNo = ["yes", "no"];
  private static readonly string[] Protocols = ["NT1", "SMB2", "SMB2_02", "SMB2_10", "SMB3", "SMB3_00", "SMB3_02", "SMB3_11"];
  private static readonly string[] Security = ["default", "auto", "if_required", "desired", "required", "mandatory", "disabled", "off"];

  /// <summary>
  /// The settings that are relevant for most servers
  /// </summary>
  public static IReadOnlyList<SambaSettingInfo> Common { get; } =
  [
    new("workgroup", "Name of the workgroup or domain", [], true),
    new("server string", "Description of the server", []),
    new("netbios name", "Name of the server for old clients", [], true),
    new("server role", "Role in a domain", ["auto", "standalone server", "member server", "active directory domain controller"], true),
    new("server min protocol", "Oldest allowed version; NT1 is not secure", Protocols),
    new("server max protocol", "Newest allowed version", Protocols),
    new("server signing", "Protection against changed data", Security),
    new("server smb encrypt", "Encryption of the connections", Security),
    new("map to guest", "Who becomes a guest instead of an error", ["Never", "Bad User", "Bad Password", "Bad Uid"]),
    new("guest account", "Linux user for guests", []),
    new("restrict anonymous", "Hides information from anonymous users: 0, 1 or 2", ["0", "1", "2"]),
    new("interfaces", "Network interfaces of the server", [], true),
    new("bind interfaces only", "Uses only these interfaces", YesNo, true),
    new("hosts allow", "If set, only these addresses can connect", []),
    new("hosts deny", "These addresses cannot connect", []),
    new("disable netbios", "Switches off the support for old clients", YesNo, true),
    new("smb ports", "Ports of the server", [], true),
    new("unix extensions", "Links and permissions for Linux clients with SMB1", YesNo),
    new("load printers", "Shares all printers", YesNo),
    new("usershare allow guests", "Users can create shares for guests", YesNo),
    new("unix password sync", "A new Samba password also changes the Linux password", YesNo),
    new("log file", "Path of the log", []),
    new("log level", "Details in the log: 0 to 10", []),
    new("max log size", "Maximum size of the log in KB", []),
  ];

  /// <param name="state">The configuration</param>
  /// <param name="isShowingAll">Whether to add options that are neither common nor set in smb.conf</param>
  public static IReadOnlyList<SambaSetting> GetSettings(SambaState state, bool isShowingAll)
  {
    var others = (isShowingAll ? state.EffectiveGlobal.Options.Concat(state.Global.Options) : state.Global.Options)
      .Where(o => !Common.Any(i => SmbConfEditor.IsSameOption(i.Name, o.Name)))
      .Select(o => new SambaSettingInfo(o.Name, string.Empty, []))
      .DistinctBy(i => i.Name.ToLowerInvariant());

    return Common.Concat(others).Select(info =>
    {
      var defined = state.Global.GetValue(info.Name);
      return new SambaSetting(info, defined ?? state.EffectiveGlobal.GetValue(info.Name) ?? string.Empty, defined is not null);
    }).ToList();
  }

  /// <summary>
  /// Lists the risks of a new value
  /// </summary>
  public static IReadOnlyList<string> GetWarnings(string name, string? value)
  {
    var warnings = new List<string>();
    if (SmbConfEditor.IsSameOption(name, "server min protocol") && value is "NT1" or "LANMAN1" or "LANMAN2" or "CORE")
      warnings.Add("SMB1 has known security problems. Use it only for very old devices.");
    if (SmbConfEditor.IsSameOption(name, "map to guest") && value is "Bad Password")
      warnings.Add("Users with a wrong password are connected as guests without a message.");
    if (SmbConfEditor.IsSameOption(name, "hosts allow") || SmbConfEditor.IsSameOption(name, "interfaces"))
      warnings.Add("Clients with other addresses can no longer connect.");
    return warnings;
  }
}
