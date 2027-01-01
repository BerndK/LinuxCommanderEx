using System.Globalization;
using LinuxCommanderEx.Core.Features.SshManagement;
using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for managing the settings, connections and users of the SSH server
/// </summary>
public class SshManagementView : TabbedManagementView
{
  private const string DefaultValue = "(default)";

  private readonly ISshManagementService _service;
  private readonly IUserManagementService _userService;
  private readonly View _settingsTab;
  private readonly ListTable<SshdSetting> _settingTable;
  private readonly CheckBox _allSettingsCheckBox;
  private readonly ListTable<SshConnection> _connectionTable;
  private readonly ListTable<SshUser> _userTable;

  // Changed settings that are not saved yet; an empty value restores the default
  private readonly Dictionary<string, string> _pending = new(StringComparer.OrdinalIgnoreCase);
  private SshdState? _state;
  private IReadOnlyList<SshUser> _users = [];

  public SshManagementView(ISshManagementService service, IUserManagementService userService, ILogger<SshManagementView> logger)
    : base("SSH Server", logger)
  {
    _service = service;
    _userService = userService;

    _settingsTab = AddTab("Se_ttings",
      ("_Edit", EditSettingAsync),
      ("Review & _Save", ReviewAsync),
      ("_Discard", DiscardAsync));
    _settingTable = new ListTable<SshdSetting>("Settings", s => s.Info.Keyword, new Dictionary<string, Func<SshdSetting, object>>
    {
      ["Setting"] = s => s.Info.Keyword,
      ["Value"] = s => s.Value,
      ["New value"] = s => _pending.TryGetValue(s.Info.Keyword, out var value) ? $"* {(value.Length > 0 ? value : DefaultValue)}" : string.Empty,
      ["Defined in"] = s => s.DefinedIn.Length > 0 ? s.DefinedIn : DefaultValue,
      ["Description"] = s => s.Info.Description,
    }).WithMaxWidth("Value", 24).WithMaxWidth("New value", 20).WithMaxWidth("Defined in", 24);
    _settingTable.Width = Dim.Fill();
    _settingTable.Height = Dim.Fill(1);
    AddTable(_settingTable, EditSettingAsync, _settingsTab);
    _allSettingsCheckBox = new CheckBox {X = 0, Y = Pos.AnchorEnd(1), Text = "Sho_w all settings"};
    _allSettingsCheckBox.ValueChanged += (_, _) => ShowSettings();
    _settingsTab.Add(_allSettingsCheckBox);

    var connectionsTab = AddTab("Co_nnections",
      ("_Disconnect", DisconnectAsync),
      ("_Log", ShowLogAsync));
    _connectionTable = new ListTable<SshConnection>("Connections", c => c.Pid.ToString(CultureInfo.InvariantCulture),
      new Dictionary<string, Func<SshConnection, object>>
      {
        ["User"] = c => (c.User.Length > 0 ? c.User : "(logging in)") + (c.IsOwn ? " (this app)" : ""),
        ["Client"] = c => c.ClientAddress.Length > 0 ? $"{c.ClientAddress} port {c.ClientPort}" : "?",
        ["Terminal"] = c => c.Terminals,
        ["Since"] = c => c.Since,
        ["PID"] = c => c.Pid,
      }).WithMaxWidth("User", 24);
    _connectionTable.Width = Dim.Fill();
    _connectionTable.Height = Dim.Fill();
    AddTable(_connectionTable, () => Task.CompletedTask, connectionsTab);

    var usersTab = AddTab("_Users",
      ("_Add user", AddUserAsync),
      ("Re_voke", RevokeAsync),
      ("_Keys", ManageKeysAsync));
    _userTable = new ListTable<SshUser>("Users with a login shell", u => u.Name, new Dictionary<string, Func<SshUser, object>>
    {
      ["Name"] = u => u.Name,
      ["Access"] = FormatAccess,
      ["Reason"] = u => u.Reason,
      ["Keys"] = u => u.KeyCount,
      ["Password"] = u => u.Account.PasswordState == PasswordState.Unknown ? "?" : u.Account.PasswordState.ToString().ToLowerInvariant(),
      ["Groups"] = u => string.Join(", ", u.Groups),
    }).WithMaxWidth("Name", 20).WithMaxWidth("Reason", 26);
    _userTable.Width = Dim.Fill();
    _userTable.Height = Dim.Fill();
    AddTable(_userTable, ManageKeysAsync, usersTab);

    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var state = await _service.GetStateAsync(cancellationToken);
    var connections = await _service.GetConnectionsAsync(cancellationToken);
    var users = await _service.GetUsersAsync(state, cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _state = state;
    _users = users;
    _connectionTable.SetItems(connections);
    ShowSettings();
    return GetStatus();
  }

  private string GetStatus() =>
    $"{_connectionTable.Items.Count} connections, {_users.Count(u => u.Access != SshAccess.Denied)} of {_users.Count} users have access"
    + (_pending.Count > 0 ? $" - {_pending.Count} CHANGES NOT SAVED" : "")
    + (_state!.Config.HasMatchBlocks ? " (Match blocks are not shown)" : "");

  private void ShowSettings()
  {
    if (_state is null) return;

    _settingTable.SetItems(SshdSettings.GetSettings(_state, _allSettingsCheckBox.Value == CheckState.Checked));
    _userTable.SetItems(_users);
  }

  /// <summary>
  /// Shows changed pending settings without reading the data again
  /// </summary>
  private Task ShowPendingAsync() => RunAsync("Updating...", load: _ =>
  {
    ShowSettings();
    return Task.FromResult(GetStatus());
  });

  /// <summary>
  /// Gets the value a setting will have after saving
  /// </summary>
  private string GetNewValue(string keyword) => _pending.GetValueOrDefault(keyword) ?? SshdSettings.GetValue(_state!, keyword);

  private void SetPending(string keyword, string value)
  {
    if (value == SshdSettings.GetValue(_state!, keyword))
      _pending.Remove(keyword);
    else
      _pending[keyword] = value;
  }

  private string FormatAccess(SshUser user)
  {
    var access = user.Access.ToString().ToLowerInvariant();
    var newAccess = SshAccessEvaluator.Evaluate(user.Account, user.Groups, GetNewValue).Access.ToString().ToLowerInvariant();
    return access == newAccess ? access : $"{access} -> {newAccess} *";
  }

  private async Task EditSettingAsync()
  {
    if (_settingTable.SelectedItem is not { } setting) return;

    var info = setting.Info;
    var value = GetNewValue(info.Keyword);
    Func<string>? getValue = null;
    using var dialog = new FormDialog($"Edit {info.Keyword}", "OK", validate: () => SshdSettings.Validate(info, getValue!()));
    if (info.Values.Count > 0)
    {
      var comboBox = dialog.AddComboBox("Value:", info.Values.Prepend(DefaultValue), info.Values.Contains(value) ? value : DefaultValue);
      getValue = () => comboBox.Text == DefaultValue ? string.Empty : comboBox.Text;
    }
    else
    {
      var textField = dialog.AddTextField("Value:", value);
      getValue = () => string.Join(' ', textField.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    if (info.Description.Length > 0)
      dialog.AddHint(info.Description + (info.IsList ? "\nSeparate several values with spaces." : ""));
    dialog.AddHint((info.Values.Count > 0 ? "" : "Empty restores the default. ") + "Not saved before 'Review & Save'.");
    if (!dialog.Run(this.App!)) return;

    var newValue = getValue();
    if (newValue.Length == 0 && setting.DefinedIn.Length == 0)
      _pending.Remove(info.Keyword); // is the default already
    else
      SetPending(info.Keyword, newValue);
    await ShowPendingAsync();
  }

  private async Task DiscardAsync()
  {
    if (_pending.Count == 0 || !Confirm("Confirm Discard", $"Discard {_pending.Count} changes?")) return;

    _pending.Clear();
    await ShowPendingAsync();
  }

  private async Task ReviewAsync()
  {
    if (_state is not { } state) return;

    var changes = state.Config.CreateChanges(_pending);
    if (changes.Count == 0)
    {
      ShowMessage("Review & Save", "There are no changes to save.");
      return;
    }

    if (!ChangePreviewDialog.Run(this.App!, changes, SshdSettings.GetWarnings(state, _users, _pending),
          "sshd checks the files before they are used. Then you have about 60 seconds to confirm that you can still log in. "
          + "Otherwise the server restores the old files. Connected clients stay connected.")) return;

    var newPort = GetNewPort();
    PendingSshdChange? applied = null;
    string? testError = null;
    await RunAsync("Activating and testing the new configuration...", async token =>
    {
      applied = await _service.ApplyAsync(changes, token);
      testError = await _service.TestConnectionAsync(newPort, token);
    }, _ => Task.FromResult("Waiting for your confirmation..."));

    if (applied is null)
    {
      await ReloadAsync();
      return;
    }

    if (KeepChangeDialog.Run(this.App!, "Keep the new SSH configuration?", GetTestResult(state, testError), applied.Deadline,
          isKeepDefault: state.IsRemote && testError is null))
      await KeepAsync(applied, newPort);
    else
      await RunAsync("Restoring the old configuration...", token => _service.UndoAsync(applied, token));
  }

  private async Task KeepAsync(PendingSshdChange change, int? newPort)
  {
    var isKept = false;
    await RunAsync("Keeping the new configuration...", async token =>
    {
      await _service.KeepAsync(change, newPort, token);
      isKept = true;
      _pending.Clear();
    });
    if (isKept && newPort is not null && _state?.IsRemote == true)
      ShowMessage("Port changed", $"This session uses port {newPort} from now on.\nChange it in 'Settings > Remote System', too.");
  }

  /// <summary>
  /// Returns the port for new connections of this application, or null if the current one stays valid
  /// </summary>
  private int? GetNewPort()
  {
    if (!_pending.ContainsKey("Port")) return null;

    var oldPorts = SshdSettings.GetValue(_state!, "Port").Split(' ');
    var newPorts = GetNewValue("Port").Split(' ', StringSplitOptions.RemoveEmptyEntries).DefaultIfEmpty("22").ToList();
    return oldPorts.All(newPorts.Contains) ? null : int.Parse(newPorts[0], CultureInfo.InvariantCulture);
  }

  private static string GetTestResult(SshdState state, string? testError)
  {
    if (!state.IsRemote)
      return "The new configuration is active, but a login was not tested, because\nthis system is managed locally. Log in from another computer now.";
    if (testError is null)
      return "The new configuration is active. A new login of this app was\nsuccessful. Other users may have other rights.";

    var error = testError.Length > 200 ? $"{testError[..200]}..." : testError;
    var lines = error.ReplaceLineEndings(" ").Chunk(66).Select(c => new string(c));
    return $"WARNING: a new login of this app was NOT successful:\n{string.Join('\n', lines)}";
  }

  private async Task DisconnectAsync()
  {
    if (_connectionTable.SelectedItem is not { } connection) return;

    var warning = connection.IsOwn ? "\n\nThis is the connection of this app! It connects again for the next command." : string.Empty;
    if (Confirm("Confirm Disconnect", $"Disconnect '{connection.User}' from {connection.ClientAddress}?{warning}"))
      await RunAsync($"Disconnecting {connection.User}...", token => _service.DisconnectAsync(connection, token));
  }

  private Task ShowLogAsync() =>
    ShowTextAsync("Reading the log...", token => _service.GetLogAsync(200, token), "SSH log (last 200 entries)", startAtEnd: true,
      new FullText("_All entries", "SSH log", text => text.Count(c => c == '\n') >= 200, token => _service.GetLogAsync(null, token)));

  private async Task AddUserAsync()
  {
    if (_state is null || _users.Count == 0) return;

    var isListUsed = GetNewValue("AllowUsers").Length > 0;
    TextField? keyField = null;
    using var dialog = new FormDialog("Add SSH User", "Add", validate: () => ValidateKey(keyField!.Text));
    var userBox = dialog.AddComboBox("User:", _users.Select(u => u.Name), (_userTable.SelectedItem ?? _users[0]).Name);
    keyField = dialog.AddTextField("Public key:");
    dialog.AddHint("The key is optional. Paste the line of a .pub file.\n" + (isListUsed
      ? "The user is added to the list AllowUsers."
      : "AllowUsers is not used, so all users are allowed by default.") + "\nNew accounts are created in 'Users and Groups'.");
    if (!dialog.Run(this.App!)) return;

    var user = _users.First(u => u.Name == userBox.Text);
    if (keyField.Text.Trim().Length > 0 && !await AddKeyAsync(user, keyField.Text)) return;

    foreach (var (keyword, value) in SshAccessEvaluator.Allow(user.Name, GetNewValue))
      SetPending(keyword, value);
    await ShowPendingAsync();

    var (access, reason) = SshAccessEvaluator.Evaluate(user.Account, user.Groups, GetNewValue);
    if (access == SshAccess.Denied && reason == "not in AllowGroups")
      await AddToGroupAsync(user);
    else if (access == SshAccess.Denied)
      ShowMessage("Add SSH User", $"'{user.Name}' still cannot log in: {reason}.\nChange this in the settings.");
    else if (user.Access == SshAccess.Denied)
      ShowMessage("Add SSH User", $"'{user.Name}' can log in after 'Settings > Review & Save'.");
    else
      ShowMessage("Add SSH User", $"'{user.Name}' can log in ({reason}).");
  }

  private async Task AddToGroupAsync(SshUser user)
  {
    var groups = GetNewValue("AllowGroups").Split(' ').Where(g => !g.Contains('*') && !g.Contains('?')).ToList();
    if (groups.Count == 0)
    {
      ShowMessage("Add SSH User", $"'{user.Name}' still cannot log in: not in AllowGroups.");
      return;
    }

    using var dialog = new FormDialog("Add SSH User", "Add to group");
    var groupBox = dialog.AddComboBox("Group:", groups, groups[0]);
    dialog.AddHint($"Only members of these groups can log in (AllowGroups).\nAdd '{user.Name}' to one of them? This takes effect immediately.");
    if (!dialog.Run(this.App!)) return;

    var group = groupBox.Text;
    await RunAsync($"Adding {user.Name} to {group}...", token => _userService.AddUserToGroupAsync(user.Name, group, token));
  }

  private async Task RevokeAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    if (SshAccessEvaluator.Evaluate(user.Account, user.Groups, GetNewValue).Access == SshAccess.Denied)
    {
      ShowMessage("Revoke", $"'{user.Name}' cannot log in anyway.");
      return;
    }

    foreach (var (keyword, value) in SshAccessEvaluator.Deny(user.Name, GetNewValue))
      SetPending(keyword, value);
    await ShowPendingAsync();
    ShowMessage("Revoke", $"'{user.Name}' can no longer log in after 'Settings > Review & Save'.\nThe keys are kept, and existing connections stay open.");
  }

  private async Task ManageKeysAsync()
  {
    if (_userTable.SelectedItem is not { } user || _state is not { } state) return;

    while (await TryReadAsync($"Reading the keys of {user.Name}...", token => _service.GetKeysAsync(state, user, token)) is { } file)
    {
      var (action, key) = AuthorizedKeysDialog.Run(this.App!, user.Name, file);
      switch (action)
      {
        case AuthorizedKeysDialog.KeyAction.Add:
          TextField? keyField = null;
          using (var dialog = new FormDialog($"Add Key for {user.Name}", "Add", validate: () =>
                   keyField!.Text.Trim().Length == 0 ? "Enter a key." : ValidateKey(keyField.Text)))
          {
            keyField = dialog.AddTextField("Public key:");
            dialog.AddHint("Paste the line of a .pub file, e.g. ssh-ed25519 AAAA... name");
            if (dialog.Run(this.App!))
              await AddKeyAsync(user, keyField.Text);
          }

          break;

        case AuthorizedKeysDialog.KeyAction.Delete when key is not null:
          var warning = state.IsRemote && user.Name == state.CurrentUser ? "\n\nYou are connected as this user. You may lock yourself out!" : string.Empty;
          if (Confirm("Confirm Delete", $"Delete the key '{key.Comment}'?\n{key.Fingerprint}{warning}"))
            await SaveKeysAsync(user, file, content => AuthorizedKeysEditor.Delete(content, key));
          break;

        case AuthorizedKeysDialog.KeyAction.Close:
          return;
      }
    }
  }

  private async Task<bool> AddKeyAsync(SshUser user, string key) =>
    await TryReadAsync($"Reading the keys of {user.Name}...", token => _service.GetKeysAsync(_state!, user, token)) is { } file
    && await SaveKeysAsync(user, file, content => AuthorizedKeysEditor.Add(content, key));

  private async Task<bool> SaveKeysAsync(SshUser user, AuthorizedKeysFile file, Func<string, string> edit)
  {
    var isSaved = false;
    await RunAsync($"Saving the keys of {user.Name}...", async token =>
    {
      await _service.SaveKeysAsync(user, new FileChange(file.Path, file.Content, edit(file.Content)), token);
      isSaved = true;
    });
    return isSaved;
  }

  private static string? ValidateKey(string key)
  {
    if (key.Trim().Length == 0) return null;

    try
    {
      AuthorizedKeysEditor.Add(string.Empty, key);
      return null;
    }
    catch (ArgumentException ex)
    {
      return ex.Message;
    }
  }
}
