using System.Globalization;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Compares the values of a table column in the order a user expects: numbers by value, sizes such as "1.50GiB"
/// by bytes, and texts without regard to case, with the numbers in them compared by value ("sda2" before "sda10").
/// Empty values come first, sizes come before other texts.
/// </summary>
public sealed partial class CellValueComparer : IComparer<object?>
{
  public static CellValueComparer Instance { get; } = new();

  private const string UnitPrefixes = "KMGTPE";

  public int Compare(object? x, object? y)
  {
    if (x is not (null or string) && x is IComparable comparable && x.GetType() == y?.GetType())
      return comparable.CompareTo(y);

    var left = x?.ToString()?.Trim() ?? string.Empty;
    var right = y?.ToString()?.Trim() ?? string.Empty;
    if (left.Length == 0 || right.Length == 0)
      return left.Length.CompareTo(right.Length);

    return (ParseSize(left), ParseSize(right)) switch
    {
      ({ } leftSize, { } rightSize) => leftSize.CompareTo(rightSize),
      (not null, null) => -1,
      (null, not null) => 1,
      _ => CompareText(left, right),
    };
  }

  private static double? ParseSize(string text)
  {
    var match = SizeRegex().Match(text);
    if (!match.Success) return null;

    var number = double.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture);
    var prefix = match.Groups["prefix"].Value;
    var exponent = prefix.Length == 0 ? 0 : UnitPrefixes.IndexOf(char.ToUpperInvariant(prefix[0])) + 1;
    return number * Math.Pow(match.Groups["binary"].Success ? 1024 : 1000, exponent);
  }

  private static int CompareText(string left, string right)
  {
    int i = 0, j = 0;
    while (i < left.Length && j < right.Length)
    {
      int result;
      if (char.IsAsciiDigit(left[i]) && char.IsAsciiDigit(right[j]))
      {
        // Without leading zeros, the longer number is the larger one
        var leftNumber = ReadNumber(left, ref i);
        var rightNumber = ReadNumber(right, ref j);
        result = leftNumber.Length.CompareTo(rightNumber.Length);
        if (result == 0)
          result = leftNumber.CompareTo(rightNumber, StringComparison.Ordinal);
      }
      else
      {
        result = char.ToUpperInvariant(left[i++]).CompareTo(char.ToUpperInvariant(right[j++]));
      }

      if (result != 0) return result;
    }

    return (left.Length - i).CompareTo(right.Length - j);
  }

  private static ReadOnlySpan<char> ReadNumber(string text, ref int index)
  {
    var start = index;
    while (index < text.Length && char.IsAsciiDigit(text[index]))
      index++;
    return text.AsSpan(start, index - start).TrimStart('0');
  }

  [GeneratedRegex(@"^(?<number>\d+(\.\d+)?)\s*((?<prefix>[KMGTPE])(?<binary>i)?)?B$", RegexOptions.IgnoreCase)]
  private static partial Regex SizeRegex();
}
