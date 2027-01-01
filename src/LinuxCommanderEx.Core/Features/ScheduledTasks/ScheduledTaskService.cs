using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.ScheduledTasks;

/// <summary>
/// Implementation of the service for scheduled tasks
/// </summary>
public partial class ScheduledTaskService(ICommandExecutor executor, ILogger<ScheduledTaskService> logger) : IScheduledTaskService
{
  private const string UnitFolder = "/etc/systemd/system";

  private static readonly string TimersScript =
    $"""
     [ -d /run/systemd/system ] || exit 0
     {OutputSections.Start("list")}
     systemctl list-timers --all --no-legend --no-pager --full || exit 1
     {OutputSections.Start("units")}
     systemctl show --no-pager --property=Id,Description,TimersCalendar,TimersMonotonic,UnitFileState,ActiveState,Unit -- '*.timer'
     {OutputSections.Start("files")}
     systemctl list-unit-files --type=timer --no-legend --no-pager --full
     """;

  /// <summary>
  /// Prints the files Base64-encoded, each in one line with its user or path
  /// </summary>
  private static readonly string CronScript =
    $$"""
      {{OutputSections.Start("me")}}
      id -un
      {{OutputSections.Start("users")}}
      getent passwd | grep -Ev ':[^:]*/(nologin|false|sync)$' | cut -d : -f 1
      {{OutputSections.Start("crontabs")}}
      print_crontab() { c=$($1 crontab -l $2 2> /dev/null | base64 | tr -d '\n'); [ -z "$c" ] || echo "$3 $c"; }
      if [ -n "$s" ] || [ "$(id -u)" = 0 ]; then
        for u in $($s sh -c 'for d in /var/spool/cron/crontabs /var/spool/cron/tabs /var/spool/cron; do [ ! -d $d ] || { ls $d; exit; }; done'); do
          case $u in *[!A-Za-z0-9_.@-]* | -*) continue;; esac
          print_crontab "$s" "-u $u" "$u"
        done
      elif command -v crontab > /dev/null; then
        print_crontab "" "" "$(id -un)"
      fi
      {{OutputSections.Start("files")}}
      for f in /etc/crontab /etc/cron.d/*; do
        [ -f "$f" ] || continue
        case $f in *[!A-Za-z0-9_./-]* | *.lxc-bak) continue;; esac
        echo "$f $($s base64 "$f" 2> /dev/null | tr -d '\n')"
      done
      """;

  // In older versions, the remaining time is followed by "left". The name of the time zone is not always a word.
  private const string DatePattern = @"\w{3} \d{4}-\d\d-\d\d \d\d:\d\d:\d\d(?:\.\d+)? [A-Z+-][A-Za-z0-9+-]*";

  [GeneratedRegex($@"^(?<next>{DatePattern}|n/a|-)\s+(?<left>.+?)\s+(?<last>{DatePattern}|n/a|-)\s+(?<passed>.+?)\s+(?<unit>\S+\.timer)(?:\s+(?<activates>\S+))?$")]
  private static partial Regex TimerRegex();

  [GeneratedRegex(@"(?<name>On\w+?)=(?<value>[^;]*?) ;")]
  private static partial Regex ScheduleRegex();

  [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.@-]{0,100}\z")]
  private static partial Regex NameRegex();

  [GeneratedRegex(@"^[A-Za-z0-9*:/., ~+_-]{1,200}\z")]
  private static partial Regex CalendarRegex();

  private readonly ConfigFileStore _files = new(executor);

  public async Task<IReadOnlyList<SystemdTimer>> GetTimersAsync(CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Retrieving timers");
    var sections = OutputSections.Parse(await executor.ExecuteOrThrowAsync(TimersScript, "Failed to list the timers", cancellationToken: cancellationToken));
    var runs = OutputSections.SplitLines(sections.Get("list")).Select(l => TimerRegex().Match(l)).Where(m => m.Success)
      .GroupBy(m => m.Groups["unit"].Value).ToDictionary(g => g.Key, g => g.First());

    var timers = sections.Get("units").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
      .Select(block => OutputSections.SplitLines(block).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToLookup(p => p[0], p => p[1]))
      .Where(p => p["Id"].Any())
      .Select(p =>
      {
        var name = p["Id"].First();
        var run = runs.GetValueOrDefault(name);
        var schedule = p["TimersCalendar"].Concat(p["TimersMonotonic"]).SelectMany(t => ScheduleRegex().Matches(t))
          .Select(m => $"{GetOptionName(m.Groups["name"].Value)}={m.Groups["value"].Value.Trim()}").Distinct();
        return new SystemdTimer(name, p["Unit"].FirstOrDefault() ?? string.Empty, string.Join(", ", schedule), GetDate("next"), GetDate("last"),
          p["UnitFileState"].FirstOrDefault() ?? string.Empty, p["ActiveState"].FirstOrDefault() == "active", p["Description"].FirstOrDefault() ?? string.Empty);

        string GetDate(string group) => run?.Groups[group].Value is { } date and not ("n/a" or "-") ? date : string.Empty;
      }).ToList();

    // Timers that are disabled are not loaded
    var known = timers.Select(t => t.Name).ToHashSet();
    timers.AddRange(OutputSections.SplitLines(sections.Get("files"))
      .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
      .Where(p => p.Length >= 2 && !known.Contains(p[0]) && !p[0].Contains("@."))
      .Select(p => new SystemdTimer(p[0], string.Empty, string.Empty, string.Empty, string.Empty, p[1], false, string.Empty)));
    return timers.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();

    // Monotonic timers are shown in microseconds, e.g. OnBootUSec instead of OnBootSec
    static string GetOptionName(string property) => property.Replace("USec", "Sec");
  }

