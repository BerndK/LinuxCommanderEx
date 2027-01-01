using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Base class for views that load data from the managed system and change it. Shows a status line at the top,
/// the content of the derived view, and buttons at the bottom. Only one action runs at a time.
/// </summary>
public abstract class ManagementView : BaseView
{
  private readonly ILogger _logger;
  private readonly Label _statusLabel;
  private readonly ReadOnlyTextView _errorView;
  private readonly List<Button> _contentButtons = new();
  private readonly CancellationTokenSource _disposeCts = new();
  private View? _statusLineView;
  private View? _focusedContent;
  private int _actionCount;

  protected ManagementView(string title, int buttonRows, ILogger logger)
  {
    _logger = logger;
    DisposeToken = _disposeCts.Token;
    Title = title;

    _statusLabel = new Label {HotKeySpecifier = TuiHelper.NoHotKey, X = 0, Y = 0, Width = Dim.Fill()};
    Content = new View {X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(buttonRows), CanFocus = true, TabStop = TabBehavior.TabStop};
    _errorView = new ReadOnlyTextView {X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(buttonRows), Visible = false};
    Add(_statusLabel, Content, _errorView);

    // Load once the view is part of the running UI, not while it is still being constructed
    Initialized += async (_, _) => await ReloadAsync();
  }

  /// <summary>
  /// The area for the derived view. It is hidden while there is no data because of an error.
  /// </summary>
  protected View Content { get; }

  protected bool IsBusy { get; private set; }

  /// <summary>
  /// Cancelled when the view is disposed
  /// </summary>
  protected CancellationToken DisposeToken { get; private set; }

  /// <summary>
  /// Loads and shows all data
  /// </summary>
  /// <returns>The text for the status line</returns>
  protected abstract Task<string> LoadAsync(CancellationToken cancellationToken);

  /// <summary>
  /// Changes the status line, e.g. for another selection. Do not call it while an action is running.
  /// </summary>
  protected void SetStatus(string status) => _statusLabel.Text = status;

  /// <summary>
  /// Shows a view in the status line, behind the text. Like the content, it is hidden after an error.
  /// </summary>
  protected void SetStatusLineView(View view)
  {
    // The label does not shrink, so that the view does not jump while a short progress text is shown
    _statusLabel.Width = Dim.Auto(DimAutoStyle.Text, minimumContentDim: Dim.Func(_ => _statusLabel.Frame.Width));
    view.X = Pos.Right(_statusLabel) + 2;
    view.Y = 0;
    _statusLineView = view;
    Add(view);
  }

  protected Task ReloadAsync() => RunAsync("Loading...");

  /// <summary>
  /// Loads data in the background again and again, until the view is disposed. Other actions are not blocked: if one is
  /// started in the meantime, the data is not shown, as it may be older than the change.
  /// </summary>
  /// <param name="interval">Time between the end of loading and the next start</param>
  /// <param name="isEnabled">Whether to load at the moment</param>
  /// <param name="load">Loads the data and returns the function that shows it, which returns the text for the status line</param>
  protected void StartAutoRefresh(TimeSpan interval, Func<bool> isEnabled, Func<CancellationToken, Task<Func<string>>> load) =>
    Initialized += async (_, _) =>
    {
      var cancellationToken = DisposeToken;
      try
      {
        while (true)
        {
          await Task.Delay(interval, cancellationToken);
          // After an error, the user has to decide when to try it again
          if (IsBusy || !Content.Visible || !isEnabled()) continue;

          var actions = _actionCount;
          try
          {
            var show = await load(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsBusy && actions == _actionCount && isEnabled())
              SetStatus(show());
          }
          catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
          {
            _logger.LogWarning(ex, "The automatic refresh has failed");
            if (!IsBusy && actions == _actionCount)
              SetStatus($"Refresh failed: {ex.Message.Split('\n')[0]}");
          }
        }
      }
      catch (Exception) when (cancellationToken.IsCancellationRequested)
      {
        // The view is gone
      }
      catch (Exception ex)
      {
        _logger.LogError(ex, "The automatic refresh has stopped");
      }
    };

