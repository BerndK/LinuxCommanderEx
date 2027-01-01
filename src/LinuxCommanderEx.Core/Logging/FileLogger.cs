using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Logging;

/// <summary>
/// Custom file logger implementation
/// </summary>
public class FileLogger : ILogger
{
  private readonly string _categoryName;
  private readonly FileLoggerProvider _provider;

  public FileLogger(string categoryName, FileLoggerProvider provider)
  {
    _categoryName = categoryName;
    _provider = provider;
  }

  public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

  public bool IsEnabled(LogLevel logLevel) => 
    logLevel >= _provider.MinimumLevel;

  public void Log<TState>(
    LogLevel logLevel,
    EventId eventId,
    TState state,
    Exception? exception,
    Func<TState, Exception?, string> formatter)
  {
    if (!IsEnabled(logLevel))
    {
      return;
    }

    var message = FormatLogMessage(logLevel, _categoryName, eventId, state, exception, formatter);
    _provider.WriteLog(message);
  }

  /// <summary>
  /// Formats the log message with timestamp and log level
  /// </summary>
  private static string FormatLogMessage<TState>(
    LogLevel logLevel,
    string categoryName,
    EventId eventId,
    TState state,
    Exception? exception,
    Func<TState, Exception?, string> formatter)
  {
    var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
    var level = GetLogLevelString(logLevel);
    var message = formatter(state, exception);

    var logMessage = $"[{timestamp}] [{level}] {categoryName}: {message}";

    if (exception != null)
    {
      logMessage += Environment.NewLine + exception;
    }

    return logMessage;
  }

  /// <summary>
  /// Converts log level to string representation
  /// </summary>
  private static string GetLogLevelString(LogLevel logLevel) => logLevel switch
  {
    LogLevel.Trace => "TRACE",
    LogLevel.Debug => "DEBUG",
    LogLevel.Information => "INFO ",
    LogLevel.Warning => "WARN ",
    LogLevel.Error => "ERROR",
    LogLevel.Critical => "FATAL",
    _ => "UNKNOWN"
  };
}
