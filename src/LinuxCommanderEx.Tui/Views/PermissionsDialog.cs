using LinuxCommanderEx.Core.Features.FileBrowser;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// The changes the user has entered. Null values are kept.
/// </summary>
public record PermissionChange(UnixFileMode? Mode, string? Owner, string? Group);

/// <summary>
/// Changes the permissions of files, either as an octal number or with check boxes, and their owner and group
/// </summary>
public class PermissionsDialog : FormDialog
{
  private readonly TextField _octalField;
  private readonly ComboBox _ownerField;
  private readonly ComboBox _groupField;
  private readonly List<(CheckBox CheckBox, UnixFileMode Flag)> _flags = new();
  private bool _isUpdating;

  private PermissionsDialog(string target, FilePermissions permissions, FileOwners owners, bool hasSeveralEntries) : base("Permissions", "Save")
  {
    AddHint(target);
    _octalField = AddTextField("Octal:", FileModeText.ToOctal(permissions.Mode));
    AddFlags("Owner:", permissions.Mode, ("Read", UnixFileMode.UserRead), ("Write", UnixFileMode.UserWrite), ("Execute", UnixFileMode.UserExecute));
    AddFlags("Group:", permissions.Mode, ("Read", UnixFileMode.GroupRead), ("Write", UnixFileMode.GroupWrite), ("Execute", UnixFileMode.GroupExecute));
    AddFlags("Others:", permissions.Mode, ("Read", UnixFileMode.OtherRead), ("Write", UnixFileMode.OtherWrite), ("Execute", UnixFileMode.OtherExecute));
    AddFlags("Special:", permissions.Mode, ("SetUID", UnixFileMode.SetUser), ("SetGID", UnixFileMode.SetGroup), ("Sticky", UnixFileMode.StickyBit));
    // Several entries may have different owners: they are only changed if the user enters something.
    // Names that are not in the lists are allowed, as directory services may not list all, and numbers are valid too.
    _ownerField = AddComboBox("Owner name:", owners.Users, hasSeveralEntries ? "" : permissions.Owner, true);
    _groupField = AddComboBox("Group name:", owners.Groups, hasSeveralEntries ? "" : permissions.Group, true);

    _octalField.TextChanged += (_, _) => Update(() =>
    {
      if (FileModeText.ParseOctal(_octalField.Text) is not { } mode) return;

      foreach (var (checkBox, flag) in _flags)
        checkBox.Value = mode.HasFlag(flag) ? CheckState.Checked : CheckState.UnChecked;
    });
    foreach (var (checkBox, _) in _flags)
      checkBox.ValueChanged += (_, _) => Update(() => _octalField.Text = FileModeText.ToOctal(GetCheckedMode()));

    Validate = () => FileModeText.ParseOctal(_octalField.Text) is null ? "The permissions must be an octal number, e.g. 755 or 0777."
      : IsName(_ownerField.Text) && IsName(_groupField.Text) ? null
      : "Owner and group must not contain spaces or colons.";

    static bool IsName(string text) => !text.Trim().Any(c => char.IsWhiteSpace(c) || c == ':');
  }

  /// <param name="app">The running application</param>
  /// <param name="target">Text that describes the files</param>
  /// <param name="permissions">The current permissions</param>
  /// <param name="owners">The users and groups to choose from</param>
  /// <param name="hasSeveralEntries">Whether the change is for several files, and these are the values of the first one</param>
  /// <returns>The changes, or null if the dialog was cancelled</returns>
  public static PermissionChange? Run(IApplication app, string target, FilePermissions permissions, FileOwners owners, bool hasSeveralEntries)
  {
    using var dialog = new PermissionsDialog(target, permissions, owners, hasSeveralEntries);
    if (!dialog.Run(app)) return null;

    var owner = GetChange(dialog._ownerField, permissions.Owner);
    var group = GetChange(dialog._groupField, permissions.Group);
    var mode = FileModeText.ParseOctal(dialog._octalField.Text);
    // Entering only an owner must not give all files the permissions of the first one
    var isModeKept = mode == permissions.Mode && (owner ?? group) is not null;
    return new PermissionChange(isModeKept ? null : mode, owner, group);

    string? GetChange(ComboBox field, string oldValue)
    {
      var value = field.Text.Trim();
      return value.Length == 0 || (!hasSeveralEntries && value == oldValue) ? null : value;
    }
  }

  private void AddFlags(string label, UnixFileMode mode, params (string Text, UnixFileMode Flag)[] flags)
  {
    var checkBoxes = AddCheckBoxRow(label, flags.Select(f => (f.Text, mode.HasFlag(f.Flag))).ToArray());
    _flags.AddRange(checkBoxes.Zip(flags, (checkBox, flag) => (checkBox, flag.Flag)));
  }

  private UnixFileMode GetCheckedMode() =>
    _flags.Where(f => f.CheckBox.Value == CheckState.Checked).Aggregate(UnixFileMode.None, (mode, f) => mode | f.Flag);

  /// <summary>
  /// Each kind of input changes the other one, which must not change the first one again
  /// </summary>
  private void Update(Action action)
  {
    if (_isUpdating) return;

    _isUpdating = true;
    try
    {
      action();
    }
    finally
    {
      _isUpdating = false;
    }
  }
}
