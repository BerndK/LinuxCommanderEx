using System.Globalization;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Short forms of values for narrow table columns
/// </summary>
public static class CompactText
{
  /// <summary>Maximum length of <see cref="FormatSize"/> for sizes below 1024 TB</summary>
  public const int SizeLength = 8;

  /// <summary>Length of <see cref="FormatDate"/></summary>
  public const int DateLength = 12;

  private const string Units = "BKMGTPE";

  /// <summary>
  /// Returns a size with at most one decimal place and one letter for the unit, e.g. "10 B", "100.1 K" or "1.2 M"
  /// </summary>
  public static string FormatSize(long bytes)
  {
    double value = bytes;
    var unit = 0;
    // The rounded value counts: 1023.99 K is shown as 1 M, not as 1024 K
    while (Math.Round(value, 1) >= 1024 && unit < Units.Length - 1)
    {
      value /= 1024;
      unit++;
    }

    return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(value, 1):0.#} {Units[unit]}");
  }

  /// <summary>
  /// Returns a date like ls: with the time if it is less than a year ago, e.g. "Sep  1 12:20" or "Jan 11  1:20",
  /// otherwise with the year, e.g. "Sep  1  2023". Dates in the future also get the year, as they are unexpected.
  /// </summary>
  public static string FormatDate(DateTime date, DateTime now)
  {
    // The clocks of two systems may differ a bit
    var isRecent = date > now.AddYears(-1) && date < now.AddDays(1);
    return isRecent
      ? string.Create(CultureInfo.InvariantCulture, $"{date:MMM} {date.Day,2} {date.Hour,2}:{date:mm}")
      : string.Create(CultureInfo.InvariantCulture, $"{date:MMM} {date.Day,2}  {date:yyyy}");
  }
}
