using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// Converts permissions from and to their text forms
/// </summary>
public static partial class FileModeText
{
  [GeneratedRegex(@"^0?[0-7]{3,4}\z")]
  private static partial Regex OctalRegex();

  /// <summary>
  /// Returns at least three octal digits, e.g. 644 or 1777
  /// </summary>
  public static string ToOctal(UnixFileMode mode) => Convert.ToString((int)mode, 8).PadLeft(3, '0');

  /// <summary>
  /// Returns always four octal digits, e.g. 0644 or 1777
  /// </summary>
  public static string ToFourDigits(UnixFileMode mode) => ToOctal(mode).PadLeft(4, '0');

  /// <param name="text">Three or four octal digits, optionally with a leading zero</param>
  /// <returns>The permissions, or null if the text is not valid</returns>
  public static UnixFileMode? ParseOctal(string text)
  {
    text = text.Trim();
    if (!OctalRegex().IsMatch(text)) return null;

    var value = Convert.ToInt32(text, 8);
    return value <= 0xFFF ? (UnixFileMode)value : null;
  }

  /// <summary>
  /// Returns the permissions like ls, e.g. rwxr-xr-x
  /// </summary>
  public static string ToSymbolic(UnixFileMode mode)
  {
    return string.Concat(
      Format(UnixFileMode.UserRead, UnixFileMode.UserWrite, UnixFileMode.UserExecute, UnixFileMode.SetUser, 's'),
      Format(UnixFileMode.GroupRead, UnixFileMode.GroupWrite, UnixFileMode.GroupExecute, UnixFileMode.SetGroup, 's'),
      Format(UnixFileMode.OtherRead, UnixFileMode.OtherWrite, UnixFileMode.OtherExecute, UnixFileMode.StickyBit, 't'));

    string Format(UnixFileMode read, UnixFileMode write, UnixFileMode execute, UnixFileMode special, char specialChar)
    {
      var canExecute = mode.HasFlag(execute);
      var last = mode.HasFlag(special)
        ? canExecute ? specialChar : char.ToUpperInvariant(specialChar)
        : canExecute ? 'x' : '-';
      return $"{(mode.HasFlag(read) ? 'r' : '-')}{(mode.HasFlag(write) ? 'w' : '-')}{last}";
    }
  }
}
