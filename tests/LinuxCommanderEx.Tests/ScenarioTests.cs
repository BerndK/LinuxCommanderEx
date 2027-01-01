using FluentAssertions;
using LinuxCommanderEx.Core.Scenarios;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests;

[TestFixture]
public class ScenarioTests
{
  private ScenarioRegistry _registry = null!;

  [SetUp]
  public void SetUp()
  {
    _registry = new ScenarioRegistry();
    _registry.Add(Create("folders"));
    _registry.Add(Create("dashboard"));
    _registry.Add(Create("settings", ScenarioGroup.Settings));
  }

  [Test]
  public void Add_DuplicateId_Throws()
  {
    var act = () => _registry.Add(Create("DASHBOARD"));

    act.Should().Throw<ArgumentException>();
  }

  [TestCase("folders", "folders")]
  [TestCase("FOLDERS", "folders")]
  [TestCase(null, "dashboard")]
  [TestCase("", "dashboard")]
  [TestCase("removed", "dashboard")]
  [TestCase("settings", "dashboard")]
  public void Configured_FallsBackToDefault(string? configuredId, string expectedId)
  {
    var startup = new StartupScenario(_registry, configuredId);

    startup.Configured.Id.Should().Be(expectedId);
    startup.Current.Should().Be(startup.Configured);
  }

  [Test]
  public void Override_ChangesOnlyCurrent()
  {
    var startup = new StartupScenario(_registry, "folders");

    startup.Override("DashBoard");

    startup.Current.Id.Should().Be("dashboard");
    startup.Configured.Id.Should().Be("folders");
  }

  [TestCase("unknown")]
  [TestCase("settings")]
  public void Override_NotAvailable_ThrowsWithAvailableIds(string id)
  {
    var act = () => new StartupScenario(_registry, null).Override(id);

    act.Should().Throw<ArgumentException>().WithMessage($"*'{id}'*folders, dashboard");
  }

  [Test]
  public void SetConfigured_ReplacesOverrideOnlyIfChanged()
  {
    var startup = new StartupScenario(_registry, "folders");
    startup.Override("dashboard");

    startup.SetConfigured(startup.Configured);
    startup.Current.Id.Should().Be("dashboard");

    startup.SetConfigured(_registry.FindStartupCandidate("dashboard")!);
    startup.Override("folders");
    startup.SetConfigured(_registry.FindStartupCandidate("folders")!);
    startup.Current.Id.Should().Be("folders");
    startup.Configured.Id.Should().Be("folders");
  }

  [Test]
  public void DisplayName_HasNoHotKeyMarker() =>
    new Scenario("x", "S_ystem Info", "", typeof(object), ScenarioGroup.Main).DisplayName.Should().Be("System Info");

  private static Scenario Create(string id, ScenarioGroup group = ScenarioGroup.Main) =>
    new(id, id, "", typeof(object), group);
}
