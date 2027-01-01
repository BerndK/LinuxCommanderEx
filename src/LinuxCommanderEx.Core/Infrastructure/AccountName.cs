using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Checks the names of users and groups
/// </summary>
public static partial class AccountName
{
  [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\\@-]*\$?\z")]
  private static partial Regex NameRegex();

  /// <summary>
  /// Whether the name only has characters that are common in names of users and groups. It can then neither be taken
  /// for an option nor change the meaning of a command. The rules of the managed system may be stricter.
  /// </summary>
  public static bool IsValid(string name) => NameRegex().IsMatch(name);
}
