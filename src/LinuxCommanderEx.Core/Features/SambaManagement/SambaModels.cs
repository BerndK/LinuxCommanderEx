namespace LinuxCommanderEx.Core.Features.SambaManagement;

/// <summary>
/// An option in smb.conf
/// </summary>
/// <param name="Name">Name as written in the file</param>
/// <param name="Value">Value; lines that were split with a backslash are joined</param>
/// <param name="LineIndex">Index of the first line</param>
/// <param name="LineCount">Number of lines</param>
public record SmbOption(string Name, string Value, int LineIndex, int LineCount);

/// <summary>
/// A section of smb.conf: [global] or a share
/// </summary>
public record SmbSection(string Name, IReadOnlyList<SmbOption> Options)
{
  public bool IsGlobal => Name.Equals(SmbConfEditor.GlobalSection, StringComparison.OrdinalIgnoreCase);

  /// <summary>
  /// Gets a value, also if another name of the option is used, e.g. "writeable" for "read only"
  /// </summary>
  public string? GetValue(string name) => SmbConfEditor.GetValue(this, name);
}

/// <summary>
/// A share
/// </summary>
/// <param name="Section">The options of the share</param>
/// <param name="IsEditable">Whether it is defined in smb.conf itself, not in an included file or the registry</param>
public record SambaShare(SmbSection Section, bool IsEditable)
{
  public string Name => Section.Name;
  public string Path => Section.GetValue("path") ?? string.Empty;
  public string Comment => Section.GetValue("comment") ?? string.Empty;
  public bool IsReadOnly => Section.GetValue("read only") != "no";
  public bool IsBrowseable => Section.GetValue("browseable") != "no";
  public bool IsGuestAllowed => Section.GetValue("guest ok") == "yes";
  public string ValidUsers => Section.GetValue("valid users") ?? string.Empty;
}

/// <summary>
/// Describes a global setting
/// </summary>
/// <param name="Name">Name in smb.conf</param>
/// <param name="Description">Short explanation</param>
/// <param name="Values">The usual values, or empty for any text</param>
/// <param name="NeedsRestart">Whether reloading the configuration is not enough</param>
public record SambaSettingInfo(string Name, string Description, IReadOnlyList<string> Values, bool NeedsRestart = false);

/// <param name="Info">Describes the setting</param>
/// <param name="Value">The effective value</param>
/// <param name="IsDefined">Whether it is set in smb.conf, otherwise it is the default value</param>
public record SambaSetting(SambaSettingInfo Info, string Value, bool IsDefined);

/// <summary>
/// The configuration of the Samba server
/// </summary>
public record SambaState
{
  public bool IsInstalled { get; init; }
  public string ConfigPath { get; init; } = string.Empty;
  public string Config { get; init; } = string.Empty;
  public IReadOnlyList<SambaShare> Shares { get; init; } = [];

  /// <summary>The section [global] of smb.conf</summary>
  public SmbSection Global { get; init; } = new(SmbConfEditor.GlobalSection, []);

  /// <summary>All effective global options, including the default values</summary>
  public SmbSection EffectiveGlobal { get; init; } = new(SmbConfEditor.GlobalSection, []);
}

/// <summary>
/// A user with a Samba password
/// </summary>
public record SambaUser
{
  public string Name { get; init; } = string.Empty;
  public string FullName { get; init; } = string.Empty;
  public bool IsEnabled { get; init; }

  /// <summary>Whether the user can log in without a password</summary>
  public bool IsPasswordEmpty { get; init; }

  /// <summary>As reported by the system</summary>
  public string PasswordLastSet { get; init; } = string.Empty;
}

/// <summary>
/// A connected client
/// </summary>
public record SambaSession
{
  public int Pid { get; init; }
  public string User { get; init; } = string.Empty;
  public string Client { get; init; } = string.Empty;
  public string Protocol { get; init; } = string.Empty;
  public string Encryption { get; init; } = string.Empty;
  public IReadOnlyList<string> Shares { get; init; } = [];
}

/// <summary>
/// A file that is opened by a client
/// </summary>
public record SambaOpenFile(int Pid, string User, string Path, string Access, string Since);

public record SambaConnections(IReadOnlyList<SambaSession> Sessions, IReadOnlyList<SambaOpenFile> OpenFiles);
