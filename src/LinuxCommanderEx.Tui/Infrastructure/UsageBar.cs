using System.Globalization;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// A percentage for a table cell: shown as a bar, but sorted by its value
/// </summary>
public readonly record struct UsageBar(double Percent, int Width = 20) : IComparable
{
  public int CompareTo(object? obj) => obj is UsageBar other ? Percent.CompareTo(other.Percent) : 1;

  public override string ToString()
  {
    var filled = (int)Math.Round(Math.Clamp(Percent, 0, 100) / 100 * Width);
    return string.Create(CultureInfo.InvariantCulture, $"{new string('█', filled)}{new string('░', Width - filled)} {Percent,3:0}%");
  }
}

/// <summary>
/// A number with one decimal place for a table cell
/// </summary>
public readonly record struct DecimalCell(double Value) : IComparable
{
  public int CompareTo(object? obj) => obj is DecimalCell other ? Value.CompareTo(other.Value) : 1;

  public override string ToString() => Value.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>
/// A duration for a table cell
/// </summary>
public readonly record struct DurationCell(TimeSpan Value) : IComparable
{
  public int CompareTo(object? obj) => obj is DurationCell other ? Value.CompareTo(other.Value) : 1;

  public override string ToString() => Value switch
  {
    { TotalDays: >= 1 } => $"{(int)Value.TotalDays}d {Value.Hours}h",
    { TotalHours: >= 1 } => $"{Value.Hours}h {Value.Minutes}m",
    _ => $"{Value.Minutes}m {Value.Seconds}s"
  };
}
