using System.Drawing;
using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Table that shows one item per row. The selected item stays selected when the items are replaced or sorted.
/// A click on a column header sorts by this column: ascending, descending, and then in the original order again.
/// </summary>
public class ListTable<T> : TableView where T : class
{
  private readonly Func<T, string> _getKey;
  private readonly Dictionary<string, Func<T, object>> _columns;
  private IReadOnlyList<T> _unsortedItems = [];
  private string? _sortColumn;
  private bool _isDescending;
  private bool _isUpdating;

  /// <param name="title">Title of the border</param>
  /// <param name="getKey">Returns the text that identifies an item</param>
  /// <param name="columns">The column names and their content</param>
  public ListTable(string title, Func<T, string> getKey, Dictionary<string, Func<T, object>> columns)
  {
    _getKey = getKey;
    _columns = columns;

    Title = title;
    BorderStyle = LineStyle.Single;
    FullRowSelect = true;
    MultiSelect = false;
    ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar; // only shown if needed
    Style.ShowHorizontalHeaderOverline = false;
    // The surrounding box already has these lines, and they would end below the last row
    Style.ShowVerticalCellLineForFirstColumn = false;
    Style.ShowVerticalCellLineForLastColumn = false;
    Style.AlwaysShowHeaders = true; // to sort by them, also after scrolling
    // The base class misses the first layout, so columns of items that were set before would only be as wide as the headers
    FrameChanged += (_, _) => RefreshContentSize();
    ValueChanged += (_, _) =>
    {
      if (!_isUpdating)
        OnSelectedItemChanged();
    };
  }

  /// <summary>
  /// Raised when the user selects another row, but not when the items are replaced or sorted
  /// </summary>
  public event Action? SelectedItemChanged;

  /// <summary>
  /// The items in the displayed order
  /// </summary>
  public IReadOnlyList<T> Items { get; private set; } = [];

  public T? SelectedItem =>
    Value?.SelectedCell.Y is int row && row >= 0 && row < Items.Count ? Items[row] : null;

  /// <summary>
  /// Limits the width of a column, so that the following columns remain visible
  /// </summary>
  public ListTable<T> WithMaxWidth(string column, int width)
  {
    Style.GetOrCreateColumnStyle(_columns.Keys.ToList().IndexOf(column)).MaxWidth = width;
    return this;
  }

  /// <summary>
  /// Shows important items in another color
  /// </summary>
  public ListTable<T> WithHighlight(Func<T, bool> isImportant)
  {
    Style.RowColorGetter = args =>
    {
      if (args.RowIndex < 0 || args.RowIndex >= Items.Count || !isImportant(Items[args.RowIndex])) return null;

      var scheme = GetScheme();
      return new Scheme(scheme) { Normal = scheme.HotNormal };
    };
    return this;
  }

  /// <param name="items">The new items</param>
  /// <param name="keyToSelect">The item to select; null keeps the selected item</param>
  public void SetItems(IReadOnlyList<T> items, string? keyToSelect = null)
  {
    keyToSelect ??= SelectedItem is { } selected ? _getKey(selected) : null;
    _unsortedItems = items;
    ShowItems(item => _getKey(item) == keyToSelect);
  }

  protected void OnSelectedItemChanged() => SelectedItemChanged?.Invoke();

  /// <inheritdoc />
  protected override bool OnActivating(CommandEventArgs args) =>
    // The base class ignores clicks on the header
    TrySortByHeader(args) || base.OnActivating(args);

  /// <inheritdoc />
  protected override bool OnAccepting(CommandEventArgs args) =>
    // The second of two fast clicks arrives as a double-click
    TrySortByHeader(args) || base.OnAccepting(args);

  private bool TrySortByHeader(CommandEventArgs args)
  {
    if (GetClickPosition(args) is not { } position) return false;

    ScreenToCell(position, out var column);
    if (column is not { } index) return false;

    SortBy(_columns.Keys.ElementAt(index));
    return true;
  }

  /// <summary>
  /// Returns the position of a click or double-click, or null for any other event
  /// </summary>
  protected static Point? GetClickPosition(CommandEventArgs args)
  {
    if (args.Context?.Binding is not MouseBinding { MouseEvent: { Position: { } position } mouse }) return null;

    // Pressing and releasing the button may be reported, too
    return mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) ? position : null;
  }

  private void SortBy(string column)
  {
    if (_sortColumn != column)
      (_sortColumn, _isDescending) = (column, false);
    else if (!_isDescending)
      _isDescending = true;
    else
      (_sortColumn, _isDescending) = (null, false);

    var selected = SelectedItem;
    ShowItems(item => ReferenceEquals(item, selected));
  }

  private void ShowItems(Func<T, bool> isSelected)
  {
    var oldRow = Value?.SelectedCell.Y ?? 0;

    _isUpdating = true;
    try
    {
      Items = Sort(_unsortedItems, _sortColumn, _isDescending);
      Table = new EnumerableTableSource<T>(Items, _columns.ToDictionary(c => GetHeader(c.Key), c => c.Value));
      if (Items.Count == 0) return;

      var row = Items.ToList().FindIndex(i => isSelected(i));
      SetSelection(0, row >= 0 ? row : Math.Clamp(oldRow, 0, Items.Count - 1), false, null);
      EnsureCursorIsVisible();
    }
    finally
    {
      _isUpdating = false;
    }
  }

  /// <param name="items">The items in the original order</param>
  /// <param name="column">The column to sort by; null for the original order</param>
  /// <param name="isDescending">Whether to sort in descending order</param>
  /// <returns>The items to show</returns>
  protected virtual IReadOnlyList<T> Sort(IReadOnlyList<T> items, string? column, bool isDescending)
  {
    if (column is null) return items;

    var getValue = _columns[column];
    return isDescending
      ? items.OrderByDescending(getValue, CellValueComparer.Instance).ToList()
      : items.OrderBy(getValue, CellValueComparer.Instance).ToList();
  }

  private string GetHeader(string column) =>
    column != _sortColumn ? column : $"{column} {(_isDescending ? '▼' : '▲')}";
}