  /// <summary>
  /// Adds a row of buttons
  /// </summary>
  /// <param name="rowFromBottom">1 for the last row of the view</param>
  /// <param name="label">Text in front of the buttons, may be empty</param>
  /// <param name="actions">Text and action of each button. The actions are not called while another one is running.</param>
  /// <returns>The label and the buttons, e.g. to show them for one tab only</returns>
  protected IReadOnlyList<View> AddButtons(int rowFromBottom, string label, params (string Text, Func<Task> Action)[] actions)
  {
    var labelView = new Label {X = 0, Y = Pos.AnchorEnd(rowFromBottom), Text = label};
    Add(labelView);

    var views = new List<View> {labelView};
    View previous = labelView;
    foreach (var (text, action) in actions)
    {
      previous = AddButton(text, Pos.Right(previous) + (previous == labelView && label.Length == 0 ? 0 : 1), rowFromBottom, action);
      _contentButtons.Add((Button)previous);
      views.Add(previous);
    }

    return views;
  }

  /// <summary>
  /// Adds the button for loading the data again, which is also available after an error
  /// </summary>
  protected void AddRefreshButton() => AddButton("_Refresh", Pos.AnchorEnd(), 1, ReloadAsync);

  /// <summary>
  /// Executes a change and reloads the data, also after an error. Cancelled when the view is disposed.
  /// </summary>
  /// <param name="progress">Text for the status line while it is running</param>
  /// <param name="change">The change to execute, or null to load only</param>
  /// <param name="load">Loads the data; null loads all data</param>
  protected async Task RunAsync(string progress, Func<CancellationToken, Task>? change = null,
    Func<CancellationToken, Task<string>>? load = null)
  {
    if (IsBusy) return;

    IsBusy = true;
    _actionCount++;
    var cancellationToken = DisposeToken;
    try
    {
      _statusLabel.Text = progress;
      Exception? changeError = null;
      try
      {
        if (change != null)
          await change(cancellationToken);
      }
      catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
      {
        _logger.LogError(ex, "Error executing a change");
        changeError = ex;
      }

      var status = await (load ?? LoadAsync)(cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      _statusLabel.Text = status;
      ShowContent(null);

      if (changeError != null)
        MessageBox.ErrorQuery(this.App!, "Error", changeError.Message, "OK");
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      // The view is gone: nothing to display
      _logger.LogInformation("Loading cancelled");
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error loading data");
      _statusLabel.Text = "Loading failed.";
      ShowContent(ex.Message);
    }
    finally
    {
      IsBusy = false;
    }
  }

  /// <summary>
  /// Reads something that is shown in a dialog. The data of the view is not reloaded.
  /// </summary>
  /// <param name="progress">Text for the status line while it is running</param>
  /// <param name="read">Reads the text</param>
  /// <param name="title">Title of the dialog</param>
  /// <param name="startAtEnd">Whether to scroll to the end</param>
  /// <param name="fullText">Set if the text may be cut off and the rest can be read on demand</param>
  protected async Task ShowTextAsync(string progress, Func<CancellationToken, Task<string>> read, string title, bool startAtEnd = false,
    FullText? fullText = null)
  {
    if (IsBusy) return;

    IsBusy = true;
    var cancellationToken = DisposeToken;
    var status = _statusLabel.Text;
    try
    {
      _statusLabel.Text = progress;
      var text = await read(cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();

      using var dialog = new TextDialog(title, text, startAtEnd, fullText);
      this.App!.Run(dialog);
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      _logger.LogInformation("Reading cancelled");
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error reading data");
      MessageBox.ErrorQuery(this.App!, "Error", ex.Message, "OK");
    }
    finally
    {
      if (!cancellationToken.IsCancellationRequested)
        _statusLabel.Text = status;
      IsBusy = false;
    }
  }

  /// <summary>
  /// Reads something that is needed for the next step of an action. Shows a message if it fails.
  /// </summary>
  /// <param name="progress">Text for the status line while it is running</param>
  /// <param name="read">Reads the data</param>
  /// <returns>The data, or null if the action must not continue</returns>
  protected async Task<T?> TryReadAsync<T>(string progress, Func<CancellationToken, Task<T>> read) where T : class
  {
    if (IsBusy) return null;

    IsBusy = true;
    var cancellationToken = DisposeToken;
    var status = _statusLabel.Text;
    try
    {
      _statusLabel.Text = progress;
      var data = await read(cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      return data;
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      _logger.LogInformation("Reading cancelled");
      return null;
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error reading data");
      MessageBox.ErrorQuery(this.App!, "Error", ex.Message, "OK");
      return null;
    }
    finally
    {
      if (!cancellationToken.IsCancellationRequested)
        _statusLabel.Text = status;
      IsBusy = false;
    }
  }

  /// <summary>
  /// Starts a script that runs in the background, shows its output, and reloads the data when it has ended or the user does not want to wait
  /// </summary>
  /// <param name="progress">Text for the status line while it is being started</param>
  /// <param name="title">Title of the dialog with the output</param>
  /// <param name="runner">Reads the output</param>
  /// <param name="start">Starts the script</param>
  protected async Task RunJobAsync(string progress, string title, BackgroundJobRunner runner, Func<CancellationToken, Task<BackgroundJob>> start)
  {
    if (await TryReadAsync(progress, start) is not { } job) return;

    JobDialog.Run(this.App!, title, runner, job);
    await ReloadAsync();
  }

  protected bool Confirm(string title, string message) =>
    MessageBox.Query(this.App!, title, message, "Yes", "No") == 0;

  protected void ShowMessage(string title, string message) => MessageBox.Query(this.App!, title, message, "OK");

  private void ShowContent(string? error)
  {
    _errorView.Text = error ?? string.Empty;
    if (_errorView.Visible == (error != null)) return;

    _errorView.Visible = error != null;
    Content.Visible = error is null;
    if (_statusLineView != null)
      _statusLineView.Visible = error is null;
    foreach (var button in _contentButtons)
      button.Enabled = error is null;
    if (error is null)
      Content.SetFocus();
  }

  private Button AddButton(string text, Pos x, int rowFromBottom, Func<Task> action)
  {
    var button = new Button {X = x, Y = Pos.AnchorEnd(rowFromBottom), Text = text};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;

      // The button takes the focus after this event. Run the action in the next iteration of the main loop,
      // so that the content gets the focus back and the keys work on the selected row again.
      this.App!.AddTimeout(TimeSpan.Zero, () =>
      {
        _ = RunActionAsync(action);
        return false; // do not repeat
      });
    };
    Add(button);
    return button;
  }

  private async Task RunActionAsync(Func<Task> action)
  {
    if (_disposeCts.IsCancellationRequested) return;

    if (Content.Visible)
      (_focusedContent ?? Content).SetFocus();
    if (!IsBusy)
      await action();
  }

  /// <summary>
  /// Adds a table to the content. Enter calls the action; the table gets the focus back after a button was used.
  /// </summary>
  /// <param name="table">The table</param>
  /// <param name="enterAction">The action for Enter</param>
  /// <param name="parent">The view that contains the table; null for the content itself</param>
  protected void AddTable<T>(ListTable<T> table, Func<Task> enterAction, View? parent = null) where T : class
  {
    table.HasFocusChanged += (_, _) =>
    {
      if (table.HasFocus)
        _focusedContent = table;
    };
    table.Accepting += (_, e) =>
    {
      e.Handled = true;
      if (!IsBusy)
        _ = enterAction();
    };
    (parent ?? Content).Add(table);
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    // Dispose may be called twice (by MainWindow and by the DI container)
    if (disposing && !_disposeCts.IsCancellationRequested)
    {
      _disposeCts.Cancel();
      _disposeCts.Dispose();
    }

    base.Dispose(disposing);
  }
}
