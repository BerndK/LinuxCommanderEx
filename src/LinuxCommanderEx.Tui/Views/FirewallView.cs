using LinuxCommanderEx.Core.Features.Firewall;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows, adds and deletes rules of the firewall. The managed system undoes each change that the user does not confirm.
/// </summary>
public class FirewallView : ManagementView
{
  private const string BothProtocols = "tcp and udp";

  private readonly IFirewallService _service;
  private readonly ListTable<FirewallRule> _table;
  private FirewallState? _state;

  public FirewallView(IFirewallService service, ILogger<FirewallView> logger) : base("Firewall", 1, logger)
  {
    _service = service;
    _table = new ListTable<FirewallRule>("Rules", r => r.Id, new()
    {
      {"Group", r => r.Group},
      {"Action", r => r.Action},
      {"Port/Service", r => r.Target},
      {"Source", r => r.Source.Length > 0 ? r.Source : "any"},
      {"Rule", r => r.Text}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _table.WithMaxWidth("Group", 24).WithMaxWidth("Port/Service", 22).WithMaxWidth("Source", 24);
    AddTable(_table, ShowRuleAsync);

    AddButtons(1, "",
      ("_Add Rule", AddRuleAsync),
      ("_Delete Rule", DeleteRuleAsync),
      ("_Show Rule", ShowRuleAsync),
      ("_Turn On/Off", ToggleAsync));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var state = await _service.GetStateAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _state = state;
    _table.SetItems(state.Rules);
    var policy = state.Policy.Length > 0 ? $", {state.Policy}" : "";
    return $"{state.Kind.ToString().ToLowerInvariant()} is {(state.IsActive ? "active" : "NOT ACTIVE")}, {state.Rules.Count} rules{policy}";
  }

  private Task ShowRuleAsync() => _table.SelectedItem is { } rule
    ? ShowTextAsync("Loading...", _ => Task.FromResult(rule.Text), "Firewall Rule")
    : Task.CompletedTask;

  private async Task AddRuleAsync()
  {
    if (_state is not { } state) return;
    if (state.Kind == FirewallKind.Nftables && state.Groups.Count == 0)
    {
      ShowMessage("Firewall", "There is no chain for incoming connections, to which a rule could be added.\nInstall ufw or firewalld for a simple setup.");
      return;
    }

    if (AskForRule(state) is { } rule)
      await ChangeAsync("Adding the rule...", token => _service.AddRuleAsync(state.Kind, rule, token));
  }

  private NewFirewallRule? AskForRule(FirewallState state)
  {
    ComboBox? groupList = null;
    ComboBox actionList = null!, protocolList = null!;
    TextField portField = null!, sourceField = null!, commentField = null!;
    using var dialog = new FormDialog("Add Rule for Incoming Connections", "_Add", validate: () => _service.Validate(state.Kind, GetRule()));
    if (state.Groups.Count > 0)
      groupList = dialog.AddComboBox(state.Kind == FirewallKind.Firewalld ? "Zone:" : "Chain:", state.Groups, state.Groups[0]);
    portField = dialog.AddTextField("Port:");
    protocolList = dialog.AddComboBox("Protocol:", ["tcp", "udp", BothProtocols], "tcp");
    actionList = dialog.AddComboBox("Action:", state.Actions.Select(a => a.ToString()), state.Actions[0].ToString());
    sourceField = dialog.AddTextField("Source:");
    commentField = dialog.AddTextField("Comment:");
    dialog.AddHint("Port: a number, or a range like 8000:8010.\nSource: an address or network like 192.168.1.0/24, empty for all.");
    return dialog.Run(this.App!) ? GetRule() : null;

    NewFirewallRule GetRule() => new(groupList?.Text ?? "", Enum.Parse<FirewallAction>(actionList.Text), portField.Text.Trim(),
      protocolList.Text == BothProtocols ? "" : protocolList.Text, sourceField.Text.Trim(), commentField.Text.Trim());
  }

  private async Task DeleteRuleAsync()
  {
    if (_state is not { } state || _table.SelectedItem is not { } rule) return;
    if (!rule.CanDelete)
    {
      ShowMessage("Firewall", "This rule cannot be deleted here, because it could not be restored.");
      return;
    }

    if (Confirm("Confirm Delete", $"Delete this rule?\n{(rule.Text.Length > 200 ? rule.Text[..200] : rule.Text)}"))
      await ChangeAsync("Deleting the rule...", token => _service.DeleteRuleAsync(state.Kind, rule, token));
  }

  private async Task ToggleAsync()
  {
    if (_state is not { } state) return;
    if (state.Kind != FirewallKind.Ufw)
    {
      ShowMessage("Firewall", $"This is only available for ufw. Use the Services view for the service\nof {state.Kind.ToString().ToLowerInvariant()}.");
      return;
    }

    var question = state.IsActive
      ? "Turn the firewall off? All ports will be reachable."
      : "Turn the firewall on? Connections that no rule allows will be blocked.";
    if (!state.IsActive && _service.IsRemote && !state.Rules.Any(r => $"{r.Target} {r.Text}".Contains("22") || r.Text.Contains("ssh", StringComparison.OrdinalIgnoreCase)))
      question += "\n\nWARNING: No rule for SSH (port 22) was found. You may lock yourself out.";
    if (Confirm("Firewall", question))
      await ChangeAsync("Changing the firewall...", token => _service.SetUfwActiveAsync(!state.IsActive, token));
  }

  /// <summary>
  /// Executes a change, tests the connection, and lets the user decide whether to keep the change
  /// </summary>
  private async Task ChangeAsync(string progress, Func<CancellationToken, Task<PendingFirewallChange>> change)
  {
    PendingFirewallChange? pending = null;
    string? testError = null;
    await RunAsync(progress, async token =>
    {
      pending = await change(token);
      testError = await _service.TestConnectionAsync(token);
    }, async token => pending is null ? await LoadAsync(token) : "Waiting for your confirmation...");
    if (pending is null) return;

    var test = !_service.IsRemote ? "The change is active now. Check whether everything still works."
      : testError is null ? "The change is active now, and a new SSH connection was successful."
      : $"A NEW SSH CONNECTION IS NOT POSSIBLE:\n{Shorten(testError)}";
    var note = _state?.Kind == FirewallKind.Nftables
      ? "\n\nThe change is lost at the next boot. Add it to /etc/nftables.conf,\nif you want to keep it permanently."
      : "";
    if (KeepChangeDialog.Run(this.App!, "Keep the new firewall rules?", test + note, pending.Deadline, isKeepDefault: testError is null))
      await RunAsync("Keeping the change...", token => _service.KeepAsync(pending, token));
    else
      await RunAsync("Undoing the change...", token => _service.UndoAsync(pending, token));
  }

  private static string Shorten(string text)
  {
    var line = text.Split('\n')[0].Trim();
    return line.Length > 68 ? $"{line[..65]}..." : line;
  }
}
