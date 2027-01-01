using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// Describes a setting of the SSH server
/// </summary>
/// <param name="Keyword">Name in sshd_config</param>
/// <param name="Description">Short explanation</param>
/// <param name="Values">The allowed values, or empty for any text</param>
/// <param name="IsList">Whether several values that are separated by spaces are allowed</param>
public record SshdSettingInfo(string Keyword, string Description, IReadOnlyList<string> Values, bool IsList = false);

/// <summary>
/// A setting of the SSH server
/// </summary>
/// <param name="Info">Describes the setting</param>
/// <param name="Value">The effective value; empty if it is not set</param>
/// <param name="DefinedIn">File and line, or empty for the default value</param>
public record SshdSetting(SshdSettingInfo Info, string Value, string DefinedIn);

/// <summary>
/// The configuration of the SSH server and what is needed to judge changes of it
/// </summary>
/// <param name="Config">The configuration files</param>
/// <param name="Effective">The effective values by lower-case keyword</param>
/// <param name="CurrentUser">The user that runs the commands</param>
/// <param name="IsRemote">Whether the system is managed via SSH</param>
public record SshdState(SshdConfig Config, ILookup<string, string> Effective, string CurrentUser, bool IsRemote);

/// <summary>
/// A client that is connected to the SSH server
/// </summary>
public record SshConnection
{
  public int Pid { get; init; }

  /// <summary>Empty while the client is logging in</summary>
  public string User { get; init; } = string.Empty;
  public string ClientAddress { get; init; } = string.Empty;
  public int ClientPort { get; init; }
  public string Terminals { get; init; } = string.Empty;

  /// <summary>As reported by the system</summary>
  public string Since { get; init; } = string.Empty;

  /// <summary>Whether this application uses it</summary>
  public bool IsOwn { get; init; }
}

public enum SshAccess
{
  Allowed,

  /// <summary>Only from some addresses, or only with a key</summary>
  Restricted,
  Denied
}

/// <summary>
/// A user that can log in, and whether the SSH server permits it
/// </summary>
public record SshUser(UserAccount Account, IReadOnlyList<string> Groups, SshAccess Access, string Reason, int KeyCount)
{
  public string Name => Account.Username;
}

/// <summary>
/// A public key in an authorized_keys file
/// </summary>
/// <param name="Type">Type, e.g. ssh-ed25519</param>
/// <param name="Fingerprint">SHA256 fingerprint</param>
/// <param name="Comment">Usually the owner of the key</param>
/// <param name="Options">Restrictions; may be empty</param>
/// <param name="LineIndex">Index of the line in the file</param>
/// <param name="RawLine">The line in the file</param>
public record AuthorizedKey(string Type, string Fingerprint, string Comment, string Options, int LineIndex, string RawLine);

/// <summary>
/// The authorized_keys file of a user
/// </summary>
public record AuthorizedKeysFile(string Path, string Content)
{
  public IReadOnlyList<AuthorizedKey> Keys => AuthorizedKeysEditor.Parse(Content);
}

/// <summary>
/// A saved configuration that is undone automatically unless it is confirmed
/// </summary>
/// <param name="Id">Identifies the change on the server</param>
/// <param name="Deadline">The time until which it must be confirmed</param>
public record PendingSshdChange(string Id, DateTime Deadline);
