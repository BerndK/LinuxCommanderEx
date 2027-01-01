using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.Input;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Table that shows a tree in its first column. Right and Left expand and collapse the selected item, also a click
/// on its marker. Sorting keeps the structure: only items with the same parent are sorted.
/// Set the items with <see cref="SetRoots"/>.
/// </summary>
public class TreeTable<T> : ListTable<TreeRow<T>> where T : class
{
  private readonly Dictionary<string, Func<T, object>> _getValues;
  private readonly TreeRows<T> _rows;

  /// <param name="title">Title of the border</param>
  /// <param name="getKey">Returns the text that identifies an item</param>
  /// <param name="getChildren">Returns the children of an item. Only called if the item is expanded.</param>
  /// <param name="canExpand">Whether an item has children</param>
  /// <param name="columns">The column names and their content. The first column contains the tree.</param>
  public TreeTable(string title, Func<T, string> getKey, Func<T, IEnumerable<T>> getChildren, Func<T, bool> canExpand,
    Dictionary<string, Func<T, object>> columns) : base(title, row => row.Key, CreateColumns(columns))
  {
    _getValues = columns;
    _rows = new TreeRows<T>(getKey, getChildren, canExpand);
  }

  /// <summary>
  /// Replaces the items. Selected and expanded items stay as they are.
  /// </summary>
  public void SetRoots(IReadOnlyList<T> roots)
  {
    _rows.SetRoots(roots);
    SetItems(_rows.GetRows());
  }

  public void ToggleSelected()
  {
    if (SelectedItem is { CanExpand: true } row)
      SetExpanded(row, !row.IsExpanded);
  }

  public void ExpandAll() => SetAllExpanded(true);

  public void CollapseAll() => SetAllExpanded(false);

  /// <inheritdoc />
  protected override bool OnKeyDown(Key key)
  {
    if (SelectedItem is { } row)
    {
      if (key == Key.CursorRight)
      {
        if (row is { CanExpand: true, IsExpanded: false })
          SetExpanded(row, true);
        return true;
      }

      if (key == Key.CursorLeft)
      {
        if (row.IsExpanded)
          SetExpanded(row, false);
        else if (row.ParentKey is { } parentKey)
          ShowRows(parentKey);
        return true;
      }
    }

    return base.OnKeyDown(key);
  }

  /// <inheritdoc />
  protected override bool OnActivating(CommandEventArgs args) => TryToggleByMarker(args) || base.OnActivating(args);

  /// <inheritdoc />
  protected override bool OnAccepting(CommandEventArgs args) => TryToggleByMarker(args) || base.OnAccepting(args);

  /// <inheritdoc />
  protected override IReadOnlyList<TreeRow<T>> Sort(IReadOnlyList<TreeRow<T>> items, string? column, bool isDescending) =>
    _rows.GetRows(column is null ? null : _getValues[column], isDescending);

  private bool TryToggleByMarker(CommandEventArgs args)
  {
    if (GetClickPosition(args) is not { } position
        || ScreenToCell(position, out _, out var offset) is not { X: 0 } cell
        || cell.Y < 0 || cell.Y >= Items.Count) return false;

    var row = Items[cell.Y];
    if (!row.CanExpand || offset != row.MarkerOffset) return false;

    SetFocus();
    _rows.SetExpanded(row.Key, !row.IsExpanded);
    ShowRows(row.Key);
    return true;
  }

  private void SetExpanded(TreeRow<T> row, bool isExpanded)
  {
    _rows.SetExpanded(row.Key, isExpanded);
    ShowRows(row.Key);
  }

  private void SetAllExpanded(bool isExpanded)
  {
    // The selected row may disappear, but not its root
    var row = SelectedItem;
    while (!isExpanded && row?.ParentKey is { } parentKey)
      row = Items.First(r => r.Key == parentKey);

    _rows.SetAllExpanded(isExpanded);
    ShowRows(row?.Key);
  }

  private void ShowRows(string? keyToSelect)
  {
    var oldKey = SelectedItem?.Key;
    SetItems(Items, keyToSelect);
    if (SelectedItem?.Key != oldKey)
      OnSelectedItemChanged();
  }

  private static Dictionary<string, Func<TreeRow<T>, object>> CreateColumns(Dictionary<string, Func<T, object>> columns)
  {
    var tree = columns.Keys.First();
    return columns.ToDictionary(c => c.Key, c => c.Key == tree
      ? (Func<TreeRow<T>, object>)(row => row.Prefix + c.Value(row.Item))
      : row => c.Value(row.Item));
  }
}
