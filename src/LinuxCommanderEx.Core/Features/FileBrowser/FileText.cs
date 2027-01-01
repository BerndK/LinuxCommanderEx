using System.Text;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// Converts the content of a file to a text that can be displayed
/// </summary>
public static class FileText
{
  private static readonly UTF8Encoding StrictUtf8 = new(false, true);

  /// <returns>The text, or null if the file is not a text file</returns>
  public static string? Decode(FileStart file)
  {
    var bytes = file.Content.AsSpan();
    string text;
    if (bytes.StartsWith(Encoding.Unicode.Preamble))
      text = Encoding.Unicode.GetString(bytes[2..]);
    else if (bytes.StartsWith(Encoding.BigEndianUnicode.Preamble))
      text = Encoding.BigEndianUnicode.GetString(bytes[2..]);
    else if (bytes.Contains((byte)0))
      return null;
    else
      text = DecodeUtf8(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes, file.IsCutOff);

    // Control characters could change the state of the terminal
    return string.Create(text.Length, text, (result, source) =>
    {
      for (var i = 0; i < source.Length; i++)
        result[i] = char.IsControl(source[i]) && source[i] is not ('\n' or '\r' or '\t') ? '·' : source[i];
    }).ReplaceLineEndings("\n");
  }

  private static string DecodeUtf8(ReadOnlySpan<byte> bytes, bool isCutOff)
  {
    // The last character may be incomplete
    for (var cut = 0; cut <= (isCutOff ? Math.Min(3, bytes.Length) : 0); cut++)
    {
      try
      {
        return StrictUtf8.GetString(bytes[..^cut]);
      }
      catch (DecoderFallbackException)
      {
        // Try again or use the other encoding
      }
    }

    return Encoding.Latin1.GetString(bytes);
  }
}
