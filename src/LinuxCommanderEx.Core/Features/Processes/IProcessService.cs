namespace LinuxCommanderEx.Core.Features.Processes;

/// <summary>
/// Service for showing and controlling processes
/// </summary>
public interface IProcessService
{
  Task<ProcessSnapshot> GetProcessesAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Sends a signal. Fails if the process has ended, also if its number belongs to another one now.
  /// </summary>
  Task SendSignalAsync(LinuxProcess process, ProcessSignal signal, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes the priority
  /// </summary>
  /// <param name="process">The process</param>
  /// <param name="nice">From -20 (highest) to 19. Values below the current one need root.</param>
  /// <param name="cancellationToken">Cancels waiting</param>
  Task SetNiceAsync(LinuxProcess process, int nice, CancellationToken cancellationToken = default);
}
