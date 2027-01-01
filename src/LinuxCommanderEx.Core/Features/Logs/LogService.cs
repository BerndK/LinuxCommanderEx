using System.Globalization;
using System.Text;
using System.Text.Json;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.Logs;

/// <summary>
/// Implementation of the log service, based on journalctl
/// </summary>
public class LogService(ICommandExecutor executor, ILogger<LogService> logger) : ILogService
{
  internal const string JsonOptions =
    "--no-pager --output=json --output-fields=PRIORITY,_SYSTEMD_UNIT,UNIT,SYSLOG_IDENTIFIER,_COMM,_PID,MESSAGE";

  private static readonly ScriptOptions Options = ScriptOptions.RootOptional with { RequiredTool = "journalctl" };

  public Task<IReadOnlyList<LogEntry>> GetEntriesAsync(LogQuery query, CancellationToken cancellationToken = default) =>
    ReadAsync(query, query.Period switch
    {
      LogPeriod.LastHour => "--since=-1h",
      LogPeriod.Today => "--since=today",
      LogPeriod.LastDay => "--since=-24h",
      LogPeriod.LastWeek => "--since=-7d",
      LogPeriod.ThisBoot => "--boot",
      _ => string.Empty
    }, cancellationToken);

  public Task<IReadOnlyList<LogEntry>> GetNewEntriesAsync(LogQuery query, string cursor, CancellationToken cancellationToken = default) =>
    ReadAsync(query, $"--after-cursor={Quote(cursor)}", cancellationToken);

  private async Task<IReadOnlyList<LogEntry>> ReadAsync(LogQuery query, string range, CancellationToken cancellationToken)
  {
    logger.LogInformation("Reading the journal");

    var script = new StringBuilder($"$s journalctl {JsonOptions} --lines={query.MaxEntries.ToString(CultureInfo.InvariantCulture)} {range}");
    if (query.Priority is { } priority)
      script.Append($" --priority={(int)priority}");
    if (query.Unit.Trim() is { Length: > 0 } unit)
      script.Append($" --unit={Quote(unit)}");
    if (query.Text.Trim() is { Length: > 0 } text)
      script.Append($" --case-sensitive=false --grep={Quote(EscapePattern(text))}");

    var result = await executor.ExecuteAsync(script.ToString(), Options, cancellationToken);
    // With a search text, journalctl fails without a message if nothing was found
    if (query.Text.Trim().Length > 0 && result.ExitCode == 1 && result.StandardError.Trim() is "" or "-- No entries --")
      return [];

    return ParseEntries(ShellScript.GetOutput(result, "Failed to read the journal"));
  }

  /// <summary>
  /// journalctl expects a regular expression, but the user enters a text
  /// </summary>
  private static string EscapePattern(string text) =>
    string.Concat(text.Select(c => char.IsAscii(c) && !char.IsAsciiLetterOrDigit(c) ? $"\\{c}" : c.ToString()));

  internal static IReadOnlyList<LogEntry> ParseEntries(string output) =>
    OutputSections.SplitLines(output).Where(l => l.StartsWith('{')).Select(ParseEntry).OfType<LogEntry>().ToList();

  private static LogEntry? ParseEntry(string line)
  {
    try
    {
      using var document = JsonDocument.Parse(line);
      var entry = document.RootElement;
      long.TryParse(GetText(entry, "__REALTIME_TIMESTAMP"), NumberStyles.None, CultureInfo.InvariantCulture, out var microseconds);
      return new LogEntry(
        GetText(entry, "__CURSOR"),
        DateTime.UnixEpoch.AddMicroseconds(microseconds).ToLocalTime(),
        int.TryParse(GetText(entry, "PRIORITY"), out var priority) && priority is >= 0 and <= 7 ? (LogPriority)priority : LogPriority.Info,
        GetFirst(entry, "UNIT", "_SYSTEMD_UNIT"),
        GetFirst(entry, "SYSLOG_IDENTIFIER", "_COMM"),
        GetText(entry, "_PID"),
        GetText(entry, "MESSAGE").TrimEnd());
    }
    catch (JsonException)
    {
      return null; // a single damaged entry must not hide the others
    }
  }

  private static string GetFirst(JsonElement entry, string name, string otherName) =>
    GetText(entry, name) is { Length: > 0 } text ? text : GetText(entry, otherName);

  /// <summary>
  /// Values that are not printable are written as a list of bytes, fields with several values as a list of texts
  /// </summary>
  private static string GetText(JsonElement entry, string name)
  {
    if (!entry.TryGetProperty(name, out var value)) return string.Empty;
    if (value.ValueKind != JsonValueKind.Array) return value.ValueKind == JsonValueKind.Null ? string.Empty : value.ToString();

    var items = value.EnumerateArray().ToList();
    return items.All(i => i.ValueKind == JsonValueKind.Number && i.TryGetByte(out _))
      ? Encoding.UTF8.GetString(items.Select(i => i.GetByte()).ToArray())
      : string.Join('\n', items.Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()));
  }
}
