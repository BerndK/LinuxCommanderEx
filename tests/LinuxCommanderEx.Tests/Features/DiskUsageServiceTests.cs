using FluentAssertions;
using LinuxCommanderEx.Core.Features.DiskUsage;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class DiskUsageServiceTests
{
  private FakeExecutor _executor = null!;
  private DiskUsageService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _executor = new FakeExecutor();
    _service = new DiskUsageService(_executor, NullLogger<DiskUsageService>.Instance);
  }

  [TearDown]
  public void TearDown() => _executor.Dispose();

  [TestCase("0", false)]
  [TestCase("1", true)]
  public async Task GetUsageAsync_ReturnsLargestFirst(string exitCode, bool isIncomplete)
  {
    _executor.Returns("du -0", $"/srv/a\nb\0\0100\t/srv/file\0" + $"900\t/srv/a\nb\0" + $"1004\t/srv\0\0{exitCode}");

    var usage = await _service.GetUsageAsync("/srv");

    usage.Size.Should().Be(1004);
    usage.IsIncomplete.Should().Be(isIncomplete);
    usage.Entries.Should().Equal(new DiskUsageEntry("/srv/a\nb", 900, true), new DiskUsageEntry("/srv/file", 100, false));
  }

  [TestCase("relative")]
  [TestCase("/srv/../etc")]
  [TestCase("/srv/")]
  [TestCase("//")]
  [TestCase("")]
  public async Task InvalidPath_Throws(string path)
  {
    await FluentActions.Awaiting(() => _service.GetUsageAsync(path)).Should().ThrowAsync<ArgumentException>();
    await FluentActions.Awaiting(() => _service.DeleteAsync(new DiskUsageEntry(path, 0, true))).Should().ThrowAsync<ArgumentException>();
    _executor.Commands.Should().BeEmpty();
  }

  [TestCase("/")]
  [TestCase("/etc")]
  [TestCase("/home")]
  [TestCase("/usr/bin")]
  [TestCase("/boot/vmlinuz")]
  [TestCase("/var/lib/dpkg")]
  public async Task DeleteAsync_ProtectedPath_Throws(string path)
  {
    await FluentActions.Awaiting(() => _service.DeleteAsync(new DiskUsageEntry(path, 0, true))).Should().ThrowAsync<InvalidOperationException>();
    _executor.Commands.Should().BeEmpty();
  }

  [Test]
  public async Task DeleteAsync_QuotesPathAndStaysOnFilesystem()
  {
    await _service.DeleteAsync(new DiskUsageEntry("/srv/-rf $(id);", 0, true));

    _executor.Commands.Single().Should().Contain("p='/srv/-rf $(id);'").And.Contain("rm -rf --one-file-system -- \"$p\"");
  }
}
