using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows a longer text, e.g. what a command would do, and asks whether to continue
/// </summary>
public class ConfirmTextDialog : Dialog
{
  private bool _isConfirmed;

  private ConfirmTextDialog(string title, string text, string confirmText)
  {
    Title = title;
    Width = Dim.Percent(90);
    Height = Dim.Percent(85);

    var textView = new ReadOnlyTextView {Width = Dim.Fill(), Height = Dim.Fill(), WordWrap = true};
    Add(textView);

    // The last button is the default one
    AddButton(confirmText, true);
    AddButton("Cancel", false);
    Initialized += (_, _) =>
    {
      textView.Text = text;
      textView.SetFocus();
    };
  }

  /// <returns>Whether the user wants to continue</returns>
  public static bool Run(IApplication app, string title, string text, string confirmText)
  {
    using var dialog = new ConfirmTextDialog(title, text, confirmText);
    app.Run(dialog);
    return dialog._isConfirmed;
  }

  private void AddButton(string text, bool isConfirmed)
  {
    var button = new Button {Text = text};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;
      _isConfirmed = isConfirmed;
      this.App?.RequestStop(this);
    };
    AddButton(button);
  }
}
