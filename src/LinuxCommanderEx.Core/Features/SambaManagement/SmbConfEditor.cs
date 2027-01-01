using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Features.SambaManagement;

/// <summary>
/// Reads and changes the text of smb.conf. Comments and all other lines are kept as they are.
/// </summary>
public static partial class SmbConfEditor
{
  public const string GlobalSection = "global";

  // Other names of the same option. An inverted name has the opposite value.
  private static readonly Dictionary<string, (string Name, bool IsInverted)> Synonyms = new()
  {
    ["writeable"] = ("read only", true),
    ["writable"] = ("read only", true),
    ["writeok"] = ("read only", true),
    ["public"] = ("guest ok", false),
    ["browsable"] = ("browseable", false),
    ["directory"] = ("path", false),
    ["user"] = ("username", false),
    ["users"] = ("username", false),
    ["createmode"] = ("create mask", false),
    ["directorymode"] = ("directory mask", false),
    ["allowhosts"] = ("hosts allow", false),
    ["denyhosts"] = ("hosts deny", false),
    ["group"] = ("force group", false),
    ["onlyguest"] = ("guest only", false),
    ["maxprotocol"] = ("server max protocol", false),
    ["protocol"] = ("server max protocol", false),
    ["minprotocol"] = ("server min protocol", false),
    ["debuglevel"] = ("log level", false),
  };

  [GeneratedRegex(@"^\s*\[(?<name>[^\]]+)\]")]
  private static partial Regex HeaderRegex();

  [GeneratedRegex(@"^(?<indent>\s*)(?<name>[^=]+?)\s*=\s*(?<value>.*?)\s*$", RegexOptions.Singleline)]
  private static partial Regex OptionRegex();

  /// <summary>
  /// Finds all sections. As in Samba, sections with the same name are combined.
  /// </summary>
  public static List<SmbSection> Parse(string content)
  {
    var sections = new Dictionary<string, List<SmbOption>>(StringComparer.OrdinalIgnoreCase);
    var current = GlobalSection;
    var lines = content.Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
      var line = lines[i].TrimEnd();
      if (line.Length == 0 || IsComment(line)) continue;

      if (HeaderRegex().Match(line) is { Success: true } header)
      {
        current = header.Groups["name"].Value.Trim();
        sections.TryAdd(current, []);
        continue;
      }

      var first = i;
      while (line.EndsWith('\\') && i + 1 < lines.Length)
        line = $"{line[..^1].TrimEnd()} {lines[++i].Trim()}";
      if (OptionRegex().Match(line) is not { Success: true } option) continue;

      sections.TryAdd(current, []);
      sections[current].Add(new SmbOption(option.Groups["name"].Value, option.Groups["value"].Value, first, i - first + 1));
    }

