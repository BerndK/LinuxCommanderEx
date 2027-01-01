using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for managing users and groups
/// </summary>
public class UserManagementView : ManagementView
{
  private readonly IUserManagementService _service;
  private readonly CheckBox _systemAccountsCheckBox;
  private readonly ListTable<UserAccount> _userTable;
  private readonly ListTable<GroupInfo> _groupTable;
  private List<UserAccount> _users = new();
  private List<GroupInfo> _groups = new();

  public UserManagementView(IUserManagementService service, ILogger<UserManagementView> logger)
    : base("Users and Groups", 2, logger)
  {
    _service = service;

    _userTable = new ListTable<UserAccount>("Users", u => u.Username, new Dictionary<string, Func<UserAccount, object>>
    {
      ["Name"] = u => u.Username,
      ["UID"] = u => u.Uid,
      ["Password"] = u => FormatPasswordState(u.PasswordState),
      ["Full name"] = u => u.FullName,
      ["Shell"] = u => u.Shell,
      ["Groups"] = u => string.Join(", ", GetGroups(u).Prepend(GetPrimaryGroup(u))),
    }).WithMaxWidth("Name", 20).WithMaxWidth("Full name", 20).WithMaxWidth("Shell", 18);
    _userTable.Width = Dim.Fill();
    _userTable.Height = Dim.Percent(55);
    AddTable(_userTable, EditUserAsync);

    _systemAccountsCheckBox = new CheckBox {X = 0, Y = Pos.Bottom(_userTable), Text = "Show s_ystem accounts"};
    _systemAccountsCheckBox.ValueChanged += (_, _) => ShowUsers();
    Content.Add(_systemAccountsCheckBox);

    _groupTable = new ListTable<GroupInfo>("Groups", g => g.GroupName, new Dictionary<string, Func<GroupInfo, object>>
    {
      ["Name"] = g => g.GroupName,
      ["GID"] = g => g.Gid,
      ["Members"] = g => string.Join(", ", GetAllMembers(g)),
    }).WithMaxWidth("Name", 30);
    _groupTable.Y = Pos.Bottom(_systemAccountsCheckBox);
    _groupTable.Width = Dim.Fill();
    _groupTable.Height = Dim.Fill();
    AddTable(_groupTable, () => Task.CompletedTask);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 1, _userTable, _groupTable); // 1 for the checkbox

    AddButtons(2, "User: ",
      ("_Add", AddUserAsync),
      ("_Edit", EditUserAsync),
      ("_Password", ChangePasswordAsync),
      ("_Lock/Unlock", ToggleLockAsync),
      ("_Delete", DeleteUserAsync),
      ("_Info", ShowInfoAsync));
    AddButtons(1, "Group:",
      ("Add _Group", AddGroupAsync),
      ("Delete Gro_up", DeleteGroupAsync));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var groups = await _service.GetAllGroupsAsync(cancellationToken);
    var users = await _service.GetAllUsersAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _groups = groups;
    _users = users;
    ShowUsers();
    _groupTable.SetItems(groups);