  public async Task<CronState> GetCronAsync(CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Retrieving cron jobs");
    // The commands may contain passwords
    var output = await executor.ExecuteOrThrowAsync(CronScript, "Failed to read the cron jobs",
      ScriptOptions.RootOptional with { IsSensitive = true }, cancellationToken);
    var sections = OutputSections.Parse(output);
    var files = Parse("crontabs", (name, content) => new CronFile(string.Empty, name, content))
      .Concat(Parse("files", (name, content) => new CronFile(name, string.Empty, content))).ToList();
    return new CronState(files, sections.Get("me").Trim(), OutputSections.SplitLines(sections.Get("users")));

    IEnumerable<CronFile> Parse(string section, Func<string, string, CronFile> create)
    {
      foreach (var parts in OutputSections.SplitLines(sections.Get(section)).Select(l => l.Split(' ', 2)).Where(p => p.Length == 2))
      {
        string content;
        try
        {
          content = ConfigFileStore.Decode(parts[1], parts[0]);
        }
        catch (InvalidOperationException ex)
        {
          // One file with another encoding must not hide the others
          logger.LogWarning("A cron file is not shown: {Error}", ex.Message);
          continue;
        }

        yield return create(parts[0], content);
      }
    }
  }

  public async Task RunTimerAsync(SystemdTimer timer, CancellationToken cancellationToken = default)
  {
    if (timer.Activates.Length == 0) throw new InvalidOperationException($"Enable {timer.Name} first.");

    logger.LogInformation("Starting {Unit}", timer.Activates);
    await executor.ExecuteOrThrowAsync($"$s systemctl start --no-block --no-ask-password -- {Quote(timer.Activates)}",
      $"Failed to start {timer.Activates}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task SetTimerEnabledAsync(SystemdTimer timer, bool isEnabled, CancellationToken cancellationToken = default)
  {
    var verb = isEnabled ? "enable" : "disable";
    logger.LogInformation("Executing systemctl {Verb} for {Timer}", verb, timer.Name);
    await executor.ExecuteOrThrowAsync($"$s systemctl {verb} --now --no-ask-password -- {Quote(timer.Name)}",
      $"Failed to {verb} {timer.Name}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task<string> CheckCalendarAsync(string calendar, CancellationToken cancellationToken = default)
  {
    CheckCalendarCharacters(calendar);
    return await executor.ExecuteOrThrowAsync($"systemd-analyze calendar --iterations=3 -- {Quote(calendar)}",
      "The schedule is not valid", ScriptOptions.NoRoot with { RequiredTool = "systemd-analyze" }, cancellationToken);
  }

  public async Task<FileChange> CreateScheduleChangeAsync(SystemdTimer timer, string calendar, CancellationToken cancellationToken = default)
  {
    CheckCalendarCharacters(calendar);
    var path = $"{UnitFolder}/{timer.Name}.d/linuxcommander-schedule.conf";
    // Empty values remove the schedule of the original file
    var reset = string.Concat(new[] {"OnCalendar", "OnActiveSec", "OnBootSec", "OnStartupSec", "OnUnitActiveSec", "OnUnitInactiveSec"}
      .Where(o => o == "OnCalendar" || timer.Schedule.Contains($"{o}=")).Select(o => $"{o}=\n"));
    return new FileChange(path, await _files.ReadAsync(path, cancellationToken), $"[Timer]\n{reset}OnCalendar={calendar}\n");
  }

  public async Task<IReadOnlyList<FileChange>> CreateTimerChangesAsync(string name, string calendar, string user, string command,
    CancellationToken cancellationToken = default)
  {
    if (ValidateTimer(name, calendar, user, command) is { } error) throw new ArgumentException(error);

    // systemd has its own rules for quotes, and replaces specifiers and variables itself
    var escaped = command.Replace("\\", "\\\\").Replace("'", "\\'").Replace("%", "%%").Replace("$", "$$");
    var changes = new[]
    {
      new FileChange($"{UnitFolder}/{name}.service", string.Empty,
        $"[Unit]\nDescription={name}\n\n[Service]\nType=oneshot\nUser={user}\nExecStart=/bin/sh -c '{escaped}'\n"),
      new FileChange($"{UnitFolder}/{name}.timer", string.Empty,
        $"[Unit]\nDescription=Timer for {name}\n\n[Timer]\nOnCalendar={calendar}\nPersistent=true\n\n[Install]\nWantedBy=timers.target\n")
    };

    // Also finds units of the distribution
    var result = await executor.ExecuteAsync($"systemctl cat -- {Quote($"{name}.service")} {Quote($"{name}.timer")} 2> /dev/null", cancellationToken: cancellationToken);
    if (result.StandardOutput.Trim().Length > 0)
      throw new InvalidOperationException($"There is already a unit with the name {name}.");
    return changes;
  }

  /// <returns>An error message, or null if the values are valid</returns>
  public static string? ValidateTimer(string name, string calendar, string user, string command)
  {
    if (!NameRegex().IsMatch(name) || name.Contains('@')) return "The name may contain letters, digits and . _ - only.";
    if (!CalendarRegex().IsMatch(calendar)) return "Enter a schedule, e.g. daily or Mon..Fri 08:00.";
    if (!AccountName.IsValid(user)) return "Enter a valid user name.";
    return string.IsNullOrWhiteSpace(command) || command.Any(char.IsControl) ? "Enter a command in a single line." : null;
  }

  public async Task SaveTimerAsync(string timerName, IReadOnlyList<FileChange> changes, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Saving {Timer}", timerName);
    foreach (var change in changes)
      await _files.WriteAsync(change, "$s mkdir -p \"$(dirname \"$f\")\" || exit 1", cancellationToken);

    // A disabled timer stays disabled if only its schedule is changed
    var activate = changes.Any(c => c.Path == $"{UnitFolder}/{timerName}")
      ? $"$s systemctl enable --now -- {Quote(timerName)}"
      : $"if systemctl is-active --quiet -- {Quote(timerName)}; then $s systemctl restart -- {Quote(timerName)}; fi";
    await executor.ExecuteOrThrowAsync($"$s systemctl daemon-reload && {activate}", $"Failed to activate {timerName}",
      ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task SaveCronAsync(CronFile file, string newContent, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Saving {File}", file.DisplayName);
    if (file.IsSystemFile)
    {
      await _files.WriteAsync(new FileChange(file.Path, file.Content, newContent), cancellationToken: cancellationToken);
      return;
    }

    if (!AccountName.IsValid(file.User)) throw new ArgumentException("The name of the user is not valid.", nameof(file));

    // The user does not need root for the own crontab. The command crontab checks the content before it is used.
    await executor.ExecuteOrThrowAsync(
      $$"""
        if [ "$(id -un)" = {{Quote(file.User)}} ]; then c=crontab; else $s true || exit 1; c="$s crontab -u {{file.User}}"; fi
        h=$($c -l 2> /dev/null | sha256sum)
        [ "${h%% *}" = {{ConfigFileStore.GetHash(file.Content)}} ] || { echo 'The crontab was changed in the meantime. Refresh and try again.' >&2; exit 1; }
        t=$(mktemp) || exit 1
        trap 'rm -f "$t"' EXIT
        base64 -d > "$t" && $c - < "$t"
        """, $"Failed to save the {file.DisplayName}",
      ScriptOptions.RootOptional with { RequiredTool = "crontab", Input = ConfigFileStore.EncodeInput(newContent), IsSensitive = true }, cancellationToken);
  }

  public async Task<BackgroundJob> RunCronJobAsync(CronState state, CronJob job, CancellationToken cancellationToken = default)
  {
    if (!AccountName.IsValid(job.User)) throw new ArgumentException("The name of the user is not valid.", nameof(job));

    logger.LogInformation("Running a cron job of {User}", job.User);
    var script = CrontabEditor.GetRunScript(job);
    var isOwn = job.User == state.CurrentUser;
    return await new BackgroundJobRunner(executor).StartAsync(
      isOwn ? script : $"su -s /bin/sh -c {Quote(script)} -- {Quote(job.User)}",
      "Failed to run the job", asRoot: !isOwn, cancellationToken);
  }

  private static void CheckCalendarCharacters(string calendar)
  {
    if (!CalendarRegex().IsMatch(calendar)) throw new ArgumentException("Enter a schedule, e.g. daily or Mon..Fri 08:00.", nameof(calendar));
  }
}
