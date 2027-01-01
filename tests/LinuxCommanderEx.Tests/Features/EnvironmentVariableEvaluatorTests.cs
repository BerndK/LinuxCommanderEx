using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class EnvironmentVariableEvaluatorTests
{
  private static readonly Dictionary<string, string> Environment = new()
  {
    ["HOME"] = "/root",
    ["PATH"] = "/root/bin:/usr/bin",
    ["A"] = "x",
  };

  private static EnvironmentVariableState GetState(string name, string value, EnvironmentFileFormat format, bool interactive = false) =>
    EnvironmentVariableEvaluator.GetState(new EnvironmentVariable
    {
      Name = name,
      Value = value,
      Scope = EnvironmentVariableScope.User,
      File = new EnvironmentFile("/f", EnvironmentVariableScope.User, format, interactive),
      IsEditable = true
    }, Environment);

  [TestCase("PATH", "$HOME/bin:$PATH", EnvironmentVariableState.Matches)]
  [TestCase("PATH", "${HOME}/bin:/usr/bin", EnvironmentVariableState.Matches)]
  [TestCase("PATH", "/opt/bin:$PATH", EnvironmentVariableState.Differs)]
  [TestCase("PATH", "$PATH:/opt", EnvironmentVariableState.Differs)]
  [TestCase("A", "x", EnvironmentVariableState.Matches)]
  [TestCase("B", "x", EnvironmentVariableState.NotSet)]
  public void GetState_Shell(string name, string value, EnvironmentVariableState expected)
  {
    Assert.That(GetState(name, value, EnvironmentFileFormat.Shell), Is.EqualTo(expected));
  }

  [Test]
  public void GetState_Pam_DoesNotExpand()
  {
    Assert.That(GetState("PATH", "$HOME/bin:/usr/bin", EnvironmentFileFormat.PamEnvironment), Is.EqualTo(EnvironmentVariableState.Differs));
  }

  [Test]
  public void GetState_InteractiveOnly_ReportsNoFalseDifference()
  {
    Assert.That(GetState("B", "x", EnvironmentFileFormat.Shell, true), Is.EqualTo(EnvironmentVariableState.Unknown));
    Assert.That(GetState("A", "x", EnvironmentFileFormat.Shell, true), Is.EqualTo(EnvironmentVariableState.Matches));
  }

  [TestCase("$HOME/bin:$PATH", "/root/bin:/usr/bin")] // already applied: not twice
  [TestCase("/opt:$PATH", "/opt:/root/bin:/usr/bin")]
  public void Resolve_SelfReference(string value, string expected)
  {
    Assert.That(EnvironmentVariableEvaluator.Resolve("PATH", value, EnvironmentFileFormat.Shell, Environment), Is.EqualTo(expected));
  }

  [Test]
  public void CreateExportCommand_QuotesByScope()
  {
    Assert.That(EnvironmentVariableEvaluator.CreateExportCommand(EnvironmentVariableScope.User, "A", "$HOME \"x\""),
      Is.EqualTo("export A=\"$HOME \\\"x\\\"\""));
    Assert.That(EnvironmentVariableEvaluator.CreateExportCommand(EnvironmentVariableScope.System, "A", "$HOME it's"),
      Is.EqualTo("export A='$HOME it'\\''s'"));
  }
}
