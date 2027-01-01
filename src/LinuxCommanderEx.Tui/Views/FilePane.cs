using System.Drawing;
using System.Globalization;
using LinuxCommanderEx.Core.Features.FileBrowser;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Text;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows a folder of a local or remote system. Several entries can be marked with the keyboard and the mouse.
/// Folders always come before files, whatever the table is sorted by. Pointing at a date shows details of the entry.
/// </summary>
public class FilePane : ListTable<FileEntry>
{
  private const int NameColumn = 0;
  private const int SizeColumn = 1;
  private const int ModifiedColumn = 2;
  private const int PermissionsColumn = 3;
  private const int ScrollStep = 4;

  private readonly HashSet<string> _marked;
  private bool _isElevated;
  private string _searchText = string.Empty;
  private DateTime _lastTyped;

  // While a range is being marked: the row where it starts, and what was marked before
  private int? _rangeStart;
  private HashSet<string> _markedBeforeRange = [];

  private ToolTipHost<Label>? _hint;
  private FileEntry? _hintEntry;
  private CancellationTokenSource? _hintCts;
  // By name, for the shown folder
  private readonly Dictionary<string, FileDetails> _details = new();

  public FilePane() : this(new HashSet<string>())
  {
  }

  private FilePane(HashSet<string> marked) : base("", e => e.Name, new Dictionary<string, Func<FileEntry, object>>
  {
    // The icon is part of the name, as the lines between the columns can only be removed for the whole table
    ["Name"] = e => new SortableText(GetNameText(e, marked.Contains(e.Name)), e.Name),
    ["Size"] = e => e.Kind == FileKind.File ? new CompactByteSize(e.Size) : "",
    ["Modified"] = e => e.Modified is { } modified ? new CompactDate(modified) : "",
    ["Perms"] = e => e.Mode is { } mode ? FileModeText.ToFourDigits(mode) : "",
  })
  {
    _marked = marked;
    HotKeySpecifier = TuiHelper.NoHotKey; // paths may contain underscores
    ViewportSettings |= ViewportSettingsFlags.HasHorizontalScrollBar; // only shown if needed
    MousePositionTracking = true; // for the hint

    var nameStyle = Style.GetOrCreateColumnStyle(NameColumn);
    nameStyle.TruncationIndicator = "…";
    nameStyle.ColorGetter = args => IsRow(args.RowIndex) && Items[args.RowIndex] is { IsLink: true } entry && !marked.Contains(entry.Name)
      ? new Scheme(args.RowScheme) { Normal = new Attribute(args.RowScheme.CodeType.Foreground, args.RowScheme.Normal.Background) }
      : null;
    Style.GetOrCreateColumnStyle(SizeColumn).Alignment = Alignment.End;
    // The widths must not depend on the visible rows: showing the scrollbar hides a row, which could hide the scrollbar again
    Style.GetOrCreateColumnStyle(SizeColumn).MinWidth = CompactText.SizeLength;
    Style.GetOrCreateColumnStyle(ModifiedColumn).MinWidth = CompactText.DateLength;
    Style.RowColorGetter = args =>
    {
      if (!IsRow(args.RowIndex) || !marked.Contains(Items[args.RowIndex].Name)) return null;

      var scheme = GetScheme();
      return new Scheme(scheme) { Normal = scheme.HotNormal };
    };
    FrameChanged += (_, _) => UpdateTitle();
    AddCommands();
  }

  /// <summary>Raised when an entry was marked or unmarked</summary>
  public event Action? MarksChanged;

  public event Action? ParentRequested;

  /// <summary>Raised for the Tab key. Returns whether there is another pane.</summary>
  public event Func<bool>? OtherPaneRequested;

  public FileSystemSource? Source { get; private set; }

  /// <summary>The file system; null until <see cref="SetFileSystem"/> was called</summary>
  public IFileSystem? Files { get; private set; }

  /// <summary>The shown folder; null until the first one was loaded</summary>
  public string? Folder { get; private set; }

  /// <summary>
  /// Whether files can be created here. The list of drives of a Windows system is not a folder.
  /// </summary>
  public bool IsRealFolder => !string.IsNullOrEmpty(Folder);

  public IReadOnlyList<FileEntry> MarkedEntries => Items.Where(e => _marked.Contains(e.Name)).ToList();

