namespace LinuxCommanderEx.Core.Features.Logs;

/// <summary>
/// Service for reading the journal of systemd.
/// Without root, only the entries the user may see are returned.
/// </summary>
public interface ILogService
{
  /// <summary>
  /// Searches the journal
  /// </summary>
  /// <returns>The entries, the newest ones at the end</returns>
  Task<IReadOnlyList<LogEntry>> GetEntriesAsync(LogQuery query, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads the entries that were added after another one
  /// </summary>
  /// <param name="query">The query; its period is ignored</param>
  /// <param name="cursor">The last known entry</param>
  /// <param name="cancellationToken">Cancels reading</param>
  Task<IReadOnlyList<LogEntry>> GetNewEntriesAsync(LogQuery query, string cursor, CancellationToken cancellationToken = default);
}
