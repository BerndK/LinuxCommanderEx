namespace LinuxCommanderEx.Core.Features.UserManagement;

/// <summary>
/// State of the password of a user
/// </summary>
public enum PasswordState
{
  /// <summary>Only root can read it</summary>
  Unknown,

  /// <summary>The user can log in with a password</summary>
  Set,

  /// <summary>There is a password, but it is locked</summary>
  Locked,

  /// <summary>There is no valid password, so that a login with a password is not possible</summary>
  None,

  /// <summary>The user can log in without a password</summary>
  Empty
}

/// <summary>
/// User account information
/// </summary>
public record UserAccount
{
  private const int FirstRegularUid = 1000;
  private const int NobodyUid = 65534;

  public string Username { get; init; } = string.Empty;
  public int Uid { get; init; }
  public int Gid { get; init; }
  public string HomeDirectory { get; init; } = string.Empty;
  public string Shell { get; init; } = string.Empty;
  public string FullName { get; init; } = string.Empty;
  public PasswordState PasswordState { get; init; }

  /// <summary>
  /// Whether the account belongs to the system or a service. Root counts as a regular user.
  /// </summary>
  public bool IsSystemAccount => Uid is > 0 and < FirstRegularUid or NobodyUid;
}

/// <summary>
/// Group information
/// </summary>
public record GroupInfo
{
  public string GroupName { get; init; } = string.Empty;
  public int Gid { get; init; }

  /// <summary>Does not contain the users that have this group as their primary group</summary>
  public List<string> Members { get; init; } = new();
}

/// <summary>
/// Details of a user that are too slow to be read for all users
/// </summary>
public record UserDetails
{
  /// <summary>All groups, starting with the primary group</summary>
  public List<string> Groups { get; init; } = new();

  /// <summary>As reported by the system. Empty if it is not available.</summary>
  public string LastLogin { get; init; } = string.Empty;

  /// <summary>Expiry of password and account, as reported by the system. Empty if it is not available.</summary>
  public string PasswordAging { get; init; } = string.Empty;
}

/// <summary>
/// The changeable data of a user
/// </summary>
/// <param name="FullName">Full name, may be followed by more fields that are separated by commas</param>
/// <param name="Shell">Login shell; empty uses the default of the system for a new user</param>
/// <param name="Groups">All groups except the primary group</param>
public record UserSettings(string FullName, string Shell, IReadOnlyCollection<string> Groups);
