using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Logging;

/// <summary>
/// Extension methods for adding file logger
/// </summary>
public static class FileLoggerExtensions
{
  /// <summary>
  /// Adds file logging to the logger factory.
  /// The log levels are controlled by the filters of the <paramref name="builder"/>.
  /// </summary>
  public static ILoggingBuilder AddFileLogger(this ILoggingBuilder builder, LoggingSettings settings)
  {
    // Created by the container, so that it is also disposed there and the log file gets closed.
    // At least one file of 1 MB: with 0 files, the log file in use would be cleaned up as well
    builder.Services.AddSingleton<ILoggerProvider>(_ => new FileLoggerProvider(
      ResolveDirectory(settings.Directory),
      Math.Max(1, settings.MaxFiles),
      Math.Max(1, settings.MaxFileSizeMB),
      LogLevel.Trace));
    return builder;
  }

  /// <summary>
  /// Returns the full path of the log directory. A leading ~ and environment variables (%NAME%) are replaced.
  /// </summary>
  public static string ResolveDirectory(string? directory) => string.IsNullOrWhiteSpace(directory)
    ? Path.Combine(UserDataFolder.DefaultPath, "logs")
    : UserPath.Resolve(directory);
}
