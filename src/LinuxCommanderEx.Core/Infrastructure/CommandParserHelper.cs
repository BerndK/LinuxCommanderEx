using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Helper for parsing command output
/// </summary>
public static class CommandParserHelper
{
  /// <summary>
  /// Parses command output lines using regex and maps to objects
  /// </summary>
  public static List<T> ParseLines<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(string output, string linePattern) where T : new()
  {
    var results = new List<T>();
    var regex = new Regex(linePattern, RegexOptions.Multiline);
    var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    foreach (var line in lines)
    {
      var match = regex.Match(line);
      if (!match.Success)
      {
        continue;
      }

      var item = MapMatchToObject<T>(match);
      if (item != null)
      {
        results.Add(item);
      }
    }

    return results;
  }

  /// <summary>
  /// Parses command output lines using a custom parser function
  /// </summary>
  public static List<T> ParseLines<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(string output, Func<string, T?> lineParser)
  {
    var results = new List<T>();
    var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    foreach (var line in lines)
    {
      var item = lineParser(line);
      if (item != null)
      {
        results.Add(item);
      }
    }

    return results;
  }

  /// <summary>
  /// Parses single command output using regex
  /// </summary>
  public static T? ParseSingle<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(string output, string pattern) where T : new()
  {
    var regex = new Regex(pattern, RegexOptions.Multiline);
    var match = regex.Match(output);

    if (!match.Success)
    {
      return default;
    }

    return MapMatchToObject<T>(match);
  }

  /// <summary>
  /// Parses command output lines to dictionaries
  /// </summary>
  public static List<Dictionary<string, string>> ParseLinesToDictionary(string output, string linePattern)
  {
    var results = new List<Dictionary<string, string>>();
    var regex = new Regex(linePattern, RegexOptions.Multiline);
    var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    foreach (var line in lines)
    {
      var match = regex.Match(line);
      if (!match.Success)
      {
        continue;
      }

      var dict = new Dictionary<string, string>();
      foreach (var groupName in regex.GetGroupNames())
      {
        if (groupName != "0") // Skip the full match group
        {
          dict[groupName] = match.Groups[groupName].Value;
        }
      }

      results.Add(dict);
    }

    return results;
  }

  /// <summary>
  /// Maps regex match groups to object properties
  /// </summary>
  private static T? MapMatchToObject<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(Match match) where T : new()
  {
    var item = new T();
    var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    foreach (var property in properties)
    {
      var group = match.Groups[property.Name];
      if (!group.Success)
      {
        continue;
      }

      var value = ConvertValue(group.Value, property.PropertyType);
      if (value != null)
      {
        property.SetValue(item, value);
      }
    }

    return item;
  }

  /// <summary>
  /// Converts string value to target type
  /// </summary>
  private static object? ConvertValue(string value, Type targetType)
  {
    if (string.IsNullOrWhiteSpace(value))
    {
      return null;
    }

    try
    {
      if (targetType == typeof(string))
      {
        return value.Trim();
      }

      if (targetType == typeof(int))
      {
        return int.Parse(value.Trim());
      }

      if (targetType == typeof(long))
      {
        return long.Parse(value.Trim());
      }

      if (targetType == typeof(double))
      {
        return double.Parse(value.Trim());
      }

      if (targetType == typeof(bool))
      {
        return bool.Parse(value.Trim());
      }

      if (targetType == typeof(DateTime))
      {
        return DateTime.Parse(value.Trim());
      }

      return Convert.ChangeType(value.Trim(), targetType);
    }
    catch
    {
      return null;
    }
  }
}
