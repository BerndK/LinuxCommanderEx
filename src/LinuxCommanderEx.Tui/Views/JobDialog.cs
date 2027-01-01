using System.Text;
using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the output of a script that runs in the background. Closing the dialog does not stop the script.
/// </summary>
public class JobDialog : Dialog
{
  private const int MaxLength = 300_000;

  private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(700);

  private readonly string _title;
  private readonly BackgroundJobRunner _runner;
  private readonly BackgroundJob _job;
  private readonly ReadOnlyTextView _textView;
  private readonly Button _closeButton;
  private readonly CancellationTokenSource _disposeCts = new();

  private JobDialog(string title, BackgroundJobRunner runner, BackgroundJob job)
  {
    _title = title;
    _runner = runner;
    _job = job;
    HotKeySpecifier = TuiHelper.NoHotKey;
    Title = $"{title} - running...";
    Width = Dim.Percent(95);
    Height = Dim.Percent(95);

    _textView = new ReadOnlyTextView {Width = Dim.Fill(), Height = Dim.Fill()};
    Add(_textView);

    _closeButton = new Button {Text = "_Continue in background"};
    _closeButton.Accepting += (_, e) =>
    {
      e.Handled = true;
      this.App?.RequestStop(this);
    };
    AddButton(_closeButton);

    Initialized += (_, _) =>
    {
      _textView.SetFocus();
      _ = FollowAsync(_disposeCts.Token);
    };
  }

  /// <summary>
  /// Shows the output until the user closes the dialog
  /// </summary>
  public static void Run(IApplication app, string title, BackgroundJobRunner runner, BackgroundJob job)
  {
    using var dialog = new JobDialog(title, runner, job);
    app.Run(dialog);
  }

  private async Task FollowAsync(CancellationToken cancellationToken)
  {
    var decoder = Encoding.UTF8.GetDecoder(); // a character may be split into two parts
    var text = new StringBuilder();
    long offset = 0;
    try
    {
      while (true)
      {
        BackgroundJobProgress progress;
        try
        {
          progress = await _runner.ReadAsync(_job, offset, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
          // The script goes on, so try it again when the connection is available
          Title = $"{_title} - no connection, trying again: {ex.Message.Split('\n')[0]}";
          await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
          continue;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (progress.Output.Length > 0)
        {
          offset += progress.Output.Length;
          var characters = new char[progress.Output.Length + 1];
          text.Append(characters, 0, decoder.GetChars(progress.Output, characters, flush: false));
          if (text.Length > MaxLength)
            text.Remove(0, text.Length - MaxLength);
          ShowText(text.ToString());
        }

        if (progress.ExitCode is { } exitCode)
        {
          Title = exitCode == 0 ? $"{_title} - finished" : $"{_title} - FAILED (exit code {exitCode})";
          _closeButton.Text = "_Close";
          if (text.Length == 0)
            _textView.Text = "There was no output.";
          await _runner.DeleteAsync(_job, cancellationToken);
          return;
        }

        Title = $"{_title} - running...";
        await Task.Delay(Interval, cancellationToken);
      }
    }
    catch (Exception)
    {
      // The dialog is closed, or the output could not be deleted: nothing to display
    }
  }

  private void ShowText(string text)
  {
    // Progress is shown by overwriting a line: only its last state is interesting
    var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd('\r')).Select(l => l[(l.LastIndexOf('\r') + 1)..]);
    _textView.Text = string.Join('\n', lines);
    _textView.CaretOffset = _textView.Text.TrimEnd().LastIndexOf('\n') + 1;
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
