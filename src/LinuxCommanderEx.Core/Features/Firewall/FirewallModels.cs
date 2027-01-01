namespace LinuxCommanderEx.Core.Features.Firewall;

public enum FirewallKind
{
  Ufw,
  Firewalld,
  Nftables
}

/// <summary>
/// What a rule does. "Limit" allows a connection, but not too many of them within a short time.
/// </summary>
public enum FirewallAction
{
  Allow,
  Deny,
  Reject,
  Limit
}

/// <summary>
/// A rule as the system shows it. Texts are empty if they are not restricted or not known.
/// </summary>
/// <param name="Id">Identifies the rule, and contains what is needed to delete it</param>
/// <param name="Group">Zone of firewalld, or table and chain of nftables; empty for ufw</param>
/// <param name="Action">What it does, e.g. allow</param>
/// <param name="Target">The port or service</param>
/// <param name="Source">Where the connection comes from</param>
/// <param name="Text">The complete rule</param>
/// <param name="CanDelete">Whether it can be deleted here and restored again</param>
public record FirewallRule(string Id, string Group, string Action, string Target, string Source, string Text, bool CanDelete);

/// <param name="Kind">The firewall that is used</param>
/// <param name="IsActive">Whether the rules are in effect</param>
/// <param name="Policy">What happens with other connections</param>
/// <param name="Rules">All rules</param>
/// <param name="Groups">The zones or chains to which a rule can be added</param>
/// <param name="Actions">The actions that are supported for new rules</param>
public record FirewallState(FirewallKind Kind, bool IsActive, string Policy, IReadOnlyList<FirewallRule> Rules, IReadOnlyList<string> Groups,
  IReadOnlyList<FirewallAction> Actions);

/// <summary>
/// A rule for incoming connections to add
/// </summary>
/// <param name="Group">One of <see cref="FirewallState.Groups"/>, or empty if there are none</param>
/// <param name="Action">What to do</param>
/// <param name="Port">A port, or a range like 8000:8010; empty for all</param>
/// <param name="Protocol">tcp, udp, or empty for both</param>
/// <param name="Source">Address or network; empty for all</param>
/// <param name="Comment">Description, may be empty</param>
public record NewFirewallRule(string Group, FirewallAction Action, string Port, string Protocol, string Source, string Comment);

/// <summary>
/// A change that is undone automatically if it is not confirmed
/// </summary>
/// <param name="Id">Identifies the change on the managed system</param>
/// <param name="Deadline">When it is undone at the latest (UTC)</param>
public record PendingFirewallChange(string Id, DateTime Deadline);
