using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Executes commands using test data instead of real system commands
/// </summary>
public class TestDataCommandExecutor : CommandExecutorBase
{
  private readonly ILogger<TestDataCommandExecutor> _logger;
  private readonly Dictionary<string, string> _testData;

  public TestDataCommandExecutor(ILogger<TestDataCommandExecutor> logger, Dictionary<string, string> testData) : base(logger)
  {
    _logger = logger;
    _testData = testData;
  }

  // The keys of the test data are the scripts themselves
  protected override string CreateCommand(string script, ScriptOptions options) => script;

  protected override async Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken)
  {
    var output = GetTestDataForCommand(command);
    var result = new CommandResult
    {
      ExitCode = 0,
      StandardOutput = output,
      StandardError = string.Empty
    };

    return await Task.FromResult(result);
  }

  //public Task<CommandResult> ExecuteAsync(string command, CancellationToken cancellationToken = default)
  //{
  //  _logger.LogDebug("Executing test command: {Command}", command);

  //  var output = GetTestDataForCommand(command);
  //  var result = new CommandResult
  //  {
  //    ExitCode = 0,
  //    StandardOutput = output,
  //    StandardError = string.Empty
  //  };

  //  return Task.FromResult(result);
  //}

  //public Task<List<T>?> ExecuteAndParseAsync<T>(
  //  string command,
  //  string linePattern,
  //  CancellationToken cancellationToken = default) where T : new()
  //{
  //  var output = GetTestDataForCommand(command);
  //  var results = CommandParserHelper.ParseLines<T>(output, linePattern);
  //  return Task.FromResult(results);
  //}

  //public Task<List<T>?> ExecuteAndParseAsync<T>(
  //  string command,
  //  Func<string, T?> lineParser,
  //  CancellationToken cancellationToken = default)
  //{
  //  var output = GetTestDataForCommand(command);
  //  var results = CommandParserHelper.ParseLines(output, lineParser);
  //  return Task.FromResult(results);
  //}

  //public Task<T?> ExecuteAndParseSingleAsync<T>(
  //  string command,
  //  string pattern,
  //  CancellationToken cancellationToken = default) where T : new()
  //{
  //  var output = GetTestDataForCommand(command);
  //  var result = CommandParserHelper.ParseSingle<T>(output, pattern);
  //  return Task.FromResult(result);
  //}

  //public Task<List<Dictionary<string, string>>> ExecuteAndParseToDictionaryAsync(
  //  string command,
  //  string linePattern,
  //  CancellationToken cancellationToken = default)
  //{
  //  var output = GetTestDataForCommand(command);
  //  var results = CommandParserHelper.ParseLinesToDictionary(output, linePattern);
  //  return Task.FromResult(results);
  //}

  /// <summary>
  /// Gets test data for a command
  /// </summary>
  private string GetTestDataForCommand(string command)
  {
    // Try exact match first
    if (_testData.TryGetValue(command, out var data))
    {
      return data;
    }

    // Try matching by command prefix
    foreach (var kvp in _testData)
    {
      if (command.StartsWith(kvp.Key, StringComparison.OrdinalIgnoreCase))
      {
        return kvp.Value;
      }
    }

    _logger.LogWarning("No test data found for command: {Command}", command);
    return string.Empty;
  }
}
