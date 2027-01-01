using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class ShellHelperTests
{
  [TestCase("", "''")]
  [TestCase("a b", "'a b'")]
  [TestCase("x; rm -rf / #", "'x; rm -rf / #'")]
  [TestCase("$(reboot) `reboot` \"", "'$(reboot) `reboot` \"'")]
  [TestCase("it's", @"'it'\''s'")]
  [TestCase("'; reboot; '", @"''\''; reboot; '\'''")]
  [TestCase("a\nb", "'a\nb'")]
  public void Quote_KeepsValueAsSingleArgument(string value, string expected) =>
    ShellHelper.Quote(value).Should().Be(expected);
}
