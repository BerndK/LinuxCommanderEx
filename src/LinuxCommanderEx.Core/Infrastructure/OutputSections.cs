using System.Text;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Separates the output of a script that reads several things at once, to save round trips. Each section starts with
/// a marker line, which the script prints with <see cref="Start"/>.
/// </summary>
internal static partial class OutputSections
{
  [GeneratedRegex(@"^@@(?<name>[a-z0-9]+)\r?\z")]
  private static partial Regex MarkerRegex();

  /// <summary>
  /// Returns the command that starts a section
  /// </summary>
  /// <param name="name">Lower-case letters and digits</param>
  public static string Start(string name) => $"printf '\\n@@{name}\\n'";

  /// <summary>
  /// Returns the content of each section. Sections that are missing in the output are empty.
  /// </summary>
  public static ILookup<string, string> Parse(string output)
  {
    var sections = new List<(string Name, StringBuilder Content)>();
    foreach (var line in output.Split('\n'))
    {
      if (MarkerRegex().Match(line) is { Success: true } match)
        sections.Add((match.Groups["name"].Value, new StringBuilder()));
      else if (sections.Count > 0)
        sections[^1].Content.Append(line.TrimEnd('\r')).Append('\n');
    }

    return sections.ToLookup(s => s.Name, s => s.Content.ToString().Trim('\n'));
  }

  public static string Get(this ILookup<string, string> sections, string name) => sections[name].FirstOrDefault() ?? string.Empty;

  /// <summary>
  /// Returns the lines without those that are empty
  /// </summary>
  public static string[] SplitLines(string output) =>
    output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
