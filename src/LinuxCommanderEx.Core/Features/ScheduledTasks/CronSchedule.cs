using System.Globalization;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Features.ScheduledTasks;

/// <summary>
/// Checks and explains when a cron job runs
/// </summary>
public static partial class CronSchedule
{
  private static readonly Dictionary<string, string> Names = new()
  {
    ["@reboot"] = "at boot",
    ["@hourly"] = "every hour",
    ["@daily"] = "every day at 00:00",
    ["@midnight"] = "every day at 00:00",
    ["@weekly"] = "every Sunday at 00:00",
    ["@monthly"] = "on day 1 of every month at 00:00",
    ["@yearly"] = "on January 1 at 00:00",
    ["@annually"] = "on January 1 at 00:00"
  };

  private static readonly (string Name, int Min, int Max, string[] Names)[] Fields =
  [
    ("minute", 0, 59, []),
    ("hour", 0, 23, []),
    ("day of the month", 1, 31, []),
    ("month", 1, 12, ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"]),
    ("day of the week", 0, 7, ["sun", "mon", "tue", "wed", "thu", "fri", "sat"])
  ];

  // Names of days and months are only valid in the last two fields, which is checked later
  [GeneratedRegex(@"^(?:\*|(?<from>\w+)(?:-(?<to>\w+))?)(?:/(?<step>\d{1,3}))?\z")]
  private static partial Regex PartRegex();

  /// <returns>An error message, or null if it is valid</returns>
  public static string? Validate(string schedule)
  {
    if (schedule.StartsWith('@'))
      return Names.ContainsKey(schedule) ? null : $"Unknown name. Use {string.Join(", ", Names.Keys)}.";

    var parts = schedule.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length != Fields.Length) return "Enter five fields: minute, hour, day of the month, month, day of the week.";

    for (var i = 0; i < parts.Length; i++)
    {
      if (!parts[i].Split(',').All(p => IsValid(p, i)))
        return $"The {Fields[i].Name} '{parts[i]}' is not valid. Use {Fields[i].Min}-{Fields[i].Max}, *, lists and steps like */5.";
    }

    return null;
  }

  private static bool IsValid(string part, int field)
  {
    if (PartRegex().Match(part) is not { Success: true } match) return false;
    if (match.Groups["step"] is { Success: true } step && int.Parse(step.Value, CultureInfo.InvariantCulture) == 0) return false;
    if (!match.Groups["from"].Success) return true;

    var from = GetNumber(match.Groups["from"].Value, field);
    var to = match.Groups["to"].Success ? GetNumber(match.Groups["to"].Value, field) : from;
    return from is not null && to is not null && from <= to;
  }

  private static int? GetNumber(string text, int field)
  {
    var (_, min, max, names) = Fields[field];
    var index = Array.IndexOf(names, text.ToLowerInvariant());
    var number = index >= 0 ? index + min : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
    return number >= min && number <= max ? number : null;
  }

  /// <summary>
  /// Explains common schedules. Others are returned unchanged.
  /// </summary>
  public static string Describe(string schedule)
  {
    if (Names.TryGetValue(schedule, out var name)) return name;
    if (Validate(schedule) is not null) return schedule;

    var fields = schedule.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var (minute, hour, day, month, weekday) = (fields[0], fields[1], fields[2], fields[3], fields[4]);
    var isEveryDay = day == "*" && month == "*" && weekday == "*";
    if (isEveryDay && hour == "*")
    {
      if (minute is "*" or "*/1") return "every minute";
      if (minute.StartsWith("*/")) return $"every {minute[2..]} minutes";
      if (IsNumber(minute)) return $"every hour at minute {minute}";
    }

    if (isEveryDay && hour.StartsWith("*/") && IsNumber(minute)) return $"every {hour[2..]} hours at minute {minute}";
    if (!IsNumber(minute) || !IsNumber(hour) || month != "*") return schedule;

    var time = $"{hour.PadLeft(2, '0')}:{minute.PadLeft(2, '0')}";
    if (isEveryDay) return $"every day at {time}";
    if (day == "*")
    {
      if (weekday.ToLowerInvariant() is "1-5" or "mon-fri") return $"Monday to Friday at {time}";
      return GetNumber(weekday, 4) is { } number ? $"every {(DayOfWeek)(number % 7)} at {time}" : schedule;
    }

    return weekday == "*" && IsNumber(day) ? $"on day {day} of every month at {time}" : schedule;

    static bool IsNumber(string text) => text.All(char.IsAsciiDigit);
  }
}
