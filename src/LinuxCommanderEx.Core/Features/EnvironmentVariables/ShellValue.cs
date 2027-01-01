using System.Text;

namespace LinuxCommanderEx.Core.Features.EnvironmentVariables;

/// <summary>
/// Converts between a word of a shell script and an editable text without quotes. In this text,
/// $NAME and ${NAME} are references, \$ is a literal dollar sign and \\ is a literal backslash.
/// </summary>
internal static class ShellValue
{
  /// <summary>
  /// Reads the word at the start of the text.
  /// Returns null if it contains anything beyond literals and simple references, e.g. $(command).
  /// </summary>
  /// <param name="text">The text after the equals sign</param>
  /// <param name="length">The length of the word</param>
  public static string? Decode(string text, out int length)
  {
    var result = new StringBuilder();
    var referenceStart = -1; // start of a $NAME directly before the current position
    char? quote = null;
    var i = 0;

    void AppendLiteral(char c)
    {
      // "$A"b must not become $Ab
      if (referenceStart >= 0 && IsNamePart(c))
        result.Insert(referenceStart + 1, '{').Append('}');
      referenceStart = -1;
      if (c is '$' or '\\')
        result.Append('\\');
      result.Append(c);
    }

    for (; i < text.Length; i++)
    {
      var c = text[i];
      if (quote == '\'')
      {
        if (c == '\'')
          quote = null;
        else
          AppendLiteral(c);
      }
      else if (c == '"')
      {
        quote = quote is null ? '"' : null;
      }
      else if (c == '\\')
      {
        if (i + 1 >= text.Length)
          break; // the line is continued
        var next = text[i + 1];
        if (quote is null || next is '$' or '`' or '"' or '\\')
        {
          AppendLiteral(next);
          i++;
        }
        else
        {
          AppendLiteral(c);
        }
      }
      else if (c == '$')
      {
        var referenceLength = GetReferenceLength(text, i);
        if (referenceLength > 0)
        {
          referenceStart = text[i + 1] == '{' ? -1 : result.Length;
          result.Append(text, i, referenceLength);
          i += referenceLength - 1;
        }
        else if (IsLiteralDollar(text, i, quote))
        {
          AppendLiteral(c);
        }
        else
        {
          break;
        }
      }
      else if (c == '`')
      {
        break;
      }
      else if (quote is null && c == '\'')
      {
        quote = '\'';
      }
      else if (quote is null && c == '~' && (i == 0 || text[i - 1] == ':'))
      {
        // Would not be expanded within quotes
        if (i + 1 < text.Length && !(text[i + 1] is '/' or ':' || char.IsWhiteSpace(text[i + 1])))
          break;
        referenceStart = result.Length;
        result.Append("$HOME");
      }
      else if (quote is null && char.IsWhiteSpace(c))
      {
        length = i;
        return result.ToString();
      }
      else if (quote is null && ";|&<>()".Contains(c))
      {
        break;
      }
      else
      {
        AppendLiteral(c);
      }
    }

    length = i;
    return i >= text.Length && quote is null ? result.ToString() : null;
  }

  /// <summary>
  /// Converts the editable text to a double-quoted shell word
  /// </summary>
  public static string Encode(string value)
  {
    var result = new StringBuilder("\"");
    for (var i = 0; i < value.Length; i++)
    {
      var c = value[i];
      if (c == '\\' && i + 1 < value.Length && (value[i + 1] is '$' or '\\'))
      {
        result.Append(c).Append(value[++i]);
      }
      else if (c == '$' && GetReferenceLength(value, i) is > 0 and var length)
      {
        result.Append(value, i, length);
        i += length - 1;
      }
      else
      {
        if (c is '\\' or '"' or '`' or '$')
          result.Append('\\');
        result.Append(c);
      }
    }

    return result.Append('"').ToString();
  }

  /// <summary>
  /// Replaces the references and escapes in the editable text
  /// </summary>
  /// <param name="value">The editable text</param>
  /// <param name="resolve">Gets the value of a variable; null is treated as empty</param>
  public static string Expand(string value, Func<string, string?> resolve)
  {
    var result = new StringBuilder();
    for (var i = 0; i < value.Length; i++)
    {
      if (value[i] == '\\' && i + 1 < value.Length && (value[i + 1] is '$' or '\\'))
      {
        result.Append(value[++i]);
      }
      else if (value[i] == '$' && GetReferenceLength(value, i) is > 0 and var length)
      {
        result.Append(resolve(value.Substring(i, length).Trim('$', '{', '}')));
        i += length - 1;
      }
      else
      {
        result.Append(value[i]);
      }
    }

    return result.ToString();
  }

  /// <summary>
  /// Gets the length of a $NAME or ${NAME} reference, or 0 if there is none
  /// </summary>
  private static int GetReferenceLength(string text, int start)
  {
    var hasBraces = start + 1 < text.Length && text[start + 1] == '{';
    var nameStart = start + (hasBraces ? 2 : 1);
    var end = nameStart;
    while (end < text.Length && IsNamePart(text[end]))
      end++;

    if (end == nameStart || char.IsAsciiDigit(text[nameStart]))
      return 0;
    if (!hasBraces)
      return end - start;
    return end < text.Length && text[end] == '}' ? end - start + 1 : 0;
  }

  private static bool IsLiteralDollar(string text, int index, char? quote)
  {
    if (index + 1 >= text.Length)
      return true;
    var next = text[index + 1];
    if (next is '"' or '\'')
      return quote is not null; // $"..." and $'...' are special quotes
    return !IsNamePart(next) && !"({[$?!#*@-".Contains(next);
  }

  private static bool IsNamePart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
}
