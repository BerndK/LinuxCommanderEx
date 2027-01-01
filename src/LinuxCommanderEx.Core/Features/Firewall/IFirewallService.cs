namespace LinuxCommanderEx.Core.Features.Firewall;

/// <summary>
/// Service for the rules of ufw, firewalld or nftables. Each change is undone by the managed system itself,
/// if it is not confirmed with <see cref="KeepAsync"/> in time.
/// </summary>
public interface IFirewallService
{
  /// <summary>Whether the system is managed via SSH, so that a wrong rule could lock the user out</summary>
  bool IsRemote { get; }

  Task<FirewallState> GetStateAsync(CancellationToken cancellationToken = default);

  /// <returns>An error message, or null if the rule can be added</returns>
  string? Validate(FirewallKind kind, NewFirewallRule rule);

  Task<PendingFirewallChange> AddRuleAsync(FirewallKind kind, NewFirewallRule rule, CancellationToken cancellationToken = default);

  Task<PendingFirewallChange> DeleteRuleAsync(FirewallKind kind, FirewallRule rule, CancellationToken cancellationToken = default);

  /// <summary>
  /// Switches ufw on or off
  /// </summary>
  Task<PendingFirewallChange> SetUfwActiveAsync(bool isActive, CancellationToken cancellationToken = default);

  /// <summary>
  /// Tests whether a new connection is still possible
  /// </summary>
  /// <returns>An error message, or null if it works</returns>
  Task<string?> TestConnectionAsync(CancellationToken cancellationToken = default);

  Task KeepAsync(PendingFirewallChange change, CancellationToken cancellationToken = default);

  Task UndoAsync(PendingFirewallChange change, CancellationToken cancellationToken = default);
}
