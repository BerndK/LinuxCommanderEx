using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.Firewall;

/// <summary>
/// Implementation of the firewall service
/// </summary>
public class FirewallService(ICommandExecutor executor, IConnectionTester tester, ILogger<FirewallService> logger) : IFirewallService
{
  // The user has 60 seconds; the rest is for activating and testing the change
  private const int RollbackSeconds = 90;
  private const int ReservedSeconds = 10;

  public bool IsRemote => tester.IsRemote;

  public async Task<FirewallState> GetStateAsync(CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Reading the firewall rules");

    // The one that is active, otherwise the one that is installed. nftables is the base of the others, so it comes last.
    // An inactive ufw leaves empty chains behind, and docker adds some, too. Own rules are usually in a table of the family inet.
    var output = await executor.ExecuteOrThrowAsync(
      """
      $s true || exit 1
      has() { command -v "$1" > /dev/null; }
      if has ufw && $s ufw status | grep -q '^Status: active'; then echo Ufw
      elif has firewall-cmd && $s firewall-cmd --state > /dev/null 2>&1; then echo Firewalld
      elif has nft && $s nft list tables 2> /dev/null | grep -q '^table inet'; then echo Nftables
      elif has ufw; then echo Ufw
      elif has nft; then echo Nftables
      fi
      """, "Failed to find the firewall", ScriptOptions.RootRequired, cancellationToken);
    if (!Enum.TryParse<FirewallKind>(output.Trim(), out var kind))
      throw new InvalidOperationException("There is no supported firewall (ufw, firewalld or nftables), or firewalld is not running.");

    var backend = GetBackend(kind);
    return backend.ParseState(await executor.ExecuteOrThrowAsync($"$s sh -c {ShellHelper.Quote(backend.StateScript)}",
      "Failed to read the firewall rules", ScriptOptions.RootRequired, cancellationToken));
  }

  public string? Validate(FirewallKind kind, NewFirewallRule rule) => GetBackend(kind).Validate(rule);

  public Task<PendingFirewallChange> AddRuleAsync(FirewallKind kind, NewFirewallRule rule, CancellationToken cancellationToken = default)
  {
    if (Validate(kind, rule) is { } error) throw new ArgumentException(error, nameof(rule));

    logger.LogInformation("Adding a rule to the firewall: {Rule}", rule);
    return ApplyAsync(GetBackend(kind).Add(rule), cancellationToken);
  }

  public Task<PendingFirewallChange> DeleteRuleAsync(FirewallKind kind, FirewallRule rule, CancellationToken cancellationToken = default)
  {
    if (!rule.CanDelete) throw new ArgumentException("This rule could not be restored.", nameof(rule));

    logger.LogInformation("Deleting a rule from the firewall: {Rule}", rule.Text);
    return ApplyAsync(GetBackend(kind).Delete(rule), cancellationToken);
  }

  public Task<PendingFirewallChange> SetUfwActiveAsync(bool isActive, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Changing the state of the firewall, active: {IsActive}", isActive);
    return ApplyAsync(FirewallBackend.SetUfwActive(isActive), cancellationToken);
  }

  /// <summary>
  /// Everything runs in one script, and the rollback is started before the change, as the connection may be lost by it.
  /// The rollback takes the marker "pending", so that it cannot run twice or after Keep.
  /// </summary>
  private async Task<PendingFirewallChange> ApplyAsync(FirewallChange change, CancellationToken cancellationToken)
  {
    var id = Guid.NewGuid().ToString("N")[..12];
    var started = DateTime.UtcNow;
    var folder = GetFolder(id);
    const string environment = "PATH=\"$PATH:/usr/local/sbin:/usr/sbin:/sbin\"; LC_ALL=C.UTF-8; export PATH LC_ALL";
    await executor.ExecuteOrThrowAsync(
      $$"""
        d={{folder}}
        $s mkdir -m 700 "$d" || exit 1
        trap '$s rm -rf "$d"' EXIT
        $s tee "$d/apply.sh" > /dev/null << 'END_OF_SCRIPT'
        {{environment}}
        d={{folder}}
        {{change.Apply}}
        END_OF_SCRIPT
        $s tee "$d/prepare.sh" > /dev/null << 'END_OF_SCRIPT'
        {{environment}}
        d={{folder}}
        {{change.Prepare}}
        END_OF_SCRIPT
        $s tee "$d/keep.sh" > /dev/null << 'END_OF_SCRIPT'
        {{environment}}
        d={{folder}}
        {{change.Keep}}
        END_OF_SCRIPT
        $s tee "$d/restore.sh" > /dev/null << 'END_OF_SCRIPT'
        {{environment}}
        d={{folder}}
        mv "$d/pending" "$d/undone" 2> /dev/null || exit 3
        {{change.Undo}}
        rm -rf "$d"
        END_OF_SCRIPT
        $s sh "$d/prepare.sh" && $s touch "$d/pending" || exit 1
        trap - EXIT

        if ! $s systemd-run --quiet --collect --unit=lcx-firewall-{{id}} --on-active={{RollbackSeconds}} --timer-property=AccuracySec=1s \
          /bin/sh "$d/restore.sh" 2> /dev/null; then
          $s sh -c "nohup setsid sh -c 'sleep {{RollbackSeconds}}; sh $d/restore.sh' > /dev/null 2>&1 < /dev/null &"
        fi

        if ! $s sh "$d/apply.sh" > /dev/null; then
          $s sh "$d/restore.sh" > /dev/null 2>&1
          $s systemctl stop lcx-firewall-{{id}}.timer 2> /dev/null
          echo "The rules were not changed." >&2
          exit 1
        fi
        """, "Failed to change the firewall", ScriptOptions.RootRequired, cancellationToken);
    return new PendingFirewallChange(id, started.AddSeconds(RollbackSeconds - ReservedSeconds));
  }

  public async Task<string?> TestConnectionAsync(CancellationToken cancellationToken = default) =>
    await tester.TestAsync(null, cancellationToken);

  public async Task KeepAsync(PendingFirewallChange change, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Keeping the change of the firewall ({Id})", change.Id);
    await executor.ExecuteOrThrowAsync(
      $"""
       d={GetFolder(change.Id)}
       $s true || exit 1
       $s mv "$d/pending" "$d/kept" 2> /dev/null || (echo "The time was over. The old rules were restored." >&2; exit 1) || exit 1
       $s systemctl stop lcx-firewall-{change.Id}.timer 2> /dev/null
       $s sh "$d/keep.sh" > /dev/null
       c=$?
       $s rm -rf "$d"
       exit $c
       """, "The change was not kept", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task UndoAsync(PendingFirewallChange change, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Undoing the change of the firewall ({Id})", change.Id);

    // Without the marker, the rollback has already done it
    await executor.ExecuteOrThrowAsync(
      $"""
       d={GetFolder(change.Id)}
       $s true || exit 1
       if $s test -e "$d/pending"; then $s sh "$d/restore.sh" > /dev/null; fi
       $s systemctl stop lcx-firewall-{change.Id}.timer 2> /dev/null
       exit 0
       """, "Failed to restore the old rules", ScriptOptions.RootRequired, cancellationToken);
  }

  private static string GetFolder(string id) => $"/var/lib/lcx-firewall-{id}";

  private static FirewallBackend GetBackend(FirewallKind kind) => FirewallBackend.All.First(b => b.Kind == kind);
}
