using System.Text;
using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class BackgroundJobRunnerTests
{
  private static readonly BackgroundJob Job = new("/tmp/lcx-job.abc");

  [Test]
  public async Task StartAsync_UnexpectedFolder_Throws()
  {
    using var executor = new FakeExecutor().Returns("mktemp", "/\n");

    await FluentActions.Awaiting(() => new BackgroundJobRunner(executor).StartAsync("x", "Failed", asRoot: false)).Should().ThrowAsync<InvalidOperationException>();
  }

  [TestCase("-", null)]
  [TestCase("0", 0)]
  [TestCase("7", 7)]
  public async Task ReadAsync_ReturnsOutputAndExitCode(string code, int? expected)
  {
    using var executor = new FakeExecutor().Returns("tail -c +11", $"{code}\n{Convert.ToBase64String(Encoding.UTF8.GetBytes("grün"))}\n");

    var progress = await new BackgroundJobRunner(executor).ReadAsync(Job, 10);

    Encoding.UTF8.GetString(progress.Output).Should().Be("grün");
    progress.ExitCode.Should().Be(expected);
  }

  [TestCase("/")]
  [TestCase("/tmp/lcx-job.abc/..")]
  [TestCase("/home/user")]
  public async Task DeleteAsync_OtherFolder_Throws(string folder)
  {
    using var executor = new FakeExecutor();

    await FluentActions.Awaiting(() => new BackgroundJobRunner(executor).DeleteAsync(new BackgroundJob(folder))).Should().ThrowAsync<ArgumentException>();
    executor.Commands.Should().BeEmpty();
  }
}
