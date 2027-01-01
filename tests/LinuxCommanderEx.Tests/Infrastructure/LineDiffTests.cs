using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class LineDiffTests
{
  [TestCase("a\nb\n", "a\nb\n", "")]
  [TestCase("", "a\n", "+1a")]
  [TestCase("a\nb\nc\n", "a\nx\nc\n", "-2b +2x")]
  [TestCase("a\nb\nc\nd\n", "b\nc\ny\nd\n", "-1a +3y")]
  public void Compare_ReturnsChangedLines(string oldText, string newText, string expected) =>
    Assert.That(string.Join(' ', LineDiff.Compare(oldText, newText).Select(l => $"{(l.IsAdded ? '+' : '-')}{l.LineNumber}{l.Text}")),
      Is.EqualTo(expected));
}
