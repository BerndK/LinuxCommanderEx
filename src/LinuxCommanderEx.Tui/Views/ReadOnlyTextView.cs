using Terminal.Gui.Editor;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Multi-line text display that can be scrolled, selected and copied, but not edited
/// </summary>
public class ReadOnlyTextView : Editor
{
  public ReadOnlyTextView()
  {
    ReadOnly = true;
    ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar; // only shown if needed

    // The editor uses Tab for indentation, which would trap the keyboard focus in a read-only view
    KeyBindings.Remove(Key.Tab);
    KeyBindings.Remove(Key.Tab.WithShift);
  }

  /// <summary>
  /// Gets or sets the displayed text. Setting it scrolls back to the start.
  /// </summary>
  public override string Text
  {
    get => base.Text;
    set
    {
      base.Text = value;
      CaretOffset = 0; // the editor would otherwise stay at the end of the new text
    }
  }
}
