namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A line that was added or removed
/// </summary>
/// <param name="IsAdded">Whether the line is only in the new text, otherwise it is only in the old text</param>
/// <param name="LineNumber">Number in the text that contains the line, starting at 1</param>
/// <param name="Text">The line</param>
public record ChangedLine(bool IsAdded, int LineNumber, string Text)
{
  public override string ToString() => $"{(IsAdded ? '+' : '-')} {LineNumber,4}  {Text}";
}

/// <summary>
/// Compares two texts by line
/// </summary>
public static class LineDiff
{
  /// <summary>
  /// Returns the changed lines in the order of the text; removed lines come before the lines that replace them
  /// </summary>
  public static IReadOnlyList<ChangedLine> Compare(string oldText, string newText)
  {
    var a = SplitLines(oldText);
    var b = SplitLines(newText);

    var start = 0;
    while (start < a.Length && start < b.Length && a[start] == b[start])
      start++;
    int endA = a.Length, endB = b.Length;
    while (endA > start && endB > start && a[endA - 1] == b[endB - 1])
      (endA, endB) = (endA - 1, endB - 1);

    // Length of the longest common subsequence of the remaining lines behind each position
    var common = new int[endA - start + 1, endB - start + 1];
    for (var i = endA - 1; i >= start; i--)
    for (var j = endB - 1; j >= start; j--)
      common[i - start, j - start] = a[i] == b[j]
        ? common[i - start + 1, j - start + 1] + 1
        : Math.Max(common[i - start + 1, j - start], common[i - start, j - start + 1]);

    var changes = new List<ChangedLine>();
    int x = start, y = start;
    while (x < endA || y < endB)
    {
      if (x < endA && y < endB && a[x] == b[y])
        (x, y) = (x + 1, y + 1);
      else if (x < endA && (y == endB || common[x - start + 1, y - start] >= common[x - start, y - start + 1]))
        changes.Add(new ChangedLine(false, x + 1, a[x++]));
      else
        changes.Add(new ChangedLine(true, y + 1, b[y++]));
    }

    return changes;
  }

  private static string[] SplitLines(string text)
  {
    var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
    return lines[^1].Length == 0 ? lines[..^1] : lines;
  }
}
