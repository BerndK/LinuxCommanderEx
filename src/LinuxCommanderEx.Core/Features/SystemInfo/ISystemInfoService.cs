namespace LinuxCommanderEx.Core.Features.SystemInfo;

/// <summary>
/// Service interface for system information operations
/// </summary>
public interface ISystemInfoService
{
  /// <summary>
  /// Retrieves system information
  /// </summary>
  /// <param name="onProgress">Called with the incomplete data each time another part has been loaded,
  /// see <see cref="SystemInfoData.LoadedParts"/></param>
  /// <param name="cancellationToken">Cancels waiting for the information</param>
  Task<SystemInfoData> GetSystemInfoAsync(Action<SystemInfoData>? onProgress = null, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads only the name of the distribution including its version, e.g. "Debian GNU/Linux 12 (bookworm)"
  /// </summary>
  /// <exception cref="Infrastructure.CommandException">The distribution is unknown</exception>
  Task<string> GetDistributionAsync(CancellationToken cancellationToken = default);
}
