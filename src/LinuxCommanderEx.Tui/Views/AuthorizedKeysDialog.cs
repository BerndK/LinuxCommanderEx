using LinuxCommanderEx.Core.Features.SshManagement;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the public keys of a user. The caller executes the selected action and shows the dialog again.
/// </summary>
public class AuthorizedKeysDialog : Dialog
{
  public enum KeyAction
  {
    Close,
    Add,
    Delete
  }

  private readonly ListTable<AuthorizedKey> _table;
  private KeyAction _action;

  private AuthorizedKeysDialog(string username, AuthorizedKeysFile file)
  {
    Title = $"Keys of {username}";
    Width = Dim.Percent(95);
    Height = Dim.Percent(80);

    Add(new Label {HotKeySpecifier = TuiHelper.NoHotKey, Text = file.Path, Width = Dim.Fill()});
    _table = new ListTable<AuthorizedKey>("Keys", k => k.RawLine, new Dictionary<string, Func<AuthorizedKey, object>>
    {
      ["Comment"] = k => k.Comment,
      ["Type"] = k => k.Type,
      ["Options"] = k => k.Options,
      ["Fingerprint"] = k => k.Fingerprint,
    }).WithMaxWidth("Comment", 24).WithMaxWidth("Type", 20).WithMaxWidth("Options", 20);
    _table.Y = 1;
    _table.Width = Dim.Fill();
    _table.Height = Dim.Fill();
    _table.Accepting += (_, e) => e.Handled = true; // Enter must not close the dialog
    Add(_table);

    AddButton("_Add", KeyAction.Add);
    AddButton("_Delete", KeyAction.Delete);
    AddButton("_Close", KeyAction.Close);
    Initialized += (_, _) =>
    {
      _table.SetItems(file.Keys); // the widths of the columns depend on the visible rows
      _table.SetFocus();
    };
  }

  /// <returns>The selected action and key</returns>
  public static (KeyAction Action, AuthorizedKey? Key) Run(IApplication app, string username, AuthorizedKeysFile file)
  {
    using var dialog = new AuthorizedKeysDialog(username, file);
    app.Run(dialog);
    return (dialog._action, dialog._table.SelectedItem);
  }

  private void AddButton(string text, KeyAction action)
  {
    var button = new Button {Text = text};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;
      _action = action;
      this.App?.RequestStop(this);
    };
    AddButton(button);
  }
}
