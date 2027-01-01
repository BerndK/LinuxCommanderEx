using System.Text;
using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class EnvironmentVariableServiceTests
{
  private readonly List<string> _writes = new();
  private EnvironmentVariableService _service = null!;
  private CommandResult _profileResult = null!;

  [SetUp]
  public void Setup()
  {
    _writes.Clear();
    _profileResult = Encoded("export EDITOR=vim\n");
    _service = new EnvironmentVariableService(new Executor(Execute), NullLogger<EnvironmentVariableService>.Instance);
  }

  private sealed class Executor(Func<string, CommandResult> execute) : CommandExecutorBase(NullLogger.Instance)
  {
    protected override Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken) =>
      Task.FromResult(execute(command));
  }

  private CommandResult Execute(string command)
  {
    if (command.Contains("mktemp"))
    {
      _writes.Add(command);
      return new CommandResult();
    }

    if (command.Contains("systemctl"))
    {
      _writes.Add(command);
      return new CommandResult();
    }

    if (command.Contains("env -0"))
    {
      Assert.That(command, Does.Not.Contain("LC_ALL").And.Not.Contain("PATH="), "would be shown as variables of the user");
      return Output($"noise\nLXC_ENV_START\n{Base64("LANG=C\0EDITOR=vim\0MULTI=a\nb\0_=env\0")}\nLXC_ENV_END\n");
    }

    if (command.Contains("for f in"))
      return Output("/root/.profile\n/root/.bashrc\n");
    if (command.Contains("/etc/environment"))
      return Encoded("LANG=\"C\"\n");
    return command.Contains("/root/.profile") ? _profileResult : Output("");
  }

  private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
  private static CommandResult Output(string text) => new() { StandardOutput = text };
  private static CommandResult Encoded(string text) => Output(Base64(text));

  [Test]
  public async Task GetAllAsync_ReturnsAllScopes()
  {
    var variables = await _service.GetAllAsync();

    Assert.That(variables.Select(v => (v.Scope, v.Name, v.Value)), Is.EqualTo(new[]
    {
      (EnvironmentVariableScope.System, "LANG", "C"),
      (EnvironmentVariableScope.User, "EDITOR", "vim"),
      (EnvironmentVariableScope.Session, "MULTI", "a\nb"),
    }));
  }

  [Test]
  public async Task AddAsync_User_AppendsToProfileWithoutSudo()
  {
    await _service.AddAsync(EnvironmentVariableScope.User, "A", "1");

    Assert.That(_writes.Single(), Does.Contain(Base64("export EDITOR=vim\nexport A=\"1\"\n")));
    Assert.That(_writes.Single(), Does.Contain("/root/.profile").And.Not.Contain("sudo"));
  }

  [Test]
  public async Task AddAsync_System_AppendsToEtcEnvironmentWithSudo()
  {
    await _service.AddAsync(EnvironmentVariableScope.System, "A", "1");

    Assert.That(_writes.Single(), Does.Contain(Base64("LANG=\"C\"\nA=\"1\"\n")));
    Assert.That(_writes.Single(), Does.Contain("/etc/environment").And.Contain("sudo -n"));
  }

  [Test]
  public void AddAsync_ExistingName_Throws()
  {
    Assert.ThrowsAsync<InvalidOperationException>(() => _service.AddAsync(EnvironmentVariableScope.User, "EDITOR", "x"));
    Assert.That(_writes, Is.Empty);
  }

  [Test]
  public void AddAsync_UnreadableFile_WritesNothing()
  {
    _profileResult = new CommandResult { ExitCode = 1, StandardError = "Permission denied" };

    var ex = Assert.ThrowsAsync<CommandException>(() => _service.AddAsync(EnvironmentVariableScope.User, "A", "1"));

    Assert.That(ex!.Message, Does.Contain("Permission denied"));
    Assert.That(_writes, Is.Empty);
  }

  [Test]
  public async Task GetAllAsync_ComparesWithCurrentEnvironment()
  {
    _profileResult = Encoded("export EDITOR=nano\nexport NEW=1\nexport TTY=$(tty)\n");

    var states = (await _service.GetAllAsync()).ToDictionary(v => v.Name, v => v.State);

    Assert.That(states["LANG"], Is.EqualTo(EnvironmentVariableState.Matches));
    Assert.That(states["EDITOR"], Is.EqualTo(EnvironmentVariableState.Differs));
    Assert.That(states["NEW"], Is.EqualTo(EnvironmentVariableState.NotSet));
    Assert.That(states["TTY"], Is.EqualTo(EnvironmentVariableState.Unknown));
  }

  [Test]
  public async Task ApplyToServicesAsync_System_UsesLiteralValueAndSudo()
  {
    await _service.ApplyToServicesAsync(EnvironmentVariableScope.System, "A", "$LANG x");

    Assert.That(_writes.Single(), Does.Contain("set-environment").And.Contain("A=$LANG x").And.Contain("sudo -n"));
    Assert.That(_writes.Single(), Does.Not.Contain("--user"));
  }

  [Test]
  public async Task ApplyToServicesAsync_User_ExpandsReferences()
  {
    await _service.ApplyToServicesAsync(EnvironmentVariableScope.User, "A", @"$LANG \$x");

    Assert.That(_writes.Single(), Does.Contain("systemctl --user set-environment").And.Contain("A=C $x"));
    Assert.That(_writes.Single(), Does.Not.Contain("sudo"));
  }

  [Test]
  public async Task ApplyToServicesAsync_NullValue_Unsets()
  {
    await _service.ApplyToServicesAsync(EnvironmentVariableScope.User, "A", null);

    Assert.That(_writes.Single(), Does.Contain("systemctl --user unset-environment A"));
  }

  [Test]
  public async Task DeleteAsync_SessionVariable_Throws()
  {
    var variable = (await _service.GetAllAsync()).Single(v => v.Scope == EnvironmentVariableScope.Session);

    Assert.ThrowsAsync<InvalidOperationException>(() => _service.DeleteAsync(variable));
  }
}
