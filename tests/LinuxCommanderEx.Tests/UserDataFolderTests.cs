using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Themes;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests;

[TestFixture]
public class UserDataFolderTests
{
  private string _root = string.Empty;
  private string _user = string.Empty;
  private string _old1 = string.Empty;
  private string _old2 = string.Empty;

  [SetUp]
  public void SetUp()
  {
    _root = Directory.CreateTempSubdirectory("lcex").FullName;
    _user = Path.Combine(_root, "user");
    _old1 = Directory.CreateDirectory(Path.Combine(_root, "old1")).FullName;
    _old2 = Directory.CreateDirectory(Path.Combine(_root, "old2")).FullName;
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_root, recursive: true);

  [Test]
  public void Migrate_TakesOverOldData()
  {
    File.WriteAllText(Path.Combine(_old1, RemoteSystemConfigService.FileName), "systems 1");
    File.WriteAllText(Path.Combine(_old2, RemoteSystemConfigService.FileName), "systems 2");
    File.WriteAllText(Path.Combine(_old2, CustomThemeStore.FileName), "themes 2");
    WriteOldSettings(_old1, """{ "AppSettings": { "UseTestData": false } }""");
    WriteOldSettings(_old2, """{ "AppSettings": { "Theme": "Light", "StartupScenario": "users", "SshHost": "dummy" } }""");

    Migrate().Should().BeEmpty();

    ReadUserFile(RemoteSystemConfigService.FileName).Should().Be("systems 1");
    ReadUserFile(CustomThemeStore.FileName).Should().Be("themes 2");
    var settings = LoadUserSettings();
    settings["AppSettings:Theme"].Should().Be("Light");
    settings["AppSettings:StartupScenario"].Should().Be("users");
    settings["AppSettings:SshHost"].Should().BeNull("defaults must not be copied");
  }

  [Test]
  [Platform(Exclude = "Win", Reason = "Windows has no Unix file modes")]
  public void Migrate_RemoteSystems_OnlyOwnerHasAccess()
  {
    if (OperatingSystem.IsWindows()) return; // for the compiler

    var oldFile = Path.Combine(_old1, RemoteSystemConfigService.FileName);
    File.WriteAllText(oldFile, "systems");
    File.SetUnixFileMode(oldFile, (UnixFileMode)0b110_100_100);

    Migrate().Should().BeEmpty();

    File.GetUnixFileMode(Path.Combine(_user, RemoteSystemConfigService.FileName))
      .Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
  }

  [Test]
  public void Migrate_KeepsExistingUserFiles()
  {
    Directory.CreateDirectory(_user);
    foreach (var fileName in new[] { RemoteSystemConfigService.FileName, CustomThemeStore.FileName })
    {
      File.WriteAllText(Path.Combine(_user, fileName), "new");
      File.WriteAllText(Path.Combine(_old1, fileName), "old");
    }
    new AppSettingsStore(Path.Combine(_user, AppSettingsStore.FileName)).SaveTheme("Dark");
    WriteOldSettings(_old1, """{ "AppSettings": { "Theme": "Light" } }""");

    Migrate().Should().BeEmpty();

    ReadUserFile(RemoteSystemConfigService.FileName).Should().Be("new");
    ReadUserFile(CustomThemeStore.FileName).Should().Be("new");
    LoadUserSettings()["AppSettings:Theme"].Should().Be("Dark");
  }

  [Test]
  public void Migrate_NothingToTakeOver_CreatesNoFiles()
  {
    WriteOldSettings(_old1, """{ "AppSettings": { "Theme": "" } }""");

    Migrate().Should().BeEmpty();

    Directory.Exists(_user).Should().BeFalse();
  }

  [Test]
  public void Migrate_InvalidSettings_ReportsErrorAndCopiesOtherFiles()
  {
    WriteOldSettings(_old1, "{ broken");
    File.WriteAllText(Path.Combine(_old1, CustomThemeStore.FileName), "themes");

    Migrate().Should().ContainSingle().Which.Should().Contain(AppSettingsStore.FileName);

    ReadUserFile(CustomThemeStore.FileName).Should().Be("themes");
  }

  [Test]
  public void RemoteSystems_Save_CreatesMissingFolder()
  {
    var service = new RemoteSystemConfigService(Path.Combine(_user, RemoteSystemConfigService.FileName));

    service.Add(new RemoteSystemConfig { Name = "server", Host = "host" });

    service.GetByName("server").Should().NotBeNull();
  }

  private IReadOnlyList<string> Migrate() => UserDataFolder.Migrate(_user, _old1, _old2);

  private static void WriteOldSettings(string folder, string json) =>
    File.WriteAllText(Path.Combine(folder, AppSettingsStore.DefaultsFileName), json);

  private string ReadUserFile(string fileName) => File.ReadAllText(Path.Combine(_user, fileName));

  private IConfiguration LoadUserSettings() =>
    new ConfigurationBuilder().AddJsonFile(Path.Combine(_user, AppSettingsStore.FileName)).Build();
}
