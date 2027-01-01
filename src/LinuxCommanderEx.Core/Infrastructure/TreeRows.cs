namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A visible row of a tree
/// </summary>
/// <param name="Item">The item that is shown</param>
/// <param name="Key">Identifies the row: the keys of all items from the root to this one, as an item may have several parents</param>
/// <param name="ParentKey">The key of the parent row, or null for a root</param>
/// <param name="Depth">0 for a root</param>
/// <param name="Prefix">The lines and the marker in front of the text</param>
/// <param name="CanExpand">Whether the item has children</param>
/// <param name="IsExpanded">Whether the children are shown</param>
public record TreeRow<T>(T Item, string Key, string? ParentKey, int Depth, string Prefix, bool CanExpand, bool IsExpanded)
{
  /// <summary>Position of the marker for expanding and collapsing in the <see cref="Prefix"/></summary>
  public int MarkerOffset => Depth * TreeRows<T>.IndentWidth;
}

/// <summary>
/// Converts a tree to the list of its visible rows. All items are expanded at first, except for those that already
/// occur at another place. What the user has expanded or collapsed is kept when the items are replaced.
/// </summary>
/// <param name="getKey">Returns the text that identifies an item</param>
/// <param name="getChildren">Returns the children of an item. Only called if the item is expanded.</param>
/// <param name="canExpand">Whether an item has children</param>
public class TreeRows<T>(Func<T, string> getKey, Func<T, IEnumerable<T>> getChildren, Func<T, bool> canExpand)
{
  internal const int IndentWidth = 2;
  private const char KeySeparator = '\n';

  private readonly Dictionary<string, bool> _changedRows = new();
  private readonly Dictionary<string, string> _firstRows = new();
  private IReadOnlyList<T> _roots = [];
  private bool? _isAllExpanded;

  public void SetRoots(IReadOnlyList<T> roots)
  {
    _roots = roots;
    _firstRows.Clear();
    GetRows(); // finds the first rows in the original order, so that they do not depend on the sorting
  }

  /// <param name="getValue">Returns the value to sort by; null for the original order. Only items with the same parent are sorted.</param>
  /// <param name="isDescending">Whether to sort in descending order</param>
  /// <returns>The visible rows from top to bottom</returns>
  public IReadOnlyList<TreeRow<T>> GetRows(Func<T, object>? getValue = null, bool isDescending = false)
  {
    var rows = new List<TreeRow<T>>();
    AddRows(_roots, null, string.Empty);
    return rows;

    void AddRows(IEnumerable<T> items, TreeRow<T>? parent, string indent)
    {
      var sorted = Sort(items, getValue, isDescending);
      for (var i = 0; i < sorted.Count; i++)
      {
        var item = sorted[i];
        var isLast = i == sorted.Count - 1;
        var key = parent is null ? getKey(item) : parent.Key + KeySeparator + getKey(item);
        var hasChildren = canExpand(item);
        var isExpanded = hasChildren && IsExpanded(item, key);
        var branch = parent is null ? string.Empty : isLast ? "└─" : "├─";
        var marker = isExpanded ? "▾ " : hasChildren ? "▸ " : parent is null ? "  " : "─ ";

        var row = new TreeRow<T>(item, key, parent?.Key, parent is null ? 0 : parent.Depth + 1, indent + branch + marker, hasChildren, isExpanded);
        rows.Add(row);
        if (isExpanded)
          AddRows(getChildren(item), row, parent is null ? string.Empty : indent + (isLast ? "  " : "│ "));
      }
    }
  }

  public void SetExpanded(string rowKey, bool isExpanded) => _changedRows[rowKey] = isExpanded;

  /// <summary>
  /// Expands or collapses all items, also those that occur several times
  /// </summary>
  public void SetAllExpanded(bool isExpanded)
  {
    _isAllExpanded = isExpanded;
    _changedRows.Clear();
  }

  private bool IsExpanded(T item, string rowKey)
  {
    var itemKey = getKey(item);
    _firstRows.TryAdd(itemKey, rowKey);
    return _changedRows.TryGetValue(rowKey, out var isExpanded) ? isExpanded : _isAllExpanded ?? _firstRows[itemKey] == rowKey;
  }

  private static List<T> Sort(IEnumerable<T> items, Func<T, object>? getValue, bool isDescending) =>
    getValue is null ? items.ToList()
    : isDescending ? items.OrderByDescending(getValue, CellValueComparer.Instance).ToList()
    : items.OrderBy(getValue, CellValueComparer.Instance).ToList();
}