    var systemAccounts = users.Count(u => u.IsSystemAccount);
    return $"{users.Count - systemAccounts} users, {systemAccounts} system accounts, {groups.Count} groups";
  }

  private void ShowUsers()
  {
    var isShowingAll = _systemAccountsCheckBox.Value == CheckState.Checked;
    _userTable.SetItems(_users.Where(u => isShowingAll || !u.IsSystemAccount).ToList());
  }

  private string GetPrimaryGroup(UserAccount user) =>
    _groups.Find(g => g.Gid == user.Gid)?.GroupName ?? user.Gid.ToString();

  private IEnumerable<string> GetGroups(UserAccount user) =>
    _groups.Where(g => g.Gid != user.Gid && g.Members.Contains(user.Username)).Select(g => g.GroupName);

  private IEnumerable<string> GetAllMembers(GroupInfo group) =>
    _users.Where(u => u.Gid == group.Gid).Select(u => u.Username).Union(group.Members);

  private async Task AddUserAsync()
  {
    TextField? nameField = null, groupsField = null, passwordField = null, repeatField = null;
    using var dialog = new FormDialog("Add User", "Add", 18, () =>
      nameField!.Text.Trim().Length == 0 ? "The name must not be empty."
      : passwordField!.Text != repeatField!.Text ? "The passwords are different."
      : ValidateGroups(groupsField!.Text));
    nameField = dialog.AddTextField("Name:");
    var fullNameField = dialog.AddTextField("Full name:");
    var shellField = dialog.AddTextField("Shell:", "/bin/bash");
    groupsField = dialog.AddTextField("More groups:");
    passwordField = dialog.AddTextField("Password:", isSecret: true);
    repeatField = dialog.AddTextField("Repeat password:", isSecret: true);
    dialog.AddHint("Separate groups with commas. The password is optional.\nA home directory is created.");
    if (!dialog.Run(this.App!)) return;

    var name = nameField.Text.Trim();
    var settings = new UserSettings(fullNameField.Text.Trim(), shellField.Text.Trim(), ParseGroups(groupsField.Text));
    var password = passwordField.Text;
    await RunAsync($"Creating {name}...", token => _service.CreateUserAsync(name, settings, password, token));
  }

  private async Task EditUserAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    var oldSettings = new UserSettings(user.FullName, user.Shell, GetGroups(user).ToList());
    TextField? groupsField = null;
    using var dialog = new FormDialog($"Edit User {user.Username}", "Save", 18, () => ValidateGroups(groupsField!.Text));
    var fullNameField = dialog.AddTextField("Full name:", oldSettings.FullName);
    var shellField = dialog.AddTextField("Shell:", oldSettings.Shell);
    groupsField = dialog.AddTextField("More groups:", string.Join(", ", oldSettings.Groups));
    dialog.AddHint($"Separate groups with commas. The primary group '{GetPrimaryGroup(user)}' is kept.\nGroup changes take effect at the next login.");
    if (!dialog.Run(this.App!)) return;

    var newSettings = new UserSettings(fullNameField.Text.Trim(), shellField.Text.Trim(), ParseGroups(groupsField.Text));
    await RunAsync($"Changing {user.Username}...",
      token => _service.UpdateUserAsync(user.Username, oldSettings, newSettings, token));
  }

  private async Task ChangePasswordAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    TextField? passwordField = null, repeatField = null;
    using var dialog = new FormDialog($"Change Password of {user.Username}", "Change", 18, () =>
      passwordField!.Text.Length == 0 ? "The password must not be empty."
      : passwordField.Text != repeatField!.Text ? "The passwords are different."
      : null);
    passwordField = dialog.AddTextField("Password:", isSecret: true);
    repeatField = dialog.AddTextField("Repeat password:", isSecret: true);
    if (!dialog.Run(this.App!)) return;

    var password = passwordField.Text;
    await RunAsync($"Changing the password of {user.Username}...",
      token => _service.ChangePasswordAsync(user.Username, password, token));
  }

  private async Task ToggleLockAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    switch (user.PasswordState)
    {
      case PasswordState.Locked:
        if (Confirm("Confirm Unlock", $"Unlock the password of '{user.Username}'?"))
          await RunAsync($"Unlocking {user.Username}...", token => _service.UnlockUserAsync(user.Username, token));
        break;

      case PasswordState.Set:
        if (Confirm("Confirm Lock", $"Lock the password of '{user.Username}'?\n\nOther ways to log in, e.g. with an SSH key, still work."))
          await RunAsync($"Locking {user.Username}...", token => _service.LockUserAsync(user.Username, token));
        break;

      default:
        ShowMessage("Lock/Unlock", user.PasswordState == PasswordState.Unknown
          ? "The state of the password is unknown.\nReading it needs root or passwordless sudo."
          : $"'{user.Username}' has no password that could be locked.");
        break;
    }
  }

  private async Task DeleteUserAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    var warning = user.IsSystemAccount || user.Uid == 0 ? "This is a system account. Deleting it can damage the system!\n\n" : string.Empty;
    var answer = MessageBox.Query(this.App!, "Confirm Delete",
      $"Delete the user '{user.Username}'?\n\n{warning}'Yes + Home' also deletes all files in {user.HomeDirectory}.",
      "Yes", "Yes + Home", "No");
    if (answer is 0 or 1)
      await RunAsync($"Deleting {user.Username}...", token => _service.DeleteUserAsync(user.Username, answer == 1, token));
  }

  private async Task ShowInfoAsync()
  {
    if (_userTable.SelectedItem is not { } user) return;

    await ShowTextAsync("Reading the details...", async token =>
    {
      var details = await _service.GetUserDetailsAsync(user.Username, token);
      return $"""
              Name:        {user.Username}
              Full name:   {user.FullName}
              UID / GID:   {user.Uid} / {user.Gid}
              Home:        {user.HomeDirectory}
              Shell:       {user.Shell}
              Groups:      {string.Join(", ", details.Groups)}
              Password:    {FormatPasswordState(user.PasswordState)}
              Last login:  {(details.LastLogin.Length > 0 ? details.LastLogin : "?")}

              {details.PasswordAging}
              """;
    }, user.Username);
  }

  private async Task AddGroupAsync()
  {
    TextField? nameField = null;
    using var dialog = new FormDialog("Add Group", "Add", validate: () =>
      nameField!.Text.Trim().Length == 0 ? "The name must not be empty." : null);
    nameField = dialog.AddTextField("Name:");
    if (!dialog.Run(this.App!)) return;

    var name = nameField.Text.Trim();
    await RunAsync($"Creating {name}...", token => _service.CreateGroupAsync(name, token));
  }

  private async Task DeleteGroupAsync()
  {
    if (_groupTable.SelectedItem is not { } group) return;

    var members = GetAllMembers(group).ToList();
    var hint = members.Count > 0 ? $"\n\nMembers: {string.Join(", ", members)}" : string.Empty;
    if (Confirm("Confirm Delete", $"Delete the group '{group.GroupName}'?{hint}"))
      await RunAsync($"Deleting {group.GroupName}...", token => _service.DeleteGroupAsync(group.GroupName, token));
  }

  private string? ValidateGroups(string text)
  {
    var unknown = ParseGroups(text).Where(name => _groups.All(g => g.GroupName != name)).ToList();
    return unknown.Count == 0 ? null : $"Unknown groups: {string.Join(", ", unknown)}";
  }

  private static List<string> ParseGroups(string text) =>
    text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

  private static string FormatPasswordState(PasswordState state) => state switch
  {
    PasswordState.Set => "set",
    PasswordState.Locked => "locked",
    PasswordState.None => "none",
    PasswordState.Empty => "EMPTY",
    _ => "?"
  };
}
