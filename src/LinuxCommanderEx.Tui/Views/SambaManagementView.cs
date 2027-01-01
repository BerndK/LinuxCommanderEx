using System.Globalization;
using LinuxCommanderEx.Core.Features.SambaManagement;
using LinuxCommanderEx.Core.Features.ServiceManagement;
using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for managing the shares, users, connections and settings of the Samba server
/// </summary>
public class SambaManagementView : TabbedManagementView
{
  private const string DefaultValue = "(default)";
  private static readonly string[] ServiceNames =
    ["smbd.service", "nmbd.service", "smb.service", "nmb.service", "winbind.service", "samba-ad-dc.service"];

  private readonly ISambaManagementService _service;
  private readonly IServiceManagementService _serviceManager;
  private readonly IUserManagementService _userService;
  private readonly View _installPanel;
  private readonly ListTable<SambaShare> _shareTable;
  private readonly ListTable<SmbOption> _optionTable;
  private readonly Label _folderLabel;
  private readonly ListTable<SambaUser> _userTable;
  private readonly ListTable<SambaSession> _sessionTable;
  private readonly ListTable<SambaOpenFile> _fileTable;
  private readonly ListTable<SystemdUnit> _serviceTable;
  private readonly ListTable<SambaSetting> _settingTable;
  private readonly CheckBox _allSettingsCheckBox;
  private SambaState _state = new();

  public SambaManagementView(ISambaManagementService service, IServiceManagementService serviceManager, IUserManagementService userService,
    ILogger<SambaManagementView> logger) : base("Samba", logger)
  {
    _service = service;
    _serviceManager = serviceManager;
    _userService = userService;

    var sharesTab = AddTab("S_hares",
      ("_Add", AddShareAsync),
      ("_Edit", EditShareAsync),
      ("_Delete", DeleteShareAsync),
      ("Set _option", SetOptionAsync),
      ("Re_move option", DeleteOptionAsync));
    _shareTable = new ListTable<SambaShare>("Shares", s => s.Name, new Dictionary<string, Func<SambaShare, object>>
    {
      ["Name"] = s => s.Name,
      ["Path"] = s => s.Path,
      ["Access"] = s => (s.IsReadOnly ? "read-only" : "read/write") + (s.IsGuestAllowed ? ", guests" : ""),
      ["Users"] = s => s.ValidUsers.Length > 0 ? s.ValidUsers : "(all)",
      ["Comment"] = s => s.Comment + (s.IsEditable ? "" : " (not in smb.conf)"),
    }).WithMaxWidth("Name", 20).WithMaxWidth("Path", 28).WithMaxWidth("Users", 20);
    _shareTable.Width = Dim.Fill();
    _shareTable.Height = Dim.Percent(50);
    _shareTable.SelectedItemChanged += () => _ = RunAsync("Loading...", load: LoadShareAsync);
    AddTable(_shareTable, EditShareAsync, sharesTab);
    _optionTable = new ListTable<SmbOption>("Options of the share", o => o.Name, new Dictionary<string, Func<SmbOption, object>>
    {
      ["Option"] = o => o.Name,
      ["Value"] = o => o.Value,
    });
    _optionTable.Y = Pos.Bottom(_shareTable);
    _optionTable.Width = Dim.Fill();
    _optionTable.Height = Dim.Fill(1);
    AddTable(_optionTable, SetOptionAsync, sharesTab);
    _folderLabel = new Label {HotKeySpecifier = TuiHelper.NoHotKey, X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill()};
    sharesTab.Add(_folderLabel);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 1, _shareTable, _optionTable); // 1 for the folder

    var usersTab = AddTab("_Users",
      ("_Add", AddUserAsync),
      ("_Password", ChangePasswordAsync),
      ("_Enable/Disable", ToggleUserAsync),
      ("_Delete", DeleteUserAsync));
    _userTable = new ListTable<SambaUser>("Samba users", u => u.Name, new Dictionary<string, Func<SambaUser, object>>
    {
      ["Name"] = u => u.Name,
      ["State"] = u => (u.IsEnabled ? "enabled" : "disabled") + (u.IsPasswordEmpty ? ", NO PASSWORD" : ""),
      ["Full name"] = u => u.FullName,
      ["Password set"] = u => u.PasswordLastSet,
    }).WithMaxWidth("Name", 24).WithMaxWidth("Full name", 24);
    _userTable.Width = Dim.Fill();
    _userTable.Height = Dim.Fill();
    AddTable(_userTable, ChangePasswordAsync, usersTab);

