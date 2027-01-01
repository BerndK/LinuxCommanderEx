using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Asks whether to keep a change that is undone automatically when the time is over
/// </summary>
public class KeepChangeDialog : Dialog
{
  private readonly DateTime _deadline;
  private readonly Label _countdownLabel;
  private Button? _defaultButton;
  private bool _isKept;
  private bool _isClosed;

  private KeepChangeDialog(string title, string text, DateTime deadline, bool isKeepDefault)
  {
    _deadline = deadline;
    Title = title;
    Width = 74;

    var lines = text.Split('\n').Length;
    Height = lines + 9; // text, empty lines, countdown, border and buttons
    Add(new Label {X = 2, Y = 1, Width = Dim.Fill(2), Height = lines, Text = text});
    _countdownLabel = new Label {X = 2, Y = lines + 2, Width = Dim.Fill(2)};
    Add(_countdownLabel);
    UpdateCountdown();

    // The last button is the default one
    if (isKeepDefault)
    {
      AddButton("_Undo now", false);
      AddButton("_Keep", true);
    }
    else
    {
      AddButton("_Keep", true);
      AddButton("_Undo now", false);
    }

    Initialized += (_, _) =>
    {
      _defaultButton?.SetFocus(); // Enter presses the focused button, which is the first one otherwise
      this.App!.AddTimeout(TimeSpan.FromMilliseconds(500), OnTick);
    };
  }

  /// <param name="app">The running application</param>
  /// <param name="title">Title of the dialog</param>
  /// <param name="text">Explanation; lines must not be longer than 68 characters</param>
  /// <param name="deadline">When the change is undone (UTC)</param>
  /// <param name="isKeepDefault">Whether Enter keeps the change</param>
  /// <returns>Whether to keep the change; false if the time is over</returns>
  public static bool Run(IApplication app, string title, string text, DateTime deadline, bool isKeepDefault)
  {
    using var dialog = new KeepChangeDialog(title, text, deadline, isKeepDefault);
    app.Run(dialog);
    dialog._isClosed = true;
    return dialog._isKept;
  }

  /// <returns>Whether to call it again</returns>
  private bool OnTick()
  {
    if (_isClosed) return false;

    UpdateCountdown();
    if (DateTime.UtcNow < _deadline) return true;

    this.App?.RequestStop(this);
    return false;
  }

  private void UpdateCountdown() =>
    _countdownLabel.Text = $"The old configuration is restored in {Math.Max(0, (int)(_deadline - DateTime.UtcNow).TotalSeconds)} seconds.";

  private void AddButton(string text, bool isKept)
  {
    var button = new Button {Text = text};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;
      _isKept = isKept;
      this.App?.RequestStop(this);
    };
    AddButton(button);
    _defaultButton = button;
  }
}
