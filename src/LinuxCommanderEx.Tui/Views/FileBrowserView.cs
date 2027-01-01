using LinuxCommanderEx.Core.Features.FileBrowser;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// File browser with one or two panes. Each pane shows the local or any remote system.
/// </summary>
public class FileBrowserView : ManagementView, INavigationTarget
{
  private const int ViewedBytes = 1_000_000;
  private const int MaxViewedBytes = 20_000_000;

  private readonly FileSystemFactory _factory;
  private readonly ILogger<FileBrowserView> _logger;
  private readonly ScenarioNavigator _navigator;
  private readonly FilePane _leftPane = new();
  private readonly FilePane _rightPane = new() {Visible = false};
  private readonly Dictionary<Key, Func<Task>> _keys;
  private FilePane _activePane;
  private string? _startFolder;
  private SystemSelectionPopup? _systemSelection;
  private IReadOnlyList<FileSystemSource> _selectableSources = [];

  public FileBrowserView(FileSystemFactory factory, ScenarioNavigator navigator, ILogger<FileBrowserView> logger) : base("Files", 2, logger)
  {
    _factory = factory;
    _navigator = navigator;
    _logger = logger;
    _activePane = _leftPane;

    _leftPane.Width = Dim.Func(_ => _rightPane.Visible ? Content.Viewport.Width / 2 : Content.Viewport.Width);
    _rightPane.X = Pos.Right(_leftPane);
    _rightPane.Width = Dim.Fill();
    foreach (var pane in new[] {_leftPane, _rightPane})
    {
      pane.Height = Dim.Fill();
      pane.MarksChanged += ShowStatus;
      pane.ParentRequested += () => _ = OpenParentAsync(pane);
      pane.OtherPaneRequested += TrySwitchPane;
      pane.HasFocusChanged += (_, _) =>
      {
        if (!pane.HasFocus) return;

        _activePane = pane;
        ShowStatus();
      };
      AddTable(pane, OpenSelectedAsync);
    }

    ResizablePanes.Connect(Orientation.Horizontal, reserved: 0, _leftPane, _rightPane);

    AddButtons(2, "",
      ("F2 Permissions", ChangePermissionsAsync),
      ("F3 View", ViewAsync),
      ("F5 Copy", CopyAsync),
      ("F6 Move", MoveAsync),
      ("F7 Folder", CreateFolderAsync),
      ("F8 Delete", DeleteAsync));
    AddButtons(1, "",
      ("One/Two _Panes", TogglePanesAsync),
      ("S_ystem", SelectSystemAsync),
      ("_Go to", GoToAsync),
      ("_Terminal", OpenTerminalAsync));
    AddRefreshButton();

    _keys = new Dictionary<Key, Func<Task>>
    {
      [Key.F2] = ChangePermissionsAsync,
      [Key.F3] = ViewAsync,
      [Key.F5] = CopyAsync,
      [Key.F6] = MoveAsync,
      [Key.F7] = CreateFolderAsync,
      [Key.F8] = DeleteAsync,
      [Key.DeleteChar] = DeleteAsync,
    };
  }

  private FilePane OtherPane => _activePane == _leftPane ? _rightPane : _leftPane;

  /// <param name="argument">The folder to show first</param>
  public void SetArgument(string argument) => _startFolder = argument;

  private bool HasTwoPanes => _rightPane.Visible;

  /// <summary>
  /// Loads the folders of all visible panes. Problems of one pane do not affect the other one.
  /// </summary>
  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    if (_leftPane.Files is null)
      SetSource(_leftPane, _factory.GetCurrent());
    if (HasTwoPanes && _rightPane.Files is null)
      SetSource(_rightPane, FileSystemFactory.Local);