  /// <summary>
  /// The entries for an action: the marked ones, otherwise the selected one. Never contains "..".
  /// </summary>
  public IReadOnlyList<FileEntry> ActionEntries =>
    MarkedEntries is { Count: > 0 } marked ? marked
    : SelectedItem is { IsParent: false } selected ? [selected]
    : [];

  /// <summary>
  /// Shows another system. The previous file system is disposed.
  /// </summary>
  public void SetFileSystem(FileSystemSource source, IFileSystem files)
  {
    Files?.Dispose();
    (Source, Files, Folder) = (source, files, null);
    _marked.Clear();
    ShowEntries([], null);
  }

  /// <param name="content">The folder to show</param>
  /// <param name="nameToSelect">The entry to select; null for the current one, or the first one in another folder</param>
  public void ShowFolder(FolderContent content, string? nameToSelect = null)
  {
    var isSameFolder = Folder == content.Path;
    if (!isSameFolder)
      _marked.Clear();
    else
      _marked.IntersectWith(content.Entries.Select(e => e.Name));

    Folder = content.Path;
    _isElevated = content.IsElevated;
    if (isSameFolder)
      KeepHorizontalPosition(() => ShowEntries(content.Entries, nameToSelect));
    else
      ShowEntries(content.Entries, nameToSelect ?? "..");
  }

  public void ClearMarks()
  {
    EndRange();
    _marked.Clear();
    SetNeedsDraw();
  }

  private void ShowEntries(IReadOnlyList<FileEntry> entries, string? nameToSelect)
  {
    HideHint();
    _details.Clear();
    EndRange();
    if (Folder is not null && Files?.GetParent(Folder) is { } parent)
      entries = [FileEntry.CreateParent(parent), .. entries];

    var nameStyle = Style.GetOrCreateColumnStyle(NameColumn);
    nameStyle.MinWidth = nameStyle.MaxWidth =
      Math.Clamp(entries.Select(e => GetNameText(e, false).GetColumns()).DefaultIfEmpty().Max(), 12, MaxCellWidth);
    Style.GetOrCreateColumnStyle(PermissionsColumn).Visible = Files is not { SupportsPermissions: false };

    SetItems(entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(), nameToSelect);
    UpdateTitle();
  }

  /// <inheritdoc />
  protected override IReadOnlyList<FileEntry> Sort(IReadOnlyList<FileEntry> items, string? column, bool isDescending) =>
  [
    .. items.Where(e => e.IsParent),
    .. base.Sort(items.Where(e => e is { IsFolder: true, IsParent: false }).ToList(), column, isDescending),
    .. base.Sort(items.Where(e => !e.IsFolder).ToList(), column, isDescending)
  ];

  /// <summary>
  /// Typing selects the next entry whose name starts with the text. The base class would search the first column,
  /// whose text starts with the icons.
  /// </summary>
  protected override bool OnKeyDownNotHandled(Key key)
  {
    if (key.IsAlt || key.IsCtrl || key.AsRune.Value <= ' ' || System.Text.Rune.IsControl(key.AsRune)) return false;

    var isNewSearch = DateTime.UtcNow - _lastTyped > TimeSpan.FromSeconds(1);
    _lastTyped = DateTime.UtcNow;
    _searchText = isNewSearch ? key.AsRune.ToString() : _searchText + key.AsRune;

    // A new search starts behind the selected entry, so that the same letter finds the next one
    var start = Math.Max(0, Value?.SelectedCell.Y ?? 0) + (isNewSearch ? 1 : 0);
    for (var i = 0; i < Items.Count; i++)
    {
      var row = (start + i) % Items.Count;
      if (!Items[row].Name.StartsWith(_searchText, StringComparison.OrdinalIgnoreCase)) continue;

      MoveCursor(() => SelectRow(row));
      break;
    }

    return true;
  }

  /// <inheritdoc />
  protected override bool OnKeyDown(Key key)
  {
    HideHint();
    if (key == Key.InsertChar || key == Key.Space)
    {
      ToggleMark();
      return true;
    }

    // By default, these keys also select another column, which is not visible
    if (key == Key.Home || key == Key.End)
    {
      InvokeCommand(key == Key.Home ? Command.Start : Command.End);
      return true;
    }

    if (key == Key.Backspace)
    {
      ParentRequested?.Invoke();
      return true;
    }

    return (key == Key.Tab && OtherPaneRequested?.Invoke() == true) || base.OnKeyDown(key);
  }

