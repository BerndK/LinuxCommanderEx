using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Infrastructure;

[TestFixture]
public class HostColorTests
{
  [Test]
  public void FromHost_IsTheSameAfterEachStart()
  {
    // Users remember the colors, so do not change them without need
    HostColor.FromHost("server1.example.com").Background.Should().Be(new RgbColor(76, 27, 126));
  }

  [TestCase("SERVER1.example.com")]
  [TestCase(" server1.example.com ")]
  public void FromHost_IgnoresCaseAndSpaces(string host)
  {
    HostColor.FromHost(host).Should().Be(HostColor.FromHost("server1.example.com"));
  }

  [Test]
  public void FromHost_UsesAllReadableColors()
  {
    var colors = Enumerable.Range(0, 1000).Select(i => HostColor.FromHost($"192.168.1.{i}")).ToList();

    colors.Distinct().Should().HaveCount(24).And.NotContain(HostColor.Local);
    colors.Should().OnlyContain(c => c.Background.GetContrast(c.Foreground) >= 4.5);
  }

  [Test]
  public void GetContrast_BlackAndWhite_IsMaximum()
  {
    new RgbColor(0, 0, 0).GetContrast(new RgbColor(255, 255, 255)).Should().BeApproximately(21, 0.01);
  }
}
