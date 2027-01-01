using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.ScheduledTasks;

/// <summary>
/// Reads and changes the jobs of a cron file. Comments and other lines stay as they are.
/// </summary>
public static partial class CrontabEditor
{
  [GeneratedRegex(@"^\s*(?<schedule>@\w+|[^\s#@=]+(?:\s+\S+){4})\s+(?<rest>\S.*?)\s*$")]
  private static partial Regex JobRegex();

  [GeneratedRegex("""^\s*(?<name>[A-Za-z_]\w*)\s*=\s*(?<quote>["']?)(?<value>.*?)\k<quote>\s*$""")]
  private static partial Regex VariableRegex();

  [GeneratedRegex(@"^(?<user>\S+)\s+(?<command>\S.*)$")]
  private static partial Regex UserRegex();

  public static IEnumerable<CronJob> GetJobs(CronFile file)
  {
    var lines = SplitLines(file.Content);
    for (var i = 0; i < lines.Count; i++)
    {
      if (VariableRegex().IsMatch(lines[i]) || JobRegex().Match(lines[i]) is not { Success: true } match) continue;

      var schedule = string.Join(' ', match.Groups["schedule"].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
      if (CronSchedule.Validate(schedule) is not null) continue;

      var (user, command) = (file.User, match.Groups["rest"].Value);
      if (file.IsSystemFile)
      {
        if (UserRegex().Match(command) is not { Success: true } parts) continue;
        (user, command) = (parts.Groups["user"].Value, parts.Groups["command"].Value);
      }

      yield return new CronJob(file, i, lines[i], schedule, user, command);
    }
  }

  /// <returns>An error message, or null if a job can have these values</returns>
  public static string? Validate(string schedule, string user, string command)
  {
    if (CronSchedule.Validate(schedule) is { } error) return error;
    if (!AccountName.IsValid(user)) return "Enter a valid user name.";
    if (string.IsNullOrWhiteSpace(command)) return "Enter a command.";
    return command.Any(char.IsControl) ? "The command must be a single line." : null;
  }

  /// <summary>
  /// Adds a job at the end
  /// </summary>
  public static string Add(CronFile file, string schedule, string user, string command)
  {
    var content = file.Content;
    // cron ignores a last line without a line break
    if (content.Length > 0 && !content.EndsWith('\n'))
      content += "\n";
    return $"{content}{Format(file, schedule, user, command)}\n";
  }

  public static string Replace(CronJob job, string schedule, string user, string command) =>
    Change(job, Format(job.File, schedule, user, command));

  public static string Delete(CronJob job) => Change(job, null);

  /// <summary>
  /// Returns a script that runs the command like cron does: with the variables that are defined above it, and
  /// with the text behind the first percent sign as its input
  /// </summary>
  public static string GetRunScript(CronJob job)
  {
    var script = new List<string> {"cd ~ 2> /dev/null || cd /", "PATH=/usr/bin:/bin; export PATH"};
    foreach (var line in SplitLines(job.File.Content).Take(job.LineIndex))
    {
      if (VariableRegex().Match(line) is { Success: true } match)
        script.Add($"export {match.Groups["name"].Value}={ShellHelper.Quote(match.Groups["value"].Value)}");
    }

    var parts = Regex.Split(job.Command, @"(?<!\\)%").Select(p => p.Replace("\\%", "%")).ToList();
    var run = $"\"${{SHELL:-/bin/sh}}\" -c {ShellHelper.Quote(parts[0])}";
    // SHELL is inherited from the login, but cron uses sh if the file does not define another one
    script.Insert(0, "SHELL=/bin/sh; export SHELL");
    script.Add(parts.Count > 1 ? $"printf '%s\\n' {string.Join(' ', parts.Skip(1).Select(ShellHelper.Quote))} | {run}" : run);
    return string.Join('\n', script);
  }

  private static string Change(CronJob job, string? newLine)
  {
    var lines = SplitLines(job.File.Content);
    if (lines.ElementAtOrDefault(job.LineIndex) != job.Line)
      throw new InvalidOperationException("The job does not exist any more. Refresh and try again.");

    if (newLine is null)
      lines.RemoveAt(job.LineIndex);
    else
      lines[job.LineIndex] = newLine;
    return string.Join('\n', lines);
  }

  private static string Format(CronFile file, string schedule, string user, string command) =>
    file.IsSystemFile ? $"{schedule} {user} {command.Trim()}" : $"{schedule} {command.Trim()}";

  // The last item is empty if the content ends with a line break, so that joining the lines restores it
  private static List<string> SplitLines(string content) => content.Split('\n').ToList();
}
