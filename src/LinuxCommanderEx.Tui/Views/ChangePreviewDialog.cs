using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the lines that will be changed in configuration files and asks whether to save them
/// </summary>
public class ChangePreviewDialog : Dialog
{
  private bool _isConfirmed;

  private ChangePreviewDialog(IReadOnlyList<FileChange> changes, IReadOnlyList<string> warnings, string note)
  {
    Title = "Review Changes";
    Width = Dim.Percent(90);
    Height = Dim.Percent(80);

    var textView = new ReadOnlyTextView {Width = Dim.Fill(), Height = Dim.Fill(), WordWrap = true};
    Add(textView);

    // The last button is the default one
    AddButton("_Save", () => _isConfirmed = true);
    AddButton("_Cancel", () => { });

    Initialized += (_, _) =>
    {
      textView.Text = Format(changes, warnings, note);
      textView.SetFocus();
    };
  }

  /// <summary>
  /// Shows the dialog
  /// </summary>
  /// <param name="app">The running application</param>
  /// <param name="changes">The changed files</param>
  /// <param name="warnings">Possible consequences of the changes</param>
  /// <param name="note">Tells what happens after saving</param>
  /// <returns>Whether to save the changes</returns>
  public static bool Run(IApplication app, IReadOnlyList<FileChange> changes, IReadOnlyList<string> warnings, string note)
  {
    using var dialog = new ChangePreviewDialog(changes, warnings, note);
    app.Run(dialog);
    return dialog._isConfirmed;
  }

  private static string Format(IReadOnlyList<FileChange> changes, IReadOnlyList<string> warnings, string note)
  {
    var lines = new List<string>();
    if (warnings.Count > 0)
    {
      lines.Add("WARNING");
      lines.AddRange(warnings.Select(w => $"! {w}"));
      lines.Add(string.Empty);
    }

    foreach (var change in changes.Where(c => c.HasChanges))
    {
      lines.Add(change.Path);
      lines.AddRange(LineDiff.Compare(change.OldContent, change.NewContent).Select(l => l.ToString()));
      lines.Add(string.Empty);
    }

    lines.Add($"- old line, + new line. The old file is saved with the suffix {ConfigFileStore.BackupSuffix}.");
    lines.Add(note);
    return string.Join('\n', lines);
  }

  private void AddButton(string text, Action action)
  {
    var button = new Button {Text = text};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;
      action();
      this.App?.RequestStop(this);
    };
    AddButton(button);
  }
}
