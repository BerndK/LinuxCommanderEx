using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Features.MountManagement;

/// <summary>
/// Reads and changes the entries in the text of /etc/fstab. All other lines are kept as they are.
/// </summary>
public static partial class FstabEditor
{
  [GeneratedRegex(@"\S+")]
  private static partial Regex FieldRegex();

  [GeneratedRegex(@"\\([01][0-7]{2})")]
  private static partial Regex EscapeRegex();

  /// <summary>
  /// Finds all entries, including swap
  /// </summary>
  public static List<FstabEntry> Parse(string content)
  {
    var entries = new List<FstabEntry>();
    var lines = content.Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
      var fields = GetFields(lines[i]).Select(m => Decode(m.Value)).ToList();
      if (fields.Count < 3) continue;

      entries.Add(new FstabEntry(
        new MountData(fields[0], NormalizeTarget(fields[1]), fields[2], fields.ElementAtOrDefault(3) ?? "defaults",
          ParseNumber(fields.ElementAtOrDefault(4)), ParseNumber(fields.ElementAtOrDefault(5))),
        i, lines[i]));
    }

    return entries;
  }

  /// <summary>
  /// Appends an entry
  /// </summary>
  public static string Add(string content, MountData data)
  {
    Validate(data);
    if (content.Length > 0 && !content.EndsWith('\n'))
      content += "\n";
    return $"{content}{string.Join('\t', GetValues(data))}\n";
  }

  /// <summary>
  /// Changes an entry. The spaces between the fields and a comment behind them are kept.
  /// </summary>
  public static string Update(string content, FstabEntry entry, MountData data)
  {
    Validate(data);
    var lines = GetUnchangedLines(content, entry);
    var line = entry.RawLine;
    var fields = GetFields(line);
    var values = GetValues(data);

    // Append the missing fields, then replace the others from the end, so that their positions stay valid
    if (fields.Count < values.Length)
    {
      var end = fields[^1].Index + fields[^1].Length;
      line = line.Insert(end, string.Concat(values.Skip(fields.Count).Select(v => $"\t{v}")));
    }

    for (var i = Math.Min(fields.Count, values.Length) - 1; i >= 0; i--)
      line = line.Remove(fields[i].Index, fields[i].Length).Insert(fields[i].Index, values[i]);

    lines[entry.LineIndex] = line;
    return string.Join('\n', lines);
  }

  /// <summary>
  /// Removes an entry
  /// </summary>
  public static string Delete(string content, FstabEntry entry)
  {
    var lines = GetUnchangedLines(content, entry);
    lines.RemoveAt(entry.LineIndex);
    return string.Join('\n', lines);
  }

  /// <summary>
  /// Checks the data of a mount
  /// </summary>
  /// <exception cref="ArgumentException">The data cannot be used</exception>
  public static void Validate(MountData data)
  {
    if (data.Source.Length == 0 || data.Source.StartsWith('#') || data.Source.StartsWith('-'))
      throw new ArgumentException("Enter a valid source.");
    if (Infrastructure.FolderService.ValidatePath(data.Target) is { } error)
      throw new ArgumentException($"Target: {error}");
    if (data.FsType.Length == 0 || data.FsType.Any(char.IsWhiteSpace) || data.FsType.StartsWith('-'))
      throw new ArgumentException("Enter a valid filesystem type, or 'auto'.");
    if (data.Source.Any(char.IsControl) || data.Options.Any(char.IsControl))
      throw new ArgumentException("Source and options must not contain control characters.");
  }

  private static List<Match> GetFields(string line)
  {
    if (line.TrimStart().StartsWith('#')) return [];

    // Everything behind the sixth field, or a # that starts a field behind the third one, is a comment
    return FieldRegex().Matches(line)
      .TakeWhile((field, index) => index < 6 && !(index > 2 && field.Value.StartsWith('#')))
      .ToList();
  }

  private static string[] GetValues(MountData data) =>
  [
    Encode(data.Source), Encode(data.Target), Encode(data.FsType),
    Encode(data.Options.Length > 0 ? data.Options : "defaults"),
    data.Dump.ToString(CultureInfo.InvariantCulture), data.Pass.ToString(CultureInfo.InvariantCulture)
  ];

  private static List<string> GetUnchangedLines(string content, FstabEntry entry)
  {
    var lines = content.Split('\n').ToList();
    if (entry.LineIndex >= lines.Count || lines[entry.LineIndex] != entry.RawLine)
      throw new InvalidOperationException("/etc/fstab was changed in the meantime. Refresh and try again.");
    return lines;
  }

  private static string Encode(string value)
  {
    var result = new StringBuilder();
    foreach (var c in value)
      result.Append(c is ' ' or '\t' or '\\' ? $"\\{Convert.ToString(c, 8).PadLeft(3, '0')}" : c.ToString());
    return result.ToString();
  }

  private static string Decode(string value) =>
    EscapeRegex().Replace(value, m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());

  private static string NormalizeTarget(string target) => target.Length > 1 ? target.TrimEnd('/') : target;

  private static int ParseNumber(string? text) =>
    int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
}
