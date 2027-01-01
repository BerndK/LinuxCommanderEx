using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Features.EnvironmentVariables;

/// <summary>
/// Reads and changes the variable definitions in the text of an environment file. All other lines are kept as they are.
/// </summary>
public static partial class EnvironmentFileEditor
{
  [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z")]
  private static partial Regex NameRegex();

  [GeneratedRegex(@"^(?<prefix>\s*(?:export )?)(?<name>[A-Za-z_][A-Za-z0-9_]*)=(?<rest>.*)$")]
  private static partial Regex PamLineRegex();

  [GeneratedRegex(@"^(?<prefix>\s*export\s+)(?<name>[A-Za-z_][A-Za-z0-9_]*)=(?<rest>.*)$")]
  private static partial Regex ShellLineRegex();

  /// <summary>
  /// Checks a variable name and value
  /// </summary>
  /// <exception cref="ArgumentException">The name or value cannot be stored in the file</exception>
  public static void Validate(EnvironmentFileFormat format, string name, string value)
  {
    if (!NameRegex().IsMatch(name))
      throw new ArgumentException("The name must consist of letters, digits and underscores and must not start with a digit.");
    if (value.Any(c => c is '\n' or '\r' or '\0'))
      throw new ArgumentException("The value must not contain line breaks.");
    if (format == EnvironmentFileFormat.PamEnvironment && value.Contains('#'))
      throw new ArgumentException("System-wide values must not contain '#': it starts a comment in /etc/environment, even within quotes.");
  }

  /// <summary>
  /// Finds all variable definitions
  /// </summary>
  public static List<EnvironmentVariable> Parse(string content, EnvironmentFile file)
  {
    var variables = new List<EnvironmentVariable>();
    var lines = content.Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
      if (ParseLine(lines[i], file.Format) is not { } definition)
        continue;

      variables.Add(new EnvironmentVariable
      {
        Name = definition.Name,
        Value = definition.Value,
        Scope = file.Scope,
        File = file,
        LineIndex = i,
        RawLine = lines[i],
        IsEditable = definition.IsSimple
      });
    }

    return variables;
  }

  /// <summary>
  /// Appends a variable
  /// </summary>
  public static string Add(string content, EnvironmentFileFormat format, string name, string value)
  {
    Validate(format, name, value);

    if (content.Length > 0 && !content.EndsWith('\n'))
      content += "\n";
    var prefix = format == EnvironmentFileFormat.Shell ? "export " : string.Empty;
    return $"{content}{prefix}{name}={FormatValue(format, value)}\n";
  }

  /// <summary>
  /// Changes the line of a variable. Indentation and comments are kept.
  /// </summary>
  public static string Update(string content, EnvironmentVariable variable, string name, string value)
  {
    var format = variable.File!.Format;
    Validate(format, name, value);

    var lines = GetUnchangedLines(content, variable);
    var definition = ParseLine(variable.RawLine, format)!;
    var newLine = $"{definition.Prefix}{name}={FormatValue(format, value)}";
    if (format == EnvironmentFileFormat.Shell)
      newLine += definition.Suffix;
    else if (definition.Suffix.Length > 0)
      newLine = $"{definition.Suffix}\n{newLine}"; // pam_env does not reliably support comments behind quoted values

    if (variable.RawLine.EndsWith('\r'))
      newLine += "\r";
    lines[variable.LineIndex] = newLine;
    return string.Join('\n', lines);
  }

  /// <summary>
  /// Removes the line of a variable
  /// </summary>
  public static string Delete(string content, EnvironmentVariable variable)
  {
    var lines = GetUnchangedLines(content, variable);
    lines.RemoveAt(variable.LineIndex);
    return string.Join('\n', lines);
  }

  private static List<string> GetUnchangedLines(string content, EnvironmentVariable variable)
  {
    var lines = content.Split('\n').ToList();
    if (variable.LineIndex >= lines.Count || lines[variable.LineIndex] != variable.RawLine)
      throw new InvalidOperationException($"{variable.File!.Path} was changed in the meantime. Refresh and try again.");
    return lines;
  }

  private static string FormatValue(EnvironmentFileFormat format, string value) =>
    format == EnvironmentFileFormat.Shell ? ShellValue.Encode(value) : $"\"{value}\"";

  private static Definition? ParseLine(string line, EnvironmentFileFormat format)
  {
    line = line.TrimEnd('\r');
    return format == EnvironmentFileFormat.Shell ? ParseShellLine(line) : ParsePamLine(line);
  }

  private static Definition? ParseShellLine(string line)
  {
    var match = ShellLineRegex().Match(line);
    if (!match.Success)
      return null;

    var rest = match.Groups["rest"].Value;
    var value = ShellValue.Decode(rest, out var length);
    var suffix = rest[length..];

    // Anything but a comment behind the value is another word or command
    var isSimple = value is not null && (suffix.Trim().Length == 0 || suffix.TrimStart().StartsWith('#'));
    return new Definition(match.Groups["prefix"].Value, match.Groups["name"].Value,
      isSimple ? value! : rest, suffix, isSimple);
  }

  private static Definition? ParsePamLine(string line)
  {
    // pam_env does not care whether the # is within quotes
    var commentStart = line.IndexOf('#');
    var comment = commentStart < 0 ? string.Empty : line[commentStart..];
    var match = PamLineRegex().Match(commentStart < 0 ? line : line[..commentStart]);
    if (!match.Success)
      return null;

    // pam_env removes the outer quotes only and knows no escapes
    var value = match.Groups["rest"].Value.TrimEnd();
    if (value.StartsWith('"') || value.StartsWith('\''))
    {
      value = value[1..];
      if (value.EndsWith('"') || value.EndsWith('\''))
        value = value[..^1];
    }

    return new Definition(match.Groups["prefix"].Value, match.Groups["name"].Value, value, comment, true);
  }

  private sealed record Definition(string Prefix, string Name, string Value, string Suffix, bool IsSimple);
}
