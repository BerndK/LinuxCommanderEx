using LinuxCommanderEx.Core.Features.FileBrowser;
using LinuxCommanderEx.Tui.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Copies files and shows the progress. Asks what to do with files that already exist.
/// </summary>
public class CopyProgressDialog : Dialog
{
  private readonly CancellationTokenSource _cts;
  private readonly Func<CopyProgressDialog, CancellationToken, Task<CopyResult>> _copy;
  private readonly Label _pathLabel;
  private readonly ProgressBar _progressBar;
  private readonly Label _totalLabel;
  private volatile CopyProgress? _progress;
  private Task<CopyResult>? _copyTask;

  private CopyProgressDialog(Func<CopyProgressDialog, CancellationToken, Task<CopyResult>> copy, CancellationToken cancellationToken)
  {
    _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    _copy = copy;
    Title = "Copy";
    Width = 76;
    Height = 10;

    _pathLabel = new Label {HotKeySpecifier = TuiHelper.NoHotKey, X = 1, Y = 1, Width = Dim.Fill(1), Height = 1};
    _progressBar = new ProgressBar {X = 1, Y = 2, Width = Dim.Fill(1), Height = 1, ProgressBarFormat = ProgressBarFormat.SimplePlusPercentage};
    _totalLabel = new Label {X = 1, Y = 4, Width = Dim.Fill(1), Height = 1};
    Add(_pathLabel, _progressBar, _totalLabel);

    var cancelButton = new Button {Text = "Cancel"};
    cancelButton.Accepting += (_, e) =>
    {
      e.Handled = true;
      _cts.Cancel(); // the dialog is closed as soon as copying has stopped
    };
    AddButton(cancelButton);

    Initialized += (_, _) => Start();
  }

  /// <summary>
  /// Copies files with a <see cref="FileCopyService"/> while the dialog is open
  /// </summary>
  public static async Task<CopyResult> RunAsync(IApplication app, IFileSystem source, IReadOnlyList<FileEntry> entries,
    IFileSystem target, string targetFolder, string? newName, CancellationToken cancellationToken)
  {
    using var dialog = new CopyProgressDialog(
      (d, token) => new FileCopyService(source, target, d.ResolveConflictAsync, p => d._progress = p).CopyAsync(entries, targetFolder, newName, token),
      cancellationToken);
    app.Run(dialog);

    // The dialog may also be closed with Escape
    await dialog._cts.CancelAsync();
    return dialog._copyTask is { } task ? await task : new CopyResult(0, 0, true, []);
  }

  private void Start()
  {
    var app = this.App!;
    _copyTask = Task.Run(() => _copy(this, _cts.Token));

    // Copying reports its progress far more often than it can be shown
    app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
    {
      if (!_copyTask.IsCompleted)
      {
        ShowProgress();
        return true;
      }

      if (IsRunning)
        app.RequestStop(this);
      return false;
    });
  }

  private void ShowProgress()
  {
    if (_progress is not { } progress) return;

    _pathLabel.Text = progress.Path;
    _progressBar.Fraction = progress.FileSize > 0 ? Math.Clamp((float)progress.FileBytes / progress.FileSize, 0, 1) : 0;
    _totalLabel.Text = $"{progress.Files} files complete, {new ByteSize(progress.TotalBytes)} copied";
  }

  /// <summary>
  /// Called from the thread that copies
  /// </summary>
  private Task<ConflictAction> ResolveConflictAsync(CopyConflict conflict)
  {
    var answer = new TaskCompletionSource<ConflictAction>(TaskCreationOptions.RunContinuationsAsynchronously);
    this.App!.Invoke(app =>
    {
      var button = _cts.IsCancellationRequested ? null : MessageBox.Query(app!, "File Exists",
        $"{conflict.Target.FullPath}\n\nExisting: {Format(conflict.Target)}\nNew: {Format(conflict.Source)}",
        "Overwrite", "All", "Skip", "Skip All", "Cancel");
      answer.SetResult(button switch
      {
        0 => ConflictAction.Overwrite,
        1 => ConflictAction.OverwriteAll,
        2 => ConflictAction.Skip,
        3 => ConflictAction.SkipAll,
        _ => ConflictAction.Cancel
      });
    });
    return answer.Task;
  }

  private static string Format(FileEntry entry) => $"{entry.Modified:yyyy-MM-dd HH:mm:ss}, {new ByteSize(entry.Size)}";

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    if (disposing)
      _cts.Dispose();
    base.Dispose(disposing);
  }
}