  /// <inheritdoc />
  protected override bool OnActivating(CommandEventArgs args)
  {
    EndRange();
    return KeepHorizontalPosition(() => base.OnActivating(args));
  }

  /// <inheritdoc />
  protected override void OnActivated(ICommandContext? ctx) => KeepHorizontalPosition(() => base.OnActivated(ctx));

  /// <inheritdoc />
  protected override bool OnAccepting(CommandEventArgs args)
  {
    EndRange();
    return KeepHorizontalPosition(() => base.OnAccepting(args));
  }

  /// <inheritdoc />
  protected override bool OnMouseEvent(Mouse mouse)
  {
    if (mouse is { Flags: MouseFlags.PositionReport, Position: { } position })
      UpdateHint(position, mouse.ScreenPosition);
    else
      HideHint();
    return base.OnMouseEvent(mouse);
  }

  /// <inheritdoc />
  protected override void OnMouseLeave()
  {
    HideHint();
    base.OnMouseLeave();
  }

  /// <summary>
  /// Replaces the commands of the base class: they would scroll back to the first column with each movement,
  /// and extend a selection of cells instead of marking entries
  /// </summary>
  private void AddCommands()
  {
    AddMovement(Command.Up, Command.UpExtend, () => MoveCursorByOffset(0, -1, false, null));
    AddMovement(Command.Down, Command.DownExtend, () => MoveCursorByOffset(0, 1, false, null));
    AddMovement(Command.PageUp, Command.PageUpExtend, () => PageUp(false, null));
    AddMovement(Command.PageDown, Command.PageDownExtend, () => PageDown(false, null));
    AddMovement(Command.Start, Command.StartExtend, () => MoveCursorToStartOfTable(false, null));
    AddMovement(Command.End, Command.EndExtend, () => MoveCursorToEndOfTable(false, null));
    AddMovement(null, Command.LeftStartExtend, () => MoveCursorToStartOfTable(false, null));
    AddMovement(null, Command.RightEndExtend, () => MoveCursorToEndOfTable(false, null));

    foreach (var command in new[] { Command.Left, Command.LeftExtend })
      AddCommand(command, () => ScrollHorizontally(-ScrollStep));
    foreach (var command in new[] { Command.Right, Command.RightExtend })
      AddCommand(command, () => ScrollHorizontally(ScrollStep));

    AddCommand(Command.SelectAll, ToggleAllMarks);
    // Clicks with a modifier key; the space bar is handled as a key
    AddCommand(Command.ToggleExtend, MarkByClick);
    MouseBindings.ReplaceCommands(MouseFlags.LeftButtonClicked | MouseFlags.Shift, Command.ToggleExtend);

    void AddMovement(Command? command, Command extendCommand, Action move)
    {
      if (command is { } moveCommand)
        AddCommand(moveCommand, () => MoveCursor(move));
      AddCommand(extendCommand, () => MarkWhileMoving(move));
    }
  }

  private int CursorRow => Value?.SelectedCell.Y ?? 0;

  private bool IsRow(int row) => row >= 0 && row < Items.Count;

  private void SelectRow(int row)
  {
    SetSelection(0, row, false, null);
    EnsureCursorIsVisible();
  }

  /// <returns>Whether another row was selected</returns>
  private bool? MoveCursor(Action move)
  {
    EndRange();
    var oldRow = CursorRow;
    KeepHorizontalPosition(move);
    return CursorRow != oldRow;
  }

  /// <summary>
  /// Marks all entries from the row where the first of several such movements has started
  /// </summary>
  private bool? MarkWhileMoving(Action move)
  {
    if (Items.Count == 0) return true;

    if (_rangeStart is null)
      (_rangeStart, _markedBeforeRange) = (CursorRow, [.. _marked]);
    KeepHorizontalPosition(move);

    var (first, last) = (Math.Min(_rangeStart.Value, CursorRow), Math.Max(_rangeStart.Value, CursorRow));
    _marked.Clear();
    _marked.UnionWith(_markedBeforeRange);
    _marked.UnionWith(Items.Take(first..(last + 1)).Where(CanBeMarked).Select(e => e.Name));
    OnMarksChanged();
    return true;
  }

  private void EndRange() => _rangeStart = null;

