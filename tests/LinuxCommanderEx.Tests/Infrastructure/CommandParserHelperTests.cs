using NUnit.Framework;
using LinuxCommanderEx.Core.Infrastructure;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class CommandParserHelperTests
{
  [Test]
  public void ParseLines_WithValidRegex_ReturnsObjects()
  {
    // Arrange
    var output = "user1:x:1000:1000:User One:/home/user1:/bin/bash\n" +
                "user2:x:1001:1001:User Two:/home/user2:/bin/bash";
    var pattern = @"^(?<Username>[^:]+):x:(?<Uid>[^:]+):(?<Gid>[^:]+):(?<FullName>[^:]*):(?<HomeDirectory>[^:]+):(?<Shell>.+)$";

    // Act
    var results = CommandParserHelper.ParseLines<TestUser>(output, pattern);

    // Assert
    Assert.That(results, Has.Count.EqualTo(2));
    Assert.That(results[0].Username, Is.EqualTo("user1"));
    Assert.That(results[0].Uid, Is.EqualTo("1000"));
    Assert.That(results[1].Username, Is.EqualTo("user2"));
  }

  [Test]
  public void ParseLines_WithCustomParser_ReturnsObjects()
  {
    // Arrange
    var output = "line1\nline2\nline3";
    TestLine? Parser(string line) => new TestLine { Content = line };

    // Act
    var results = CommandParserHelper.ParseLines(output, Parser);

    // Assert
    Assert.That(results, Has.Count.EqualTo(3));
    Assert.That(results[0].Content, Is.EqualTo("line1"));
  }

  [Test]
  public void ParseSingle_WithValidPattern_ReturnsObject()
  {
    // Arrange
    var output = "Hostname: test-server";
    var pattern = @"Hostname:\s+(?<Value>.+)";

    // Act
    var result = CommandParserHelper.ParseSingle<TestValue>(output, pattern);

    // Assert
    Assert.That(result, Is.Not.Null);
    Assert.That(result!.Value, Is.EqualTo("test-server"));
  }

  [Test]
  public void ParseLinesToDictionary_WithValidPattern_ReturnsDictionaries()
  {
    // Arrange
    var output = "user1:1000\nuser2:1001";
    var pattern = @"^(?<Username>[^:]+):(?<Uid>.+)$";

    // Act
    var results = CommandParserHelper.ParseLinesToDictionary(output, pattern);

    // Assert
    Assert.That(results, Has.Count.EqualTo(2));
    Assert.That(results[0]["Username"], Is.EqualTo("user1"));
    Assert.That(results[0]["Uid"], Is.EqualTo("1000"));
  }

  private class TestUser
  {
    public string Username { get; set; } = string.Empty;
    public string Uid { get; set; } = string.Empty;
    public string Gid { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string HomeDirectory { get; set; } = string.Empty;
    public string Shell { get; set; } = string.Empty;
  }

  private class TestLine
  {
    public string Content { get; set; } = string.Empty;
  }

  private class TestValue
  {
    public string Value { get; set; } = string.Empty;
  }
}
