using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinuxCommanderEx.Tests.Features;

/// <summary>
/// Returns the output of the first entry whose text is part of the command, and records all commands
/// </summary>
internal class FakeExecutor() : CommandExecutorBase(NullLogger.Instance)
{
  private readonly List<(string CommandPart, CommandResult Result)> _results = new();

  public List<string> Commands { get; } = new();
  public List<string?> Inputs { get; } = new();

  public FakeExecutor Returns(string commandPart, string output)
  {
    _results.Add((commandPart, new CommandResult { StandardOutput = output }));
    return this;
  }

  public FakeExecutor Fails(string commandPart, string error)
  {
    _results.Add((commandPart, new CommandResult { ExitCode = 1, StandardError = error }));
    return this;
  }

  protected override Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken)
  {
    // Undo the quoting of sh -c '...' to compare with the script
    var script = command.Replace("'\\''", "'");
    Commands.Add(script);
    Inputs.Add(standardInput);
    return Task.FromResult(_results.FirstOrDefault(r => script.Contains(r.CommandPart)).Result ?? new CommandResult());
  }
}