    return sections.Select(s => new SmbSection(s.Key, s.Value)).ToList();
  }

  /// <summary>
  /// Whether two names mean the same option. Samba ignores spaces and upper case, and some options have several names.
  /// </summary>
  public static bool IsSameOption(string name, string other) => Resolve(name).Key == Resolve(other).Key;

  /// <summary>
  /// Gets the value of an option, or null if it is not set
  /// </summary>
  public static string? GetValue(SmbSection section, string name)
  {
    var key = Resolve(name);
    if (section.Options.LastOrDefault(o => Resolve(o.Name).Key == key.Key) is not { } option) return null;

    return Convert(option.Value, Resolve(option.Name).IsInverted != key.IsInverted);
  }

  /// <summary>
  /// Changes options of a section. The section is created if it does not exist.
  /// </summary>
  /// <param name="content">Content of the file</param>
  /// <param name="section">Name of the section</param>
  /// <param name="values">The new values by option name; null removes an option</param>
  public static string SetOptions(string content, string section, IReadOnlyDictionary<string, string?> values)
  {
    foreach (var (name, value) in values)
      Validate(name, value);

    var lines = content.Split('\n').Select(l => (string?)l).ToList();
    var existing = Parse(content).Find(s => s.Name.Equals(section, StringComparison.OrdinalIgnoreCase))?.Options ?? [];
    var added = new List<string>();
    foreach (var (name, value) in values)
    {
      var key = Resolve(name);
      var definitions = existing.Where(o => Resolve(o.Name).Key == key.Key).ToList();
      foreach (var line in definitions.SelectMany(d => Enumerable.Range(d.LineIndex, d.LineCount)))
      {
        // Keep the original line in place for the definition that is replaced
        if (value is null || definitions[^1].LineIndex != line)
          lines[line] = null;
      }

      if (value is null) continue;

      if (definitions.Count == 0)
      {
        added.Add($"{name} = {value}");
        continue;
      }

      var last = definitions[^1];
      var newValue = Convert(value, Resolve(last.Name).IsInverted != key.IsInverted);
      lines[last.LineIndex] = $"{GetIndent(lines[last.LineIndex]!)}{last.Name} = {newValue}";
    }

    if (added.Count > 0)
      AddOptions(lines, section, existing, added);
    return string.Join('\n', lines.Where(l => l is not null));
  }

  /// <summary>
  /// Changes the name of a share
  /// </summary>
  public static string Rename(string content, string section, string newName)
  {
    ValidateShareName(newName);
    EnsureNew(content, newName, section);
    var lines = content.Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
      if (IsHeader(lines[i], section))
        lines[i] = $"[{newName}]";
    }

    return string.Join('\n', lines);
  }

  /// <summary>
  /// Appends a share
  /// </summary>
  public static string AddShare(string content, string name, IReadOnlyDictionary<string, string?> values)
  {
    ValidateShareName(name);
    EnsureNew(content, name, null);
    return SetOptions($"{content.TrimEnd()}\n\n[{name}]\n", name, values);
  }

  /// <summary>
  /// Removes a share. A comment directly in front of the next section is kept.
  /// </summary>
  public static string DeleteShare(string content, string name)
  {
    var lines = content.Split('\n').ToList();
    for (var i = lines.Count - 1; i >= 0; i--)
    {
      if (!IsHeader(lines[i], name)) continue;

      var next = lines.FindIndex(i + 1, l => HeaderRegex().IsMatch(l));
      var end = next < 0 ? lines.Count : next;
      while (next > 0 && end > i + 1 && IsComment(lines[end - 1]))
        end--;
      lines.RemoveRange(i, end - i);
    }

    return $"{string.Join('\n', lines).TrimEnd()}\n";
  }

  /// <exception cref="ArgumentException">The option cannot be stored in the file</exception>
  public static void Validate(string name, string? value)
  {
    if (name.Trim().Length == 0 || name.IndexOfAny(['=', '[', ']', '#', ';', '\\']) >= 0 || name.Any(char.IsControl))
      throw new ArgumentException("Enter a valid name of the option.");
    if (value is not null && (value.Any(char.IsControl) || value.EndsWith('\\')))
      throw new ArgumentException($"{name}: the value must not contain control characters or end with a backslash.");
  }

  /// <exception cref="ArgumentException">The name cannot be used</exception>
  public static void ValidateShareName(string name)
  {
    if (name.Length is 0 or > 80 || name != name.Trim() || name.Any(char.IsControl) || name.IndexOfAny("%<>*?|/\\+=;:\",[]".ToCharArray()) >= 0)
      throw new ArgumentException("The name of the share must not be empty or contain one of % < > * ? | / \\ + = ; : \" , [ ]");
    if (name.ToLowerInvariant() is GlobalSection or "ipc$")
      throw new ArgumentException("This name is reserved.");
  }

  private static void EnsureNew(string content, string name, string? oldName)
  {
    if (!name.Equals(oldName, StringComparison.OrdinalIgnoreCase)
        && Parse(content).Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
      throw new ArgumentException($"There is already a share '{name}'.");
  }

  private static void AddOptions(List<string?> lines, string section, IReadOnlyList<SmbOption> existing, List<string> added)
  {
    if (existing.Count > 0)
    {
      // The last line may have been removed, but its position is still known
      var last = existing[^1];
      var position = last.LineIndex + last.LineCount;
      var indent = lines.Skip(last.LineIndex).FirstOrDefault() is { } line ? GetIndent(line) : "   ";
      lines.InsertRange(position, added.Select(a => indent + a));
      return;
    }

    var header = lines.FindLastIndex(l => l is not null && IsHeader(l, section));
    if (header < 0)
    {
      lines.InsertRange(0, [$"[{section}]", ""]);
      header = 0;
    }

    lines.InsertRange(header + 1, added.Select(a => $"   {a}"));
  }

  private static bool IsHeader(string line, string section) =>
    HeaderRegex().Match(line) is { Success: true } header
    && header.Groups["name"].Value.Trim().Equals(section, StringComparison.OrdinalIgnoreCase);

  private static bool IsComment(string line) => line.TrimStart() is ['#' or ';', ..];

  private static string GetIndent(string line) => line[..(line.Length - line.TrimStart().Length)];

  private static (string Key, bool IsInverted) Resolve(string name)
  {
    var key = GetKey(name);
    return Synonyms.TryGetValue(key, out var synonym) ? (GetKey(synonym.Name), synonym.IsInverted) : (key, false);
  }

  private static string GetKey(string name) =>
    string.Concat(name.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

  /// <summary>
  /// Unifies the values of switches and inverts them if necessary
  /// </summary>
  private static string Convert(string value, bool isInverted) => value.ToLowerInvariant() switch
  {
    "yes" or "true" or "1" when isInverted => "no",
    "no" or "false" or "0" when isInverted => "yes",
    "true" => "yes",
    "false" => "no",
    "yes" => "yes",
    "no" => "no",
    _ => value
  };
}
