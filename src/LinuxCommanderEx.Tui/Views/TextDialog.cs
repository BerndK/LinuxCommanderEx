using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Describes how a <see cref="TextDialog"/> reads the complete text on demand
/// </summary>
/// <param name="ButtonText">Text of the button that reads it</param>
/// <param name="Title">Title of the dialog once the complete text is shown</param>
/// <param name="IsCutOff">Whether the initial text may be incomplete. The button is only shown in this case.</param>
/// <param name="ReadAsync">Reads the complete text. Cancelled when the dialog is closed.</param>
public record FullText(string ButtonText, string Title, Func<string, bool> IsCutOff, Func<CancellationToken, Task<string>> ReadAsync);

/// <summary>
/// Shows a longer text, e.g. a log or a file
/// </summary>
public class TextDialog : Dialog
{
  private readonly ReadOnlyTextView _textView;
  private readonly bool _startAtEnd;
  private readonly CancellationTokenSource _disposeCts = new();

  /// <param name="title">Title of the dialog</param>
  /// <param name="text">The text to show</param>
  /// <param name="startAtEnd">Whether to scroll to the end, where a log has its newest entries</param>
  /// <param name="fullText">Set if the text may be cut off and the rest can be read on demand</param>
  public TextDialog(string title, string text, bool startAtEnd = false, FullText? fullText = null)
  {
    _startAtEnd = startAtEnd;
    Title = title;
    Width = Dim.Percent(95);
    Height = Dim.Percent(95);

    _textView = new ReadOnlyTextView {Width = Dim.Fill(), Height = Dim.Fill()};
    // The editor would take Enter for a new line, although it is read-only
    _textView.KeyDown += (_, key) =>
    {
      if (key != Key.Enter) return;

      key.Handled = true;
      this.App?.RequestStop(this);
    };
    Add(_textView);

    if (fullText?.IsCutOff(text) == true)
    {
      var fullTextButton = new Button {Text = fullText.ButtonText};
      fullTextButton.Accepting += (_, e) =>
      {
        e.Handled = true;
        _ = ShowFullTextAsync(fullText, fullTextButton);
      };
      AddButton(fullTextButton);
    }

    var closeButton = new Button {Text = "_Close"};
    closeButton.Accepting += (_, e) =>
    {
      e.Handled = true;
      this.App?.RequestStop(this);
    };
    AddButton(closeButton);

    Initialized += (_, _) =>
    {
      _textView.SetFocus();
      ShowText(text);
    };
  }

  private void ShowText(string text)
  {
    _textView.Text = text;
    if (_startAtEnd)
      _textView.CaretOffset = text.TrimEnd().LastIndexOf('\n') + 1;
  }

  private async Task ShowFullTextAsync(FullText fullText, Button button)
  {
    if (!button.Enabled) return;

    var cancellationToken = _disposeCts.Token;
    var title = Title;
    button.Enabled = false;
    Title = $"{title} - Loading...";
    try
    {
      var text = await fullText.ReadAsync(cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();

      ShowText(text);
      Title = fullText.Title;
      button.Visible = false;
      _textView.SetFocus();
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      // The dialog is closed: nothing to display
    }
    catch (Exception ex)
    {
      Title = title;
      button.Enabled = true;
      MessageBox.ErrorQuery(this.App!, "Error", ex.Message, "OK");
    }
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposeCts.IsCancellationRequested)
    {
      _disposeCts.Cancel();
      _disposeCts.Dispose();
    }

    base.Dispose(disposing);
  }
}
