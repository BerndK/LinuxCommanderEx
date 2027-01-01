using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Asks whether a missing folder should be created, and for its owner and permissions
/// </summary>
public static class CreateFolderDialog
{
  /// <param name="app">The running application</param>
  /// <param name="path">The missing folder</param>
  /// <param name="hint">Additional explanation; may be empty</param>
  /// <returns>The permissions, or null if the folder should not be created</returns>
  public static FolderPermissions? Run(IApplication app, string path, string hint = "")
  {
    TextField? ownerField = null, groupField = null, modeField = null;
    using var dialog = new FormDialog("Create Folder", "Create", validate: () => FolderService.Validate(GetPermissions()));
    dialog.AddHint($"This folder does not exist. Create it?\n{path}");
    ownerField = dialog.AddTextField("Owner:", "root");
    groupField = dialog.AddTextField("Group:", "root");
    modeField = dialog.AddTextField("Permissions:", "755");
    dialog.AddHint("755: everyone can read, 750: owner and group, 700: only the owner" + (hint.Length > 0 ? $"\n{hint}" : ""));
    return dialog.Run(app) ? GetPermissions() : null;

    FolderPermissions GetPermissions() => new(ownerField!.Text.Trim(), groupField!.Text.Trim(), modeField!.Text.Trim());
  }
}