  private bool? MarkByClick(ICommandContext? context)
  {
    if (context?.Binding is not MouseBinding { MouseEvent: { Position: { } position } mouse }) return false;
    if (GetEntryAt(position, out var row, out _) is not { } entry) return true;

    SetFocus();
    if (mouse.Flags.HasFlag(MouseFlags.Shift))
      return MarkWhileMoving(() => SelectRow(row));

    MoveCursor(() => SelectRow(row));
    ToggleMark(entry);
    return true;
  }

  private bool? ToggleAllMarks()
  {
    EndRange();
    var names = Items.Where(CanBeMarked).Select(e => e.Name).ToList();
    if (_marked.Count == names.Count)
      _marked.Clear();
    else
      _marked.UnionWith(names);
    OnMarksChanged();
    return true;
  }

  private void ToggleMark()
  {
    if (SelectedItem is not { } entry) return;

    ToggleMark(entry);
    InvokeCommand(Command.Down);
  }

  private void ToggleMark(FileEntry entry)
  {
    EndRange();
    if (CanBeMarked(entry) && !_marked.Remove(entry.Name))
      _marked.Add(entry.Name);
    OnMarksChanged();
  }

  private void OnMarksChanged()
  {
    SetNeedsDraw();
    MarksChanged?.Invoke();
  }

  private static bool CanBeMarked(FileEntry entry) => entry is { IsParent: false, Kind: not FileKind.Drive };

  private bool? ScrollHorizontally(int columns)
  {
    HideHint();
    Viewport = Viewport with { X = Math.Clamp(Viewport.X + columns, 0, MaxViewPort().X) };
    return true;
  }

  private void KeepHorizontalPosition(Action action) => KeepHorizontalPosition(() =>
  {
    action();
    return true;
  });

  /// <summary>
  /// The base class makes the selected cell visible, not only its row. This scrolls to the first column.
  /// </summary>
  private bool KeepHorizontalPosition(Func<bool> action)
  {
    var x = Viewport.X;
    var result = action();
    if (Viewport.X != x)
      Viewport = Viewport with { X = Math.Clamp(x, 0, MaxViewPort().X) };
    return result;
  }

  /// <param name="position">Position in the viewport</param>
  /// <param name="row">The row of the entry</param>
  /// <param name="column">The column at the position</param>
  /// <returns>The entry, or null if there is none or the position is in the header</returns>
  private FileEntry? GetEntryAt(Point position, out int row, out int column)
  {
    var cell = ScreenToCell(position, out var header);
    (row, column) = (cell?.Y ?? -1, cell?.X ?? -1);
    return header is null && IsRow(row) ? Items[row] : null;
  }

  private void UpdateHint(Point position, Point screenPosition)
  {
    var entry = GetEntryAt(position, out _, out var column);
    if (entry is null || column != ModifiedColumn || !CanBeMarked(entry))
    {
      HideHint();
      return;
    }

    // Do not close a menu
    if (this.App?.Popovers is not { } popovers || (popovers.GetActivePopover() is { } active && active != _hint)) return;
    if (entry == _hintEntry && _hint is { Visible: true }) return;

    HideHint();
    _hintEntry = entry;
    var details = _details.GetValueOrDefault(entry.Name);
    ShowHint(GetHintLines(entry, details, isLoading: details is null), screenPosition);
    if (details is null)
      _ = LoadDetailsAsync(entry, screenPosition);
  }

  /// <summary>
  /// Reads the details that are missing in the hint and shows it again
  /// </summary>
  private async Task LoadDetailsAsync(FileEntry entry, Point screenPosition)
  {
    if (Files is not { } files) return;

    using var cts = new CancellationTokenSource();
    _hintCts = cts;
    FileDetails? details = null;
    try
    {
      // Do not execute a command for each row the mouse is moved over
      await Task.Delay(200, cts.Token);
      details = await files.GetDetailsAsync(entry, cts.Token);
    }
    catch (Exception) when (cts.IsCancellationRequested)
    {
      return;
    }
    catch (Exception)
    {
      // The hint is shown without them. The executor has logged the error.
    }
    finally
    {
      if (_hintCts == cts)
        _hintCts = null;
    }

    if (cts.IsCancellationRequested || _hintEntry != entry || _hint is not { Visible: true }) return;

    if (details is not null)
      _details[entry.Name] = details;
    _hint.Visible = false;
    ShowHint(GetHintLines(entry, details, isLoading: false), screenPosition);
  }

