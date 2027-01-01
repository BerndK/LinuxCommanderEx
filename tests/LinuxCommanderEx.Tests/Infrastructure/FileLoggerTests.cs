using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class FileLoggerTests
{
  private string _directory = string.Empty;

  [SetUp]
  public void SetUp() => _directory = Directory.CreateTempSubdirectory("lcex").FullName;

  [TearDown]
  public void TearDown() => Directory.Delete(_directory, recursive: true);

  [Test]
  public void LogLevels_AreTakenFromConfiguration()
  {
    var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
      ["LogLevel:Default"] = "Warning",
      ["LogLevel:App.Ssh"] = "Debug",
    }).Build();

    using (var factory = LoggerFactory.Create(builder => builder
             .AddFileLogger(new LoggingSettings { Directory = _directory })
             .AddConfiguration(configuration)))
    {
      factory.CreateLogger("App.Other").LogInformation("other info");
      factory.CreateLogger("App.Other").LogWarning("other warning");
      factory.CreateLogger("App.Ssh").LogDebug("ssh debug");
      factory.CreateLogger("App.Ssh").LogTrace("ssh trace");
    }

    var log = File.ReadAllText(Directory.GetFiles(_directory).Single());
    log.Should().Contain("other warning").And.Contain("ssh debug")
      .And.NotContain("other info").And.NotContain("ssh trace");
  }

  [Test]
  public void MaxFiles_RemovesOldLogFiles([Values(0, 1, 2)] int maxFiles)
  {
    for (var i = 1; i <= 3; i++)
    {
      var file = Path.Combine(_directory, $"linuxcommander_2020010{i}_000000.log");
      File.WriteAllText(file, "old");
      File.SetCreationTime(file, new DateTime(2020, 1, i));
    }

    using (var factory = LoggerFactory.Create(builder => builder
             .AddFileLogger(new LoggingSettings { Directory = _directory, MaxFiles = maxFiles })))
      factory.CreateLogger("App").LogInformation("new");

    var files = Directory.GetFiles(_directory);
    files.Should().HaveCount(Math.Max(1, maxFiles));
    files.Select(File.ReadAllText).Should().ContainSingle(text => text.Contains("new"));
  }

  [Test]
  public void ResolveDirectory_ReplacesPlaceholders()
  {
    var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    FileLoggerExtensions.ResolveDirectory("").Should().Be(Path.Combine(userProfile, ".linuxcommander", "logs"));
    FileLoggerExtensions.ResolveDirectory("~/mylogs").Should().Be(Path.Combine(userProfile, "mylogs"));
    FileLoggerExtensions.ResolveDirectory("mylogs").Should().Be(Path.GetFullPath("mylogs"));
  }
}