    var connectionsTab = AddTab("Co_nnections", ("_Disconnect", DisconnectAsync));
    _sessionTable = new ListTable<SambaSession>("Connected clients", s => s.Pid.ToString(CultureInfo.InvariantCulture),
      new Dictionary<string, Func<SambaSession, object>>
      {
        ["User"] = s => s.User,
        ["Client"] = s => s.Client,
        ["Shares"] = s => string.Join(", ", s.Shares),
        ["Protocol"] = s => s.Protocol,
        ["Encryption"] = s => s.Encryption is "" or "-" ? "no" : s.Encryption,
        ["PID"] = s => s.Pid,
      }).WithMaxWidth("User", 20).WithMaxWidth("Client", 24).WithMaxWidth("Shares", 24);
    _sessionTable.Width = Dim.Fill();
    _sessionTable.Height = Dim.Percent(50);
    AddTable(_sessionTable, () => Task.CompletedTask, connectionsTab);
    _fileTable = new ListTable<SambaOpenFile>("Open files", f => $"{f.Pid} {f.Path}", new Dictionary<string, Func<SambaOpenFile, object>>
    {
      ["Path"] = f => f.Path,
      ["User"] = f => f.User,
      ["Access"] = f => f.Access,
      ["Since"] = f => f.Since,
    }).WithMaxWidth("Path", 40).WithMaxWidth("User", 20);
    _fileTable.Y = Pos.Bottom(_sessionTable);
    _fileTable.Width = Dim.Fill();
    _fileTable.Height = Dim.Fill();
    AddTable(_fileTable, () => Task.CompletedTask, connectionsTab);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, _sessionTable, _fileTable);

    var serverTab = AddTab("Ser_ver",
      ("_Edit", EditSettingAsync),
      ("_Start", () => ControlServiceAsync("Starting", _serviceManager.StartServiceAsync)),
      ("S_top", StopServiceAsync),
      ("Rest_art", () => ControlServiceAsync("Restarting", _serviceManager.RestartServiceAsync)),
      ("Ena_ble/Disable", ToggleServiceAsync));
    _settingTable = new ListTable<SambaSetting>("Global settings", s => s.Info.Name, new Dictionary<string, Func<SambaSetting, object>>
    {
      ["Setting"] = s => s.Info.Name,
      ["Value"] = s => s.Value,
      ["Defined in"] = s => s.IsDefined ? "smb.conf" : DefaultValue,
      ["Description"] = s => s.Info.Description,
    }).WithMaxWidth("Setting", 30).WithMaxWidth("Value", 28);
    _settingTable.Width = Dim.Fill();
    _settingTable.Height = Dim.Percent(60);
    AddTable(_settingTable, EditSettingAsync, serverTab);
    _allSettingsCheckBox = new CheckBox {X = 0, Y = Pos.Bottom(_settingTable), Text = "Sho_w all settings"};
    _allSettingsCheckBox.ValueChanged += (_, _) => ShowSettings();
    serverTab.Add(_allSettingsCheckBox);
    _serviceTable = new ListTable<SystemdUnit>("Services", s => s.Name, new Dictionary<string, Func<SystemdUnit, object>>
    {
      ["Name"] = s => s.Name,
      ["State"] = s => $"{s.ActiveState} {s.SubState}",
      ["At boot"] = s => s.EnabledState,
      ["Description"] = s => s.Description,
    });
    _serviceTable.Y = Pos.Bottom(_allSettingsCheckBox);
    _serviceTable.Width = Dim.Fill();
    _serviceTable.Height = Dim.Fill();
    AddTable(_serviceTable, () => Task.CompletedTask, serverTab);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 1, _settingTable, _serviceTable); // 1 for the check box

    _installPanel = CreateInstallPanel();
    Content.Add(_installPanel);
    AddRefreshButton();
  }

  private View CreateInstallPanel()
  {
    var panel = new View {Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true, Visible = false};
    var label = new Label {X = Pos.Center(), Y = Pos.Center() - 2, Text = "The Samba server is not installed on this system."};
    var button = new Button {X = Pos.Center(), Y = Pos.Center(), Text = "_Install Samba"};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;
      this.App!.AddTimeout(TimeSpan.Zero, () =>
      {
        _ = InstallAsync();
        return false; // do not repeat
      });
    };
    panel.Add(label, button);
    return panel;
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var state = await _service.GetStateAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();
    ShowTabs(state.IsInstalled);
    _installPanel.Visible = !state.IsInstalled;
    _state = state;
    if (!state.IsInstalled)
    {
      _installPanel.SetFocus();
      return "Samba is not installed.";
    }

    var users = await _service.GetUsersAsync(cancellationToken);
    var connections = await _service.GetConnectionsAsync(cancellationToken);
    var services = (await _serviceManager.GetAllUnitsAsync(UnitType.Service, cancellationToken)).Where(u => ServiceNames.Contains(u.Name) && u.EnabledState != "alias").ToList();
    cancellationToken.ThrowIfCancellationRequested();

    _shareTable.SetItems(state.Shares);
    _userTable.SetItems(users);
    _sessionTable.SetItems(connections.Sessions);
    _fileTable.SetItems(connections.OpenFiles);
    _serviceTable.SetItems(services);
    ShowSettings();
    return await LoadShareAsync(cancellationToken);
  }

  /// <summary>
  /// Loads the details of the selected share
  /// </summary>
  private async Task<string> LoadShareAsync(CancellationToken cancellationToken)
  {
    // Another share may be selected while the details are loaded
    SambaShare? share;
    string folder;
    do
    {
      share = _shareTable.SelectedItem;
      folder = await GetFolderTextAsync(share, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    } while (share != _shareTable.SelectedItem);

    _optionTable.SetItems(share?.Section.Options ?? []);
    _folderLabel.Text = folder;

    var server = _serviceTable.Items.FirstOrDefault(s => s.Name is "smbd.service" or "smb.service");
    return $"{_state.Shares.Count} shares, {_userTable.Items.Count} users, {_sessionTable.Items.Count} connected clients, server: {server?.ActiveState ?? "?"}";
  }

  private async Task<string> GetFolderTextAsync(SambaShare? share, CancellationToken cancellationToken)
  {
    if (share is null || share.Path.Length == 0) return string.Empty;
    if (share.Path.Contains('%')) return "The folder depends on the client or user.";

    try
    {
      var folder = await _service.GetFolderAsync(share.Path, cancellationToken);
      return folder.Permissions is { } permissions
        ? $"Folder: {folder.ModeText} ({permissions.Mode}), owner {permissions.Owner}, group {permissions.Group}"
        : "WARNING: the folder does not exist or cannot be read.";
    }
    catch (CommandException ex)
    {
      return ex.Message.ReplaceLineEndings(" ");
    }
  }

  private void ShowSettings() =>
    _settingTable.SetItems(SambaSettings.GetSettings(_state, _allSettingsCheckBox.Value == CheckState.Checked));

  private async Task InstallAsync()
  {
    if (Confirm("Install Samba", "Install the Samba server with the package manager of this system?\n\nIt may be started immediately. This can take a few minutes."))
      await RunAsync("Installing Samba...", _service.InstallAsync);
  }

  private async Task AddShareAsync()
  {
    using var form = new ShareForm("Add Share", null);
    if (!form.Run(this.App!)) return;

    var name = form.ShareName;
    var values = form.GetChanges();
    await SaveShareAsync(name, form.Path, () => SmbConfEditor.AddShare(_state.Config, name, values));
  }

  private async Task EditShareAsync()
  {
    if (GetEditableShare() is not { } share) return;

    using var form = new ShareForm($"Edit Share {share.Name}", share);
    if (!form.Run(this.App!)) return;

    var name = form.ShareName;
    var values = form.GetChanges();
    await SaveShareAsync(name, form.Path == share.Path ? null : form.Path, () =>
    {
      var content = name == share.Name ? _state.Config : SmbConfEditor.Rename(_state.Config, share.Name, name);
      return SmbConfEditor.SetOptions(content, name, values);
    });
  }

  /// <param name="name">Name of the share</param>
  /// <param name="path">The folder to check, or null</param>
  /// <param name="edit">Returns the new content of smb.conf</param>
  private async Task SaveShareAsync(string name, string? path, Func<string> edit)
  {
    (string, FolderPermissions)? newFolder = null;
    if (path is not null && !path.Contains('%'))
    {
      if (await TryReadAsync("Checking the folder...", token => _service.GetFolderAsync(path, token)) is not { } folder) return;
      if (folder.Exists && !folder.IsDirectory)
      {
        ShowMessage("Share", $"{path} is not a folder.");
        return;
      }

      if (!folder.Exists)
      {
        if (CreateFolderDialog.Run(this.App!, path, "The users of the share need these permissions, too.") is not { } permissions) return;
        newFolder = (path, permissions);
      }
    }

    await SaveConfigAsync($"Saving {name}...", edit, [], newFolder);
  }

  private async Task DeleteShareAsync()
  {
    if (GetEditableShare() is { } share)
      await SaveConfigAsync($"Deleting {share.Name}...", () => SmbConfEditor.DeleteShare(_state.Config, share.Name),
        [$"The share '{share.Name}' is deleted. The files in {share.Path} are kept."]);
  }

  private async Task SetOptionAsync()
  {
    if (GetEditableShare() is not { } share) return;

    var selected = _optionTable.HasFocus ? _optionTable.SelectedItem : null;
    TextField? nameField = null, valueField = null;
    using var dialog = new FormDialog($"Option of {share.Name}", "OK", validate: () => ValidateOption(nameField!.Text, valueField!.Text));
    nameField = dialog.AddTextField("Option:", selected?.Name ?? "");
    valueField = dialog.AddTextField("Value:", selected?.Value ?? "");
    dialog.AddHint("Any option of smb.conf for shares, e.g. 'force group' or\n'vfs objects'. Unknown options are reported before saving.");
    if (!dialog.Run(this.App!)) return;

    var name = nameField.Text.Trim();
    var value = valueField.Text.Trim();
    await SaveConfigAsync($"Saving {share.Name}...",
      () => SmbConfEditor.SetOptions(_state.Config, share.Name, new Dictionary<string, string?> {[name] = value}), []);
  }

  private async Task DeleteOptionAsync()
  {
    if (GetEditableShare() is not { } share || _optionTable.SelectedItem is not { } option) return;

    await SaveConfigAsync($"Saving {share.Name}...",
      () => SmbConfEditor.SetOptions(_state.Config, share.Name, new Dictionary<string, string?> {[option.Name] = null}),
      SmbConfEditor.IsSameOption(option.Name, "valid users") ? ["Without 'valid users', all Samba users can open the share."] : []);
  }

  private SambaShare? GetEditableShare()
  {
    if (_shareTable.SelectedItem is not { } share) return null;
    if (share.IsEditable) return share;

    ShowMessage("Read-only", $"'{share.Name}' is not defined in {_state.ConfigPath},\nbut in an included file, in the registry or by a user.");
    return null;
  }

  /// <summary>
  /// Shows the change of smb.conf and saves it if the user agrees
  /// </summary>
  /// <returns>Whether it was saved</returns>
  private async Task<bool> SaveConfigAsync(string progress, Func<string> edit, IReadOnlyList<string> warnings,
    (string, FolderPermissions)? newFolder = null)
  {
    FileChange change;
    try
    {
      change = new FileChange(_state.ConfigPath, _state.Config, edit());
    }
    catch (ArgumentException ex)
    {
      ShowMessage("Error", ex.Message);
      return false;
    }

    if (!change.HasChanges)
    {
      ShowMessage("Save", "There are no changes to save.");
      return false;
    }

    if (await TryReadAsync("Checking the configuration...", token => _service.CheckAsync(change, token)) is not { } problems) return false;
    if (!ChangePreviewDialog.Run(this.App!, [change], [.. warnings, .. problems.Select(p => $"testparm: {p}")],
          "The server uses the new configuration immediately. Connected clients stay connected.")) return false;

    var isSaved = false;
    await RunAsync(progress, async token =>
    {
      await _service.SaveAsync(change, newFolder, token);
      isSaved = true;
    });
    return isSaved;
  }

  private async Task AddUserAsync()
  {
    if (await TryReadAsync("Reading the users...", token => _userService.GetAllUsersAsync(token)) is not { } accounts) return;

    var known = _userTable.Items.Select(u => u.Name).ToHashSet();
    var names = accounts.Where(u => !u.IsSystemAccount && u.Uid != 0 && !known.Contains(u.Username)).Select(u => u.Username).ToList();
    if (names.Count == 0)
    {
      ShowMessage("Add Samba User", "All Linux users have been added already.\nCreate a new one in 'Users and Groups' first.");
      return;
    }

    ComboBox? userBox = null;
    if (AskForPassword("Add Samba User", dialog => userBox = dialog.AddComboBox("Linux user:", names, names[0]),
          "Samba has its own password. New Linux users are created in\n'Users and Groups'.") is not { } password) return;

    var name = userBox!.Text;
    await RunAsync($"Adding {name}...", token => _service.SetPasswordAsync(name, password, token));
  }

  private async Task ChangePasswordAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    if (AskForPassword($"Samba Password of {user.Name}", _ => { }, "The Linux password is not changed.") is { } password)
      await RunAsync($"Changing the password of {user.Name}...", token => _service.SetPasswordAsync(user.Name, password, token));
  }

  private string? AskForPassword(string title, Action<FormDialog> addFields, string hint)
  {
    TextField? passwordField = null, repeatField = null;
    using var dialog = new FormDialog(title, "OK", 18, () =>
      passwordField!.Text.Length == 0 ? "The password must not be empty."
      : passwordField.Text != repeatField!.Text ? "The passwords are different."
      : null);
    addFields(dialog);
    passwordField = dialog.AddTextField("Password:", isSecret: true);
    repeatField = dialog.AddTextField("Repeat password:", isSecret: true);
    dialog.AddHint(hint);
    return dialog.Run(this.App!) ? passwordField.Text : null;
  }

  private async Task ToggleUserAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    var verb = user.IsEnabled ? "Disable" : "Enable";
    if (Confirm($"Confirm {verb}", $"{verb} the Samba user '{user.Name}'?"))
      await RunAsync($"{verb} {user.Name}...", token => _service.EnableUserAsync(user.Name, !user.IsEnabled, token));
  }

  private async Task DeleteUserAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    if (Confirm("Confirm Delete", $"Delete the Samba user '{user.Name}'?\n\nThe Linux user and the files are kept."))
      await RunAsync($"Deleting {user.Name}...", token => _service.DeleteUserAsync(user.Name, token));
  }

  private async Task DisconnectAsync()
  {
    if (_sessionTable.SelectedItem is not { } session) return;

    var files = _fileTable.Items.Count(f => f.Pid == session.Pid);
    var warning = files > 0 ? $"\n\n{files} open files: changes that are not saved may be lost!" : string.Empty;
    if (Confirm("Confirm Disconnect", $"Disconnect '{session.User}' from {session.Client}?{warning}\n\nMost clients connect again automatically."))
      await RunAsync($"Disconnecting {session.User}...", token => _service.DisconnectAsync(session, token));
  }

  private async Task EditSettingAsync()
  {
    if (_settingTable.SelectedItem is not { } setting) return;

    var info = setting.Info;
    using var dialog = new FormDialog($"Edit {info.Name}", "OK");
    Func<string> getValue;
    if (info.Values.Count > 0)
    {
      // Other values are possible, e.g. short names of protocols
      var selected = !setting.IsDefined ? DefaultValue : info.Values.FirstOrDefault(v => v.Equals(setting.Value, StringComparison.OrdinalIgnoreCase)) ?? setting.Value;
      var comboBox = dialog.AddComboBox("Value:", info.Values.Append(selected).Prepend(DefaultValue).Distinct(), selected);
      getValue = () => comboBox.Text == DefaultValue ? string.Empty : comboBox.Text;
    }
    else
    {
      var textField = dialog.AddTextField("Value:", setting.IsDefined ? setting.Value : string.Empty);
      getValue = () => textField.Text.Trim();
    }

    if (info.Description.Length > 0)
      dialog.AddHint(info.Description);
    dialog.AddHint(setting.IsDefined ? "An empty value or (default) removes the setting." : $"Default: {setting.Value}");
    if (!dialog.Run(this.App!)) return;

    var value = getValue() is { Length: > 0 } text ? text : null;
    if (value is null && !setting.IsDefined) return;

    var isSaved = await SaveConfigAsync($"Saving {info.Name}...",
      () => SmbConfEditor.SetOptions(_state.Config, SmbConfEditor.GlobalSection, new Dictionary<string, string?> {[info.Name] = value}),
      SambaSettings.GetWarnings(info.Name, value));
    if (isSaved && info.NeedsRestart)
      await OfferRestartAsync(info.Name);
  }

  private async Task OfferRestartAsync(string setting)
  {
    var running = _serviceTable.Items.Where(s => s.ActiveState == "active").Select(s => s.Name).ToList();
    if (running.Count == 0 || !Confirm("Restart Samba", $"'{setting}' takes effect after a restart.\nRestart {string.Join(", ", running)} now? This disconnects all clients.")) return;

    await RunAsync("Restarting Samba...", async token =>
    {
      foreach (var name in running)
        await _serviceManager.RestartServiceAsync(name, token);
    });
  }

  private async Task ControlServiceAsync(string progress, Func<string, CancellationToken, Task> control)
  {
    if (_serviceTable.SelectedItem is { } unit)
      await RunAsync($"{progress} {unit.Name}...", token => control(unit.Name, token));
  }

  private async Task StopServiceAsync()
  {
    if (_serviceTable.SelectedItem is { } unit && Confirm("Confirm Stop", $"Stop {unit.Name}? This disconnects its clients."))
      await ControlServiceAsync("Stopping", _serviceManager.StopServiceAsync);
  }

  private async Task ToggleServiceAsync()
  {
    if (_serviceTable.SelectedItem is not { } unit) return;

    if (unit.EnabledState == "enabled")
      await ControlServiceAsync("Disabling", _serviceManager.DisableServiceAsync);
    else
      await ControlServiceAsync("Enabling", _serviceManager.EnableServiceAsync);
  }

  private static string? ValidateOption(string name, string value)
  {
    try
    {
      SmbConfEditor.Validate(name, value.Trim());
      return null;
    }
    catch (ArgumentException ex)
    {
      return ex.Message;
    }
  }

  /// <summary>
  /// Dialog for the usual options of a share
  /// </summary>
  private sealed class ShareForm : FormDialog
  {
    private readonly SambaShare? _share;
    private readonly TextField _nameField;
    private readonly TextField _pathField;
    private readonly Dictionary<string, TextField> _textFields = new();
    private readonly IReadOnlyList<CheckBox> _checkBoxes;

    public ShareForm(string title, SambaShare? share) : base(title, share is null ? "Add" : "Save", 17)
    {
      _share = share;
      Validate = ValidateData;

      _nameField = AddTextField("Name:", share?.Name ?? "");
      _pathField = AddTextField("Path:", share?.Path ?? "/srv/");
      AddOption("Comment:", "comment", "");
      AddOption("Allowed users:", "valid users", "");
      AddOption("Can write:", "write list", "");
      AddOption("File mask:", "create mask", "");
      AddOption("Folder mask:", "directory mask", "");
      _checkBoxes = AddCheckBoxRow(
        ("_Writable", share is { IsReadOnly: false }),
        ("_Browseable", share?.IsBrowseable ?? true),
        ("_Guests", share?.IsGuestAllowed ?? false));
      AddHint("Users and @groups are separated by spaces. Empty: all Samba users.\n'Can write' is for exceptions if the share is not writable.");
    }

    public string ShareName => _nameField.Text.Trim();
    public string Path => _pathField.Text.Trim();

    /// <summary>
    /// Returns the options that differ from the old ones, or from the default values for a new share
    /// </summary>
    public Dictionary<string, string?> GetChanges()
    {
      var changes = new Dictionary<string, string?>();
      if (Path != (_share?.Path ?? ""))
        changes["path"] = Path;
      foreach (var (option, field) in _textFields)
      {
        var value = field.Text.Trim();
        if (value != (_share?.Section.GetValue(option) ?? ""))
          changes[option] = value.Length > 0 ? value : null;
      }

      SetSwitch("read only", _checkBoxes[0].Value != CheckState.Checked, _share?.IsReadOnly);
      SetSwitch("browseable", _checkBoxes[1].Value == CheckState.Checked, _share?.IsBrowseable ?? true);
      SetSwitch("guest ok", _checkBoxes[2].Value == CheckState.Checked, _share?.IsGuestAllowed ?? false);
      return changes;

      void SetSwitch(string option, bool value, bool? oldValue)
      {
        if (value != oldValue)
          changes[option] = value ? "yes" : "no";
      }
    }

    private void AddOption(string label, string option, string defaultValue) =>
      _textFields[option] = AddTextField(label, _share?.Section.GetValue(option) ?? defaultValue);

    private string? ValidateData()
    {
      try
      {
        SmbConfEditor.ValidateShareName(ShareName);
        // Special shares like [homes] have no path
        if (_share is not { Path: "" } || Path.Length > 0)
        {
          if (FolderService.ValidatePath(Path) is { } error)
            return error;
        }

        foreach (var (option, value) in GetChanges())
          SmbConfEditor.Validate(option, value);
        return null;
      }
      catch (ArgumentException ex)
      {
        return ex.Message;
      }
    }
  }
}
