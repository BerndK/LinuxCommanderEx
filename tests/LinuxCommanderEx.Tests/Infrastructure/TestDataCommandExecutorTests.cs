using NUnit.Framework;
using Moq;
using Microsoft.Extensions.Logging;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class TestDataCommandExecutorTests
{
  private Mock<ILogger<TestDataCommandExecutor>>? _loggerMock;
  private Dictionary<string, string>? _testData;
  private TestDataCommandExecutor? _executor;

  [SetUp]
  public void Setup()
  {
    _loggerMock = new Mock<ILogger<TestDataCommandExecutor>>();
    _testData = new Dictionary<string, string>
    {
      ["hostname"] = "test-server",
      ["uptime"] = "up 5 days"
    };
    _executor = new TestDataCommandExecutor(_loggerMock.Object, _testData);
  }

  [TearDown]
  public void TearDown() => _executor?.Dispose();

  [Test]
  public async Task ExecuteRawAsync_WithExactMatch_ReturnsData()
  {
    // Act
    var result = await _executor!.ExecuteRawAsync("hostname");

    // Assert
    Assert.That(result.IsSuccess, Is.True);
    Assert.That(result.StandardOutput, Is.EqualTo("test-server"));
  }

  [Test]
  public async Task ExecuteRawAsync_WithPrefixMatch_ReturnsData()
  {
    // Act
    var result = await _executor!.ExecuteRawAsync("hostname -f");

    // Assert
    Assert.That(result.IsSuccess, Is.True);
    Assert.That(result.StandardOutput, Is.EqualTo("test-server"));
  }

  [Test]
  public async Task ExecuteOrThrowAsync_FindsScriptWithoutWrapper()
  {
    Assert.That(await _executor!.ExecuteOrThrowAsync("hostname", "Failed"), Is.EqualTo("test-server"));
  }

  [Test]
  public async Task ExecuteRawAsync_WithNoMatch_ReturnsEmpty()
  {
    // Act
    var result = await _executor!.ExecuteRawAsync("unknown-command");

    // Assert
    Assert.That(result.IsSuccess, Is.True);
    Assert.That(result.StandardOutput, Is.Empty);
  }
}
