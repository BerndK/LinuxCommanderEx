using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// A size for a narrow table cell: shown in a short form, but sorted by its exact value
/// </summary>
public readonly record struct CompactByteSize(long Bytes) : IComparable
{
  public int CompareTo(object? obj) => obj is CompactByteSize other ? Bytes.CompareTo(other.Bytes) : 1;

  public override string ToString() => CompactText.FormatSize(Bytes);
}

/// <summary>
/// A date for a narrow table cell: shown in a short form, but sorted by its exact value
/// </summary>
public readonly record struct CompactDate(DateTime Date) : IComparable
{
  public int CompareTo(object? obj) => obj is CompactDate other ? Date.CompareTo(other.Date) : 1;

  public override string ToString() => CompactText.FormatDate(Date, DateTime.Now);
}

/// <summary>
/// A text for a table cell that is sorted by another one, e.g. without the icon in front of it
/// </summary>
public readonly record struct SortableText(string Text, string SortKey) : IComparable
{
  public int CompareTo(object? obj) => obj is SortableText other ? CellValueComparer.Instance.Compare(SortKey, other.SortKey) : 1;

  public override string ToString() => Text;
}