    var errors = await Task.WhenAll(new[] {_leftPane, _rightPane}.Where(p => p.Visible).Select(p => LoadPaneAsync(p, cancellationToken)));
    return errors.FirstOrDefault(e => e is not null) ?? GetStatus();
  }

  /// <returns>An error message, or null</returns>
  private async Task<string?> LoadPaneAsync(FilePane pane, CancellationToken cancellationToken)
  {
    var files = pane.Files!;
    try
    {
      var startFolder = pane == _leftPane ? _startFolder : null;
      _startFolder = null; // only once: it may not exist any more
      var content = await files.ListAsync(pane.Folder ?? startFolder ?? await files.GetHomeAsync(cancellationToken), cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      pane.ShowFolder(content);
      RememberFolder(pane);
      return null;
    }
    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
    {
      _logger.LogError(ex, "Error loading a folder");
      // The parent folder can still be opened
      if (pane.Folder is { } folder)
        pane.ShowFolder(new FolderContent(folder, [], false));
      return $"{files.System.DisplayText}: {ex.Message.ReplaceLineEndings(" ")}";
    }
  }

  /// <summary>
  /// The terminal view suggests the folder that was shown last
  /// </summary>
  private void RememberFolder(FilePane pane)
  {
    if (pane.Source?.System == _factory.GetCurrent().System)
      _navigator.LastFolder = pane.Folder;
  }

  private void SetSource(FilePane pane, FileSystemSource source) => pane.SetFileSystem(source, _factory.Create(source));

  /// <inheritdoc />
  protected override bool OnKeyDown(Key key)
  {
    if (!_keys.TryGetValue(key, out var action)) return base.OnKeyDown(key);

    if (!IsBusy)
      _ = action();
    return true;
  }

  private bool TrySwitchPane()
  {
    if (!HasTwoPanes) return false;

    OtherPane.SetFocus();
    return true;
  }

  private void ShowStatus()
  {
    if (!IsBusy)
      SetStatus(GetStatus());
  }

  private string GetStatus()
  {
    var entries = _activePane.Items.Where(e => !e.IsParent).ToList();
    var marked = _activePane.MarkedEntries;
    var status = $"Folders: {entries.Count(e => e.IsFolder)}, files: {entries.Count(e => !e.IsFolder)} ({GetSize(entries)})";
    return marked.Count == 0 ? status : $"{status}, marked: {marked.Count} ({GetSize(marked)})";

    static ByteSize GetSize(IEnumerable<FileEntry> entries) => new(entries.Sum(e => e.Size));
  }

  private Task OpenSelectedAsync() => _activePane.SelectedItem switch
  {
    null => Task.CompletedTask,
    { IsParent: true } => OpenParentAsync(_activePane),
    { IsFolder: true } folder => OpenAsync(_activePane, folder.FullPath),
    _ => ViewAsync()
  };

  private Task OpenParentAsync(FilePane pane) =>
    pane is { Files: { } files, Folder: { } folder } && files.GetParent(folder) is { } parent
      ? OpenAsync(pane, parent, parent.Length == 0 ? folder : files.GetName(folder))
      : Task.CompletedTask;

  /// <summary>
  /// Opens a folder. The pane does not change if that fails.
  /// </summary>
  private Task OpenAsync(FilePane pane, string path, string? nameToSelect = null) =>
    RunAsync("Loading...", async cancellationToken =>
    {
      var content = await pane.Files!.ListAsync(path, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      pane.ShowFolder(content, nameToSelect);
      RememberFolder(pane);
    }, _ => Task.FromResult(GetStatus()));

  /// <summary>
  /// Opens a shell in the shown folder. It uses the connection to the managed system, so the pane must show this one.
  /// </summary>
  private Task OpenTerminalAsync()
  {
    if (_activePane.Source?.System != _factory.GetCurrent().System)
      ShowMessage("Terminal", "The terminal is only available for the system in the menu line.\nSwitch to this system with F9 first.");
    else if (CheckIsRealFolder(_activePane))
      _navigator.OpenTerminal(new TerminalRequest(_activePane.Folder));
    return Task.CompletedTask;
  }

  private async Task GoToAsync()
  {
    if (_activePane.Files is not { } files) return;

    using var dialog = new FormDialog("Go To Folder", "Open");
    var pathField = dialog.AddTextField("Path:", _activePane.Folder ?? "");
    if (!dialog.Run(this.App!)) return;

    if (TryGetFullPath(_activePane, pathField.Text) is { } path)
      await OpenAsync(_activePane, path);
  }

  private async Task TogglePanesAsync()
  {
    if (HasTwoPanes)
    {
      _leftPane.SetFocus();
      _rightPane.Visible = false;
      Content.SetNeedsLayout();
      return;
    }

    _rightPane.Visible = true;
    Content.SetNeedsLayout();
    await ReloadAsync();
    _rightPane.SetFocus();
  }

  private Task SelectSystemAsync()
  {
    if (_systemSelection is null)
    {
      _systemSelection = new SystemSelectionPopup();
      _systemSelection.SystemSelected += index =>
      {
        var source = _selectableSources[index];
        var pane = _activePane;
        // Wait until the popup has finished processing the key or mouse event
        this.App!.AddTimeout(TimeSpan.Zero, () =>
        {
          if (!IsBusy)
          {
            SetSource(pane, source);
            pane.SetFocus();
            _ = ReloadAsync();
          }

          return false; // do not repeat
        });
      };
    }

    _selectableSources = _factory.GetAll();
    var position = _activePane.FrameToScreen();
    _systemSelection.Show(this.App!, _selectableSources.Select(s => s.System).ToList(), _activePane.Source?.System,
      new System.Drawing.Point(position.X + 1, position.Y + 1));
    return Task.CompletedTask;
  }

  private async Task ViewAsync()
  {
    if (_activePane is not { Files: { } files, SelectedItem: { IsFolder: false } file }) return;
    if (file.Kind != FileKind.File)
    {
      ShowMessage("View", file.Kind == FileKind.BrokenLink ? "The target of the link is missing or not accessible." : "Only regular files can be viewed.");
      return;
    }

    if (await TryReadAsync("Reading...", token => files.ReadStartAsync(file.FullPath, ViewedBytes, token)) is not { } start) return;
    if (FileText.Decode(start) is not { } text)
    {
      ShowMessage("View", $"{file.Name} is not a text file.");
      return;
    }

    var fullTitle = file.Size > MaxViewedBytes ? $"{file.FullPath} (first {new ByteSize(MaxViewedBytes)})" : file.FullPath;
    var fullText = new FullText(file.Size > MaxViewedBytes ? "Load _More" : "Load _All", fullTitle, _ => start.IsCutOff,
      async token => FileText.Decode(await files.ReadStartAsync(file.FullPath, MaxViewedBytes, token)) ?? throw new IOException("This is not a text file."));
    await ShowTextAsync("Reading...", _ => Task.FromResult(text),
      start.IsCutOff ? $"{file.FullPath} (first {new ByteSize(ViewedBytes)})" : file.FullPath, fullText: fullText);
  }

  private async Task CreateFolderAsync()
  {
    if (!CheckIsRealFolder(_activePane)) return;

    var (files, folder) = (_activePane.Files!, _activePane.Folder!);
    FormDialog dialog = null!;
    TextField nameField = null!;
    dialog = new FormDialog("New Folder", "Create", validate: () => files.ValidateName(nameField.Text));
    using (dialog)
    {
      nameField = dialog.AddTextField("Name:");
      if (!dialog.Run(this.App!)) return;
    }

    var pane = _activePane;
    var name = nameField.Text;
    await RunAsync("Creating the folder...", async token =>
    {
      await files.CreateFolderAsync(files.Combine(folder, name), token);
      pane.ShowFolder(await files.ListAsync(folder, token), name);
    });
  }

  private async Task DeleteAsync()
  {
    if (_activePane is not { Files: { } files, ActionEntries: { Count: > 0 } entries } || !CheckIsRealFolder(_activePane)) return;

    const int maxNames = 8;
    var lines = entries.Take(maxNames).Select(e => e switch
    {
      { IsLink: true } => $"{e.Name} (only the link)",
      { IsFolder: true } => $"{e.Name} (folder with its content)",
      _ => e.Name
    }).ToList();
    if (entries.Count > maxNames)
      lines.Add($"... and {entries.Count - maxNames} more");
    if (!Confirm("Delete", $"Delete {(entries.Count == 1 ? "this entry" : $"these {entries.Count} entries")} from {files.System.DisplayText}, {_activePane.Folder}?\n\n{string.Join('\n', lines)}\n\nThis cannot be undone.")) return;

    await RunAsync("Deleting...", async token =>
    {
      foreach (var entry in entries)
        await files.DeleteAsync(entry, token);
    });
  }

  private async Task ChangePermissionsAsync()
  {
    if (_activePane is not { Files: { } files, ActionEntries: { Count: > 0 } entries }) return;
    if (!files.SupportsPermissions)
    {
      ShowMessage("Permissions", "Unix permissions are not available on Windows.");
      return;
    }

    var owners = FileOwners.Empty;
    var permissions = await TryReadAsync("Reading...", async token =>
    {
      var result = await files.GetPermissionsAsync(entries[0].FullPath, token);
      owners = await GetOwnersAsync(files, token);
      return result;
    });
    if (permissions is null) return;

    var target = entries.Count == 1 ? entries[0].FullPath : $"{entries.Count} entries, showing the permissions of {entries[0].Name}\nLeave owner and group empty to keep them.";
    if (entries.Any(e => e.IsLink))
      target += "\nFor links, their targets are changed.";
    if (PermissionsDialog.Run(this.App!, target, permissions, owners, entries.Count > 1) is not { } change) return;

    await RunAsync("Changing the permissions...", async token =>
    {
      foreach (var entry in entries)
      {
        if ((change.Owner ?? change.Group) is not null)
          await files.SetOwnerAsync(entry.FullPath, change.Owner, change.Group, change.Mode, token);
        else if (change.Mode is { } mode)
          await files.SetModeAsync(entry.FullPath, mode, token);
      }
    });
  }

  /// <summary>
  /// Names can also be entered, so a failure must not prevent changing the permissions
  /// </summary>
  private async Task<FileOwners> GetOwnersAsync(IFileSystem files, CancellationToken cancellationToken)
  {
    try
    {
      return await files.GetOwnersAsync(cancellationToken);
    }
    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
    {
      _logger.LogWarning(ex, "The users and groups of {System} are not available", files.System.DisplayText);
      return FileOwners.Empty;
    }
  }

  private async Task MoveAsync()
  {
    if (_activePane is not { Files: { } files, ActionEntries: { Count: > 0 } entries } pane || !CheckIsRealFolder(pane)) return;

    var canUseOtherPane = HasTwoPanes && OtherPane.IsRealFolder && OtherPane.Files!.MachineId == files.MachineId;
    var hint = HasTwoPanes && OtherPane.Files is { } other && other.MachineId != files.MachineId
      ? "Moving to another system is not supported. Copy and delete instead."
      : null;
    if (AskForTarget("Rename or Move", "Move", entries, files, canUseOtherPane ? OtherPane.Folder! : pane.Folder!, pane, hint) is not { } path) return;

    await RunAsync("Moving...", async token =>
    {
      var (folder, newName) = await GetTargetAsync(files, path, entries, token);
      foreach (var entry in entries)
        await files.MoveAsync(entry, files.Combine(folder, newName ?? entry.Name), token);

      if (newName is not null && folder == pane.Folder)
        pane.ShowFolder(await files.ListAsync(folder, token), newName);
    });
  }

  private async Task CopyAsync()
  {
    if (_activePane is not { Files: { } files, ActionEntries: { Count: > 0 } entries } pane || !CheckIsRealFolder(pane)) return;

    var targetPane = HasTwoPanes ? OtherPane : pane;
    if (!CheckIsRealFolder(targetPane)) return;

    var target = targetPane.Files!;
    if (AskForTarget("Copy", "Copy", entries, target, targetPane.Folder!, targetPane, null) is not { } path) return;

    CopyResult? result = null;
    await RunAsync("Copying...", async token =>
    {
      var (folder, newName) = await GetTargetAsync(target, path, entries, token);
      result = await CopyProgressDialog.RunAsync(this.App!, files, entries, target, folder, newName, token);
      if (!result.IsCancelled)
        pane.ClearMarks();
    });

    if (result is { Messages.Count: > 0 } or { IsCancelled: true })
      await ShowTextAsync("", _ => Task.FromResult(
        $"Copied files: {result.Files}, created folders: {result.Folders}\n\n{string.Join('\n', result.Messages)}"),
        result.IsCancelled ? "Copying Was Cancelled" : "Not Everything Was Copied");
  }

  /// <summary>
  /// Asks for the path to copy or move entries to
  /// </summary>
  /// <returns>The complete path, or null if the user has cancelled</returns>
  private string? AskForTarget(string title, string confirmText, IReadOnlyList<FileEntry> entries, IFileSystem target, string folder, FilePane basePane, string? hint)
  {
    using var dialog = new FormDialog(title, confirmText, labelWidth: 6);
    dialog.AddHint(entries.Count == 1 ? Shorten(entries[0].FullPath) : $"{entries.Count} entries from {Shorten(_activePane.Folder!)}");
    // With a single entry, the name can be changed at the same time
    var pathField = dialog.AddTextField("To:", entries.Count == 1 ? target.Combine(folder, entries[0].Name) : folder);
    dialog.AddHint(hint ?? $"On {target.System.DisplayText}. Existing folders are merged.");
    return dialog.Run(this.App!) ? TryGetFullPath(basePane, pathField.Text) : null;

    static string Shorten(string path) => path.Length <= 45 ? path : $"…{path[^44..]}";
  }

  /// <summary>
  /// Splits the path that the user has entered. As with cp and mv, an existing folder gets the entries as its content.
  /// </summary>
  /// <returns>The target folder, and the new name if it is not the old one</returns>
  private static async Task<(string Folder, string? NewName)> GetTargetAsync(IFileSystem files, string path, IReadOnlyList<FileEntry> entries, CancellationToken cancellationToken)
  {
    // The suggested path of an existing folder with the same name means the folder itself: its content is merged
    var name = files.GetName(path);
    var isOwnName = entries.Count == 1 && name == entries[0].Name;
    if (!isOwnName && await files.FindAsync(path, cancellationToken) is { IsFolder: true })
      return (path, null);

    if (entries.Count > 1)
      throw new IOException($"The folder {path} does not exist.");
    if (files.ValidateName(name) is { } error)
      throw new IOException(error);

    return (files.GetParent(path)!, name);
  }

  private string? TryGetFullPath(FilePane pane, string input)
  {
    try
    {
      if (string.IsNullOrWhiteSpace(input))
        throw new IOException("Enter a path.");
      return pane.Files!.GetFullPath(pane.Folder ?? "", input);
    }
    catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
    {
      MessageBox.ErrorQuery(this.App!, "Error", ex.Message, "OK");
      return null;
    }
  }

  private bool CheckIsRealFolder(FilePane pane)
  {
    if (pane.IsRealFolder) return true;

    ShowMessage("Files", "Open a folder first.");
    return false;
  }
}
