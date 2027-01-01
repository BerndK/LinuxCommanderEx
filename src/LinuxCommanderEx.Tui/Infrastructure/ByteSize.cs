namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// A size for a table cell: shown in a readable form, but sorted by its exact value
/// </summary>
public readonly record struct ByteSize(long Bytes) : IComparable
{
  public int CompareTo(object? obj) => obj is ByteSize other ? Bytes.CompareTo(other.Bytes) : 1;

  public override string ToString() => TuiHelper.FormatBytes(Bytes);
}
