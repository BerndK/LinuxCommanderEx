using System.IO.Enumeration;
using LinuxCommanderEx.Core.Features.UserManagement;

namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// Determines who can log in according to the access lists of the SSH server. Match blocks are not considered.
/// </summary>
public static class SshAccessEvaluator
{
  /// <param name="user">The user</param>
  /// <param name="groups">All groups of the user</param>
  /// <param name="getValue">Returns the value of a setting</param>
  public static (SshAccess Access, string Reason) Evaluate(UserAccount user, IReadOnlyList<string> groups, Func<string, string> getValue)
  {
    // The same order as in sshd
    if (FindUser("DenyUsers") is { } denied)
      return denied.Contains('@') ? (SshAccess.Restricted, $"DenyUsers {denied}") : (SshAccess.Denied, "DenyUsers");

    var allowed = FindUser("AllowUsers");
    if (allowed is null && GetList("AllowUsers").Length > 0)
      return (SshAccess.Denied, "not in AllowUsers");
    if (FindGroup("DenyGroups") is { } deniedGroup)
      return (SshAccess.Denied, $"DenyGroups {deniedGroup}");
    if (GetList("AllowGroups").Length > 0 && FindGroup("AllowGroups") is null)
      return (SshAccess.Denied, "not in AllowGroups");

    if (user.Uid == 0)
    {
      switch (getValue("PermitRootLogin"))
      {
        case "no":
          return (SshAccess.Denied, "PermitRootLogin no");
        case "prohibit-password" or "without-password":
          return (SshAccess.Restricted, "only with a key");
        case "forced-commands-only":
          return (SshAccess.Restricted, "only forced commands");
      }
    }

    return allowed?.Contains('@') == true
      ? (SshAccess.Restricted, $"AllowUsers {allowed}")
      : (SshAccess.Allowed, allowed is null ? "no restriction" : "AllowUsers");

    string[] GetList(string keyword) => getValue(keyword).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // An entry without a host is preferred, as it applies to all addresses
    string? FindUser(string keyword) => GetList(keyword)
      .Where(p => IsMatch(p.Split('@')[0], user.Username))
      .MinBy(p => p.Contains('@'));

    string? FindGroup(string keyword) => GetList(keyword).FirstOrDefault(p => groups.Any(g => IsMatch(p, g)));
  }

  /// <summary>
  /// Changes the access lists so that a user can log in
  /// </summary>
  /// <returns>The new values by keyword; empty if the lists do not have to be changed</returns>
  public static Dictionary<string, string> Allow(string username, Func<string, string> getValue)
  {
    var changes = new Dictionary<string, string>();
    var denied = Split(getValue("DenyUsers"));
    if (denied.Contains(username))
      changes["DenyUsers"] = string.Join(' ', denied.Where(u => u != username));

    var allowed = Split(getValue("AllowUsers"));
    if (allowed.Length > 0 && !allowed.Any(p => !p.Contains('@') && IsMatch(p, username)))
      changes["AllowUsers"] = string.Join(' ', allowed.Append(username));
    return changes;
  }

  /// <summary>
  /// Changes the access lists so that a user can no longer log in
  /// </summary>
  public static Dictionary<string, string> Deny(string username, Func<string, string> getValue)
  {
    var allowed = Split(getValue("AllowUsers"));
    var remaining = allowed.Where(p => p.Split('@')[0] != username).ToArray();

    // An empty list would allow everyone, and a pattern may still match the user
    if (remaining.Length > 0 && !remaining.Any(p => IsMatch(p.Split('@')[0], username)))
      return new Dictionary<string, string> {["AllowUsers"] = string.Join(' ', remaining)};
    return new Dictionary<string, string> {["DenyUsers"] = string.Join(' ', Split(getValue("DenyUsers")).Append(username).Distinct())};
  }

  private static string[] Split(string value) => value.Split(' ', StringSplitOptions.RemoveEmptyEntries);

  private static bool IsMatch(string pattern, string name) => FileSystemName.MatchesSimpleExpression(pattern, name, false);
}
