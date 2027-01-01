using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class CellValueComparerTests
{
  [Test]
  public void Sorts_numbers_by_value() => Sort(1000, 9, -1).Should().Equal(-1, 9, 1000);

  [Test]
  public void Sorts_sizes_by_bytes() =>
    Sort("1.50GiB", "900.00MiB", "16.00KiB", "0.00B", "2 GB")
      .Should().Equal("0.00B", "16.00KiB", "900.00MiB", "1.50GiB", "2 GB");

  [Test]
  public void Sorts_numbers_in_texts_by_value() =>
    Sort("sda10", "sda2", "sda", "256", "5").Should().Equal("5", "256", "sda", "sda2", "sda10");

  [Test]
  public void Sorts_iso_dates() =>
    Sort("2025-10-01 08:00:00", "2025-09-30 23:59:59").Should().Equal("2025-09-30 23:59:59", "2025-10-01 08:00:00");

  [Test]
  public void Ignores_case_and_keeps_the_order_of_equal_values() =>
    Sort("b", "a", "B", "A").Should().Equal("a", "A", "b", "B");

  [Test]
  public void Sorts_empty_values_first_and_sizes_before_texts() =>
    Sort("text", "1.00MiB", "", null).Should().Equal(new object?[] {"", null, "1.00MiB", "text"});

  private static IEnumerable<object?> Sort(params object?[] values) =>
    values.OrderBy(v => v, CellValueComparer.Instance);
}
