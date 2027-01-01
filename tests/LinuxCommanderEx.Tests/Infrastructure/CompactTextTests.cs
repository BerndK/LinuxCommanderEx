using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class CompactTextTests
{
  [TestCase(0, "0 B")]
  [TestCase(10, "10 B")]
  [TestCase(1023, "1023 B")]
  [TestCase(1024, "1 K")]
  [TestCase(102_502, "100.1 K")]
  [TestCase(1_258_291, "1.2 M")]
  [TestCase(1_048_575, "1 M")]
  [TestCase(5L << 30, "5 G")]
  [TestCase(3L << 40, "3 T")]
  [TestCase(long.MaxValue, "8 E")]
  public void Size(long bytes, string expected) => CompactText.FormatSize(bytes).Should().Be(expected);

  [Test]
  public void Size_FitsIntoTheColumn() =>
    CompactText.FormatSize((long)(1023.9 * 1024)).Should().Be("1023.9 K").And.HaveLength(CompactText.SizeLength);

  [TestCase("2024-09-01 12:20", "Sep  1 12:20")]
  [TestCase("2025-01-11 01:20", "Jan 11  1:20")]
  [TestCase("2024-06-15 12:01", "Jun 15 12:01")]
  [TestCase("2024-06-15 12:00", "Jun 15  2024")]
  [TestCase("2023-09-01 12:20", "Sep  1  2023")]
  [TestCase("2025-06-15 12:05", "Jun 15 12:05")]
  [TestCase("2026-01-01 00:00", "Jan  1  2026")]
  public void Date(string date, string expected) =>
    CompactText.FormatDate(DateTime.Parse(date), new DateTime(2025, 6, 15, 12, 0, 0)).Should().Be(expected).And.HaveLength(CompactText.DateLength);
}
