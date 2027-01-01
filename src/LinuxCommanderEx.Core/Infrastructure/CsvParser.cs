using System.Text;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Parses comma-separated values with a header line
/// </summary>
public static class CsvParser
{
  /// <summary>
  /// Returns the values of each row by column name. Quoted values may contain commas, line breaks and doubled quotes.
  /// </summary>
  public static List<Dictionary<string, string>> Parse(string text)
  {
    var rows = ParseRows(text).ToList();
    if (rows.Count == 0)
      return [];

    var header = rows[0];
    return rows.Skip(1)
      .Select(row => header.Zip(row).ToDictionary(cell => cell.First, cell => cell.Second))
      .ToList();
  }

  private static IEnumerable<List<string>> ParseRows(string text)
  {
    var row = new List<string>();
    var value = new StringBuilder();
    var isQuoted = false;

    for (var i = 0; i < text.Length; i++)
    {
      var c = text[i];
      if (isQuoted)
      {
        if (c != '"')
          value.Append(c);
        else if (i + 1 < text.Length && text[i + 1] == '"')
          value.Append(text[++i]);
        else
          isQuoted = false;
      }
      else if (c == '"')
      {
        isQuoted = true;
      }
      else if (c == ',')
      {
        CompleteValue();
      }
      else if (c == '\n')
      {
        if (CompleteRow() is { } completed)
          yield return completed;
      }
      else if (c != '\r')
      {
        value.Append(c);
      }
    }

    if (CompleteRow() is { } last)
      yield return last;

    void CompleteValue()
    {
      row.Add(value.ToString());
      value.Clear();
    }

    List<string>? CompleteRow()
    {
      if (row.Count == 0 && value.Length == 0)
        return null; // empty line

      CompleteValue();
      var completed = row;
      row = [];
      return completed;
    }
  }
}
