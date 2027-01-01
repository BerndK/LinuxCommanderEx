using System.Text.Json.Nodes;
using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests;

[TestFixture]
public class AppSettingsStoreTests
{
  private string _directory = string.Empty;
  private string _filePath = string.Empty;

  [SetUp]
  public void SetUp()
  {
    _directory = Directory.CreateTempSubdirectory("lcex").FullName;
    _filePath = Path.Combine(_directory, AppSettingsStore.FileName);
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_directory, recursive: true);

  [Test]
  public void Save_KeepsOtherSettings()
  {
    File.WriteAllText(_filePath, """
      {
        // comment
        "AppSettings": { "UseTestData": true, "Theme": "Dark" },
        "Logging": { "LogLevel": { "Default": "Information" } },
      }
      """);

    var store = new AppSettingsStore(_filePath);
    store.SaveTheme("Anders");
    store.SaveStartupScenario("systemInfo");

    var root = Load();
    root["AppSettings"]!["Theme"]!.GetValue<string>().Should().Be("Anders");
    root["AppSettings"]!["StartupScenario"]!.GetValue<string>().Should().Be("systemInfo");
    root["AppSettings"]!["UseTestData"]!.GetValue<bool>().Should().BeTrue();
    root["Logging"]!["LogLevel"]!["Default"]!.GetValue<string>().Should().Be("Information");
    Directory.GetFiles(_directory).Should().ContainSingle();
  }

  [Test]
  public void Save_ReplacesKeyWithDifferentCasing()
  {
    File.WriteAllText(_filePath, """{ "appSettings": { "theme": "Dark" } }""");

    new AppSettingsStore(_filePath).SaveTheme("Light");

    var root = Load();
    root.Should().ContainSingle();
    root.Single().Value!.AsObject().Should().ContainSingle(p => p.Key.ToLower() == "theme")
      .Which.Value!.GetValue<string>().Should().Be("Light");
  }

  [Test]
  public void Save_CreatesMissingFile()
  {
    new AppSettingsStore(_filePath).SaveTheme("Light");

    Load()["AppSettings"]!["Theme"]!.GetValue<string>().Should().Be("Light");
  }

  [Test]
  public void Save_InvalidFile_ThrowsAndLeavesFileUntouched()
  {
    File.WriteAllText(_filePath, "{ broken");

    var act = () => new AppSettingsStore(_filePath).SaveTheme("Light");

    act.Should().Throw<System.Text.Json.JsonException>();
    File.ReadAllText(_filePath).Should().Be("{ broken");
  }

  private JsonObject Load() => JsonNode.Parse(File.ReadAllText(_filePath))!.AsObject();
}