  private void ShowHint(List<string> lines, Point screenPosition)
  {
    // It must not take the focus from the table
    if (_hint is null)
    {
      _hint = new ToolTipHost<Label> { App = this.App, CanFocus = false };
      _hint.App!.Mouse.MouseEvent += OnMouseEventOverHint;
    }

    _hint.SetContent(() =>
    {
      var label = new Label
      {
        HotKeySpecifier = TuiHelper.NoHotKey,
        BorderStyle = LineStyle.Single,
        Text = string.Join('\n', lines),
        Width = lines.Max(l => l.GetColumns()) + 2,
        Height = lines.Count + 2
      };
      label.Border.Settings &= ~BorderSettings.Title; // a label uses its text as title
      return label;
    });
    // Below the row, or above it if there is not enough space
    _hint.MakeVisible(anchor: new Rectangle(screenPosition, new Size(1, 1)));
  }

  /// <summary>
  /// The hint covers the following rows and gets their mouse events. Moving the mouse down must show the next hint.
  /// </summary>
  private void OnMouseEventOverHint(object? sender, Mouse mouse)
  {
    if (_hint is not { Visible: true, ContentView: { } content } || !content.FrameToScreen().Contains(mouse.ScreenPosition)) return;

    var position = ScreenToViewport(mouse.ScreenPosition);
    if (mouse.Flags != MouseFlags.PositionReport || !new Rectangle(Point.Empty, Viewport.Size).Contains(position))
    {
      HideHint();
      return;
    }

    UpdateHint(position, mouse.ScreenPosition);
    mouse.Handled = true; // the content of the hint may have been replaced
  }

  private void HideHint()
  {
    _hintEntry = null;
    _hintCts?.Cancel();
    if (_hint is { Visible: true })
      _hint.Visible = false;
  }

  private static List<string> GetHintLines(FileEntry entry, FileDetails? details, bool isLoading)
  {
    var lines = new List<string>();
    Add("Name", entry.Name);
    Add("Target", entry.LinkTarget);
    if (entry.Kind == FileKind.File)
      Add("Size", $"{new ByteSize(entry.Size)} ({entry.Size.ToString("N0", CultureInfo.InvariantCulture)} bytes)");
    Add("Modified", Format(entry.Modified));
    Add("Accessed", Format(entry.Accessed));
    Add("Created", Format(entry.Created ?? details?.Created) ?? (isLoading ? "..." : null));
    Add("Owner", details?.Owner ?? (isLoading ? "..." : null));
    Add("Group", details?.Group);
    if (entry.Mode is { } mode)
      Add("Permissions", $"{FileModeText.ToFourDigits(mode)} ({FileModeText.ToSymbolic(mode)})");
    return lines;

    void Add(string name, string? value)
    {
      if (value is not null)
        lines.Add($"{name + ":",-13}{Shorten(value.ReplaceLineEndings(" "))}");
    }

    static string? Format(DateTime? date) => date?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    static string Shorten(string text) => text.Length <= 60 ? text : $"{text[..59]}…";
  }

  private static string GetNameText(FileEntry entry, bool isMarked) =>
    $"{FileIcons.Get(entry)}{(isMarked ? '*' : ' ')}{entry.Name}{(entry.LinkTarget is { } target ? $" -> {target}" : "")}";

  /// <summary>
  /// Adapts the title to the width
  /// </summary>
  private void UpdateTitle()
  {
    var suffix = _isElevated ? " (sudo)" : "";
    var path = Folder is "" ? "Drives" : Folder ?? "(not available)";
    var prefix = Source is null ? "" : $"{Source.System.DisplayText}: ";
    // The end of a path is more important than its start
    var available = Math.Max(10, Frame.Width - 8 - prefix.Length - suffix.Length);
    if (path.Length > available)
      path = $"…{path[^(available - 1)..]}";
    Title = prefix + path + suffix;
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      _hintCts?.Cancel();
      if (_hint is { } hint)
      {
        _hint = null;
        if (hint.App is { } app)
        {
          app.Mouse.MouseEvent -= OnMouseEventOverHint;
          app.Popovers?.DeRegister(hint);
        }

        hint.Dispose();
      }

      Files?.Dispose();
    }

    base.Dispose(disposing);
  }
}
