namespace LinuxCommanderEx.Core.Features.ScheduledTasks;

/// <summary>
/// A timer of systemd. Texts are empty if they are not known.
/// </summary>
/// <param name="Name">Name of the unit, e.g. logrotate.timer</param>
/// <param name="Activates">The unit that is started, usually a service</param>
/// <param name="Schedule">The definition, e.g. OnCalendar=daily</param>
/// <param name="NextRun">When it runs next</param>
/// <param name="LastRun">When it has run</param>
/// <param name="EnabledState">Whether it starts at boot, e.g. enabled or static</param>
/// <param name="IsActive">Whether it is waiting for the next run</param>
/// <param name="Description">Description</param>
public record SystemdTimer(string Name, string Activates, string Schedule, string NextRun, string LastRun, string EnabledState, bool IsActive, string Description)
{
  /// <summary>The value of the only calendar expression, or null if the schedule is another one</summary>
  public string? Calendar => Schedule.StartsWith("OnCalendar=") && !Schedule.Contains(", On") ? Schedule["OnCalendar=".Length..] : null;
}

/// <summary>
/// A file with cron jobs
/// </summary>
/// <param name="Path">Path of a system file, or empty for the crontab of a user</param>
/// <param name="User">The user of a crontab, or empty for a system file, where each job has a user</param>
/// <param name="Content">The content</param>
public record CronFile(string Path, string User, string Content)
{
  public bool IsSystemFile => Path.Length > 0;

  public string DisplayName => IsSystemFile ? Path : $"crontab of {User}";
}

/// <summary>
/// A line of a cron file that starts a command
/// </summary>
/// <param name="File">The file that contains it</param>
/// <param name="LineIndex">Index of the line</param>
/// <param name="Line">The complete line</param>
/// <param name="Schedule">Five fields, or a name like @daily</param>
/// <param name="User">The user that runs it</param>
/// <param name="Command">The command</param>
public record CronJob(CronFile File, int LineIndex, string Line, string Schedule, string User, string Command);

/// <param name="Files">The files; only those that can be read</param>
/// <param name="CurrentUser">The user of this application on the managed system</param>
/// <param name="Users">All users that may have a crontab</param>
public record CronState(IReadOnlyList<CronFile> Files, string CurrentUser, IReadOnlyList<string> Users)
{
  public IReadOnlyList<CronJob> Jobs { get; } = Files.SelectMany(CrontabEditor.GetJobs).ToList();
}
