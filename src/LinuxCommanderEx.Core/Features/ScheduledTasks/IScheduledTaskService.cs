using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.ScheduledTasks;

/// <summary>
/// Service for the timers of systemd and the jobs of cron
/// </summary>
public interface IScheduledTaskService
{
  /// <returns>The timers; empty without systemd</returns>
  Task<IReadOnlyList<SystemdTimer>> GetTimersAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads the crontabs of all users and the files of the system. Without root, only what the user can read.
  /// </summary>
  Task<CronState> GetCronAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Starts the unit of a timer now, without waiting for its end
  /// </summary>
  Task RunTimerAsync(SystemdTimer timer, CancellationToken cancellationToken = default);

  /// <summary>
  /// Enables a timer and starts waiting, or the opposite
  /// </summary>
  Task SetTimerEnabledAsync(SystemdTimer timer, bool isEnabled, CancellationToken cancellationToken = default);

  /// <summary>
  /// Returns the next runs of a calendar expression of systemd. Fails if it is not valid.
  /// </summary>
  Task<string> CheckCalendarAsync(string calendar, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates the change for another schedule. The file of the distribution is not touched, as updates would replace it.
  /// </summary>
  Task<FileChange> CreateScheduleChangeAsync(SystemdTimer timer, string calendar, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates the files for a new timer and its service
  /// </summary>
  Task<IReadOnlyList<FileChange>> CreateTimerChangesAsync(string name, string calendar, string user, string command, CancellationToken cancellationToken = default);

  /// <summary>
  /// Writes the files of a timer and activates them
  /// </summary>
  Task SaveTimerAsync(string timerName, IReadOnlyList<FileChange> changes, CancellationToken cancellationToken = default);

  /// <summary>
  /// Writes a cron file. Fails if it was changed since it was read.
  /// </summary>
  Task SaveCronAsync(CronFile file, string newContent, CancellationToken cancellationToken = default);

  /// <summary>
  /// Runs the command of a cron job now
  /// </summary>
  Task<BackgroundJob> RunCronJobAsync(CronState state, CronJob job, CancellationToken cancellationToken = default);
}
