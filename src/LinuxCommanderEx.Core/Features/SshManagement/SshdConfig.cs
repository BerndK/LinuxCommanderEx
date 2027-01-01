using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// A line with a setting
/// </summary>
/// <param name="File">Path of the file</param>
/// <param name="LineIndex">Index of the line in the file</param>
/// <param name="Keyword">Name of the setting</param>
/// <param name="Value">Value without a comment</param>
/// <param name="Match">The condition of the Match block that contains the line, or null for a general setting</param>
public record SshdConfigLine(string File, int LineIndex, string Keyword, string Value, string? Match);

/// <summary>
/// The content of sshd_config and all files it includes. For most settings, sshd uses the first line it finds.
/// </summary>
public partial class SshdConfig
{
  public const string MainPath = "/etc/ssh/sshd_config";

  // sshd adds up all lines of these settings
  private static readonly HashSet<string> ListKeywords = new(StringComparer.OrdinalIgnoreCase)
    {"AllowUsers", "DenyUsers", "AllowGroups", "DenyGroups", "AcceptEnv"};

  private static readonly HashSet<string> MultiLineKeywords = new(StringComparer.OrdinalIgnoreCase)
    {"Port", "ListenAddress", "HostKey"};

  [GeneratedRegex(@"^\s*(?<keyword>[A-Za-z0-9]+)(?:\s*=\s*|\s+)(?<value>.*?)\s*$")]
  private static partial Regex LineRegex();

  // The # must be outside of quotes and behind a space
  [GeneratedRegex("^(?<value>(?:[^\"#]|\"[^\"]*\"|(?<=\\S)#)*)")]
  private static partial Regex ValueRegex();

  private readonly IReadOnlyDictionary<string, string> _files;

  /// <param name="files">The contents by path. The key of an include is its pattern, see <paramref name="includes"/>.</param>
  /// <param name="includes">The existing files by include pattern, in the order in which sshd reads them</param>
  public SshdConfig(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, IReadOnlyList<string>> includes)
  {
    _files = files;
    Includes = includes;
    Lines = Flatten(MainPath, null, 0).ToList();
  }

  /// <summary>
  /// All settings in the order in which sshd reads them
  /// </summary>
  public IReadOnlyList<SshdConfigLine> Lines { get; }

  public IReadOnlyDictionary<string, IReadOnlyList<string>> Includes { get; }

  public bool HasMatchBlocks => Lines.Any(l => l.Match is not null);

  /// <summary>
  /// Returns the patterns of the include lines in the text of a file
  /// </summary>
  public static IEnumerable<string> GetIncludePatterns(string content) =>
    content.Split('\n')
      .Select(ParseLine)
      .Where(l => l.Keyword.Equals("Include", StringComparison.OrdinalIgnoreCase))
      .SelectMany(l => SplitPatterns(l.Value));

  /// <summary>
  /// Returns the general settings with this name
  /// </summary>
  public IReadOnlyList<SshdConfigLine> Find(string keyword) =>
    Lines.Where(l => l.Match is null && l.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

  /// <summary>
  /// Changes settings where they are defined. Settings that are not defined yet are added to the main file.
  /// Match blocks are not changed.
  /// </summary>
  /// <param name="values">The new values by keyword; an empty value removes the setting, so that the default applies</param>
  /// <returns>The changed files</returns>
  public IReadOnlyList<FileChange> CreateChanges(IReadOnlyDictionary<string, string> values)
  {
    var contents = _files.ToDictionary(f => f.Key, f => f.Value.Split('\n').Select(l => (string?)l).ToList());
    var added = new List<string>();

    foreach (var (keyword, value) in values)
    {
      if (value.Any(char.IsControl))
        throw new ArgumentException($"{keyword}: the value must not contain control characters.");

      var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
      var newLines = words.Length == 0 ? []
        : MultiLineKeywords.Contains(keyword) ? words.Select(w => $"{keyword} {w}").ToArray()
        : new[] {$"{keyword} {value.Trim()}"};

      var definitions = Find(keyword);
      if (definitions.Count == 0)
      {
        added.AddRange(newLines);
        continue;
      }

      // Without the first line, the next one would become effective. It only has to be removed to restore the default
      // or if sshd adds up the lines.
      var isRemovingAll = newLines.Length == 0 || ListKeywords.Contains(keyword) || MultiLineKeywords.Contains(keyword);
      foreach (var definition in isRemovingAll ? definitions : definitions.Take(1))
        contents[definition.File][definition.LineIndex] = null;
      if (newLines.Length > 0)
        contents[definitions[0].File][definitions[0].LineIndex] = string.Join('\n', newLines);
    }

    if (added.Count > 0)
      AddToMainFile(contents[MainPath], added);

    return contents
      .Select(c => new FileChange(c.Key, _files[c.Key], string.Join('\n', c.Value.Where(l => l is not null))))
      .Where(c => c.HasChanges)
      .ToList();
  }

  private void AddToMainFile(List<string?> lines, List<string> added)
  {
    var firstMatch = lines.FindIndex(l => l is not null && IsKeyword(l, "Match"));
    foreach (var line in added)
    {
      // Prefer the place of the commented default value
      var keyword = line.Split(' ')[0];
      var comment = lines.FindIndex(l => l is not null && Regex.IsMatch(l, $@"^#\s?{keyword}\s", RegexOptions.IgnoreCase));
      if (comment >= 0 && (firstMatch < 0 || comment < firstMatch))
      {
        lines[comment] += $"\n{line}";
        continue;
      }

      if (firstMatch >= 0)
      {
        lines[firstMatch] = $"{line}\n{lines[firstMatch]}";
        continue;
      }

      if (lines is [.., ""])
        lines.Insert(lines.Count - 1, line);
      else
        lines.AddRange([line, ""]);
    }
  }

  private IEnumerable<SshdConfigLine> Flatten(string path, string? match, int depth)
  {
    // The same limit as in sshd
    if (depth > 16 || !_files.TryGetValue(path, out var content)) yield break;

    var lines = content.Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
      var (keyword, value) = ParseLine(lines[i]);
      if (keyword.Length == 0) continue;

      if (keyword.Equals("Match", StringComparison.OrdinalIgnoreCase))
      {
        // "Match all" ends the previous block, but only general lines in front of it can be changed safely
        match = value;
        continue;
      }

      if (keyword.Equals("Include", StringComparison.OrdinalIgnoreCase))
      {
        // A Match block of an included file ends with this file
        foreach (var file in SplitPatterns(value).SelectMany(p => Includes.GetValueOrDefault(p, [])))
        foreach (var line in Flatten(file, match, depth + 1))
          yield return line;
        continue;
      }

      yield return new SshdConfigLine(path, i, keyword, value, match);
    }
  }

  private static bool IsKeyword(string line, string keyword) =>
    ParseLine(line).Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase);

  private static (string Keyword, string Value) ParseLine(string line)
  {
    var match = LineRegex().Match(line);
    return match.Success
      ? (match.Groups["keyword"].Value, ValueRegex().Match(match.Groups["value"].Value).Groups["value"].Value.Trim())
      : (string.Empty, string.Empty);
  }

  private static IEnumerable<string> SplitPatterns(string value) =>
    value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
      .Select(p => p.Trim('"'))
      .Select(p => p.StartsWith('/') ? p : $"/etc/ssh/{p}");
}
