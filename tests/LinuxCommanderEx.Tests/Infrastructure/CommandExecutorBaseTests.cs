using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tests.Features;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class CommandExecutorBaseTests
{
  private FakeExecutor _executor = null!;

  [SetUp]
  public void Setup() => _executor = new FakeExecutor();

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [TestCase(RootAccess.None, false, false)]
  [TestCase(RootAccess.Optional, true, true)]
  [TestCase(RootAccess.Required, true, false)]
  public async Task ExecuteOrThrowAsync_Root_DefinesPrefix(RootAccess root, bool usesSudo, bool hasFallback)
  {
    await _executor.ExecuteOrThrowAsync("$s id", "Failed", new ScriptOptions { Root = root });

    var command = _executor.Commands.Single();
    Assert.That(command.Contains("s='sudo -n'"), Is.EqualTo(usesSudo));
    Assert.That(command.Contains("$s true 2> /dev/null || s="), Is.EqualTo(hasFallback));
    Assert.That(command, Does.StartWith("sh -c '").And.Contain("LC_ALL=C.UTF-8").And.EndWith("$s id'"));
  }

  [Test]
  public async Task ExecuteOrThrowAsync_KeepsEnvironment_SetsNothing()
  {
    await _executor.ExecuteOrThrowAsync("env", "Failed", new ScriptOptions { KeepsEnvironment = true });

    Assert.That(_executor.Commands.Single(), Does.Not.Contain("LC_ALL").And.Not.Contain("PATH"));
  }

  [Test]
  public async Task ExecuteOrThrowAsync_PassesInputAndTool()
  {
    await _executor.ExecuteOrThrowAsync("cat", "Failed", new ScriptOptions { Input = "text", RequiredTool = "btrfs" });

    Assert.That(_executor.Inputs.Single(), Is.EqualTo("text"));
    Assert.That(_executor.Commands.Single(), Does.Contain("command -v btrfs").And.Not.Contain("text"));
  }

  [Test]
  public async Task Failure_IsReturnedOrThrownWithResult()
  {
    _executor.Fails("x", "broken");

    var result = await _executor.ExecuteAsync("x");
    Assert.That((result.IsSuccess, result.StandardError), Is.EqualTo((false, "broken")));
    Assert.That(_executor.Commands.Single(), Does.Contain("LC_ALL=C.UTF-8"));

    var ex = Assert.ThrowsAsync<CommandException>(() => _executor.ExecuteOrThrowAsync("x", "Failed to do x"));
    Assert.That(ex!.Message, Is.EqualTo("Failed to do x:\nbroken"));
    Assert.That((ex.Result.ExitCode, ex.Result.StandardError), Is.EqualTo((1, "broken")));
  }

  [Test]
  public void ExecuteAndParseAsync_Failure_Throws()
  {
    _executor.Fails("x", "broken");

    var ex = Assert.ThrowsAsync<CommandException>(() => _executor.ExecuteAndParseAsync("x", line => line, "Failed to read x"));

    Assert.That(ex!.Message, Does.Contain("Failed to read x").And.Contain("broken"));
  }

  [Test]
  public async Task RawMethods_DoNotChangeCommandAndReturnFailure()
  {
    _executor.Fails("x", "broken");

    Assert.That((await _executor.ExecuteRawAsync("x")).StandardError, Is.EqualTo("broken"));
    Assert.That(await _executor.ExecuteAndParseRawAsync("x", line => line), Is.Null);
    Assert.That(_executor.Commands, Is.EqualTo(new[] { "x", "x" }));
  }

  [TestCase(true)]
  [TestCase(false)]
  public async Task ExecuteOrThrowAsync_Sensitive_IsNotLogged(bool isSensitive)
  {
    var logger = new ListLogger();
    var executor = new EchoExecutor(logger);

    await executor.ExecuteOrThrowAsync("script-text", "Failed", new ScriptOptions { Input = "input-text", IsSensitive = isSensitive });

    var log = string.Join('\n', logger.Messages);
    Assert.That(log.Contains("script-text"), Is.EqualTo(!isSensitive));
    Assert.That(log.Contains("output-text"), Is.EqualTo(!isSensitive));
    Assert.That(log, Does.Not.Contain("input-text"));
  }

  private sealed class EchoExecutor(ILogger logger) : CommandExecutorBase(logger)
  {
    protected override Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken) =>
      Task.FromResult(new CommandResult { StandardOutput = "output-text" });
  }

  private sealed class ListLogger : ILogger
  {
    public List<string> Messages { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
      Messages.Add(formatter(state, exception));
  }
}
