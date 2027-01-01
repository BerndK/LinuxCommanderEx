using FluentAssertions;
using LinuxCommanderEx.Core.Features.FileBrowser;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class FileCopyServiceTests
{
  private readonly LocalFileSystem _files = new(null);
  private string _root = null!;
  private string _source = null!;
  private string _target = null!;
  private List<CopyConflict> _conflicts = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Directory.CreateTempSubdirectory("lxc-test-").FullName;
    _source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
    _target = Directory.CreateDirectory(Path.Combine(_root, "target")).FullName;
    _conflicts = [];
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_root, true);

  [Test]
  public async Task Copy_FolderWithContent()
  {
    Write("source/dir/a.txt", "aaa");
    Write("source/dir/sub/b.txt", "bb");
    Directory.CreateDirectory(Path.Combine(_source, "dir", "empty"));
    var progress = new List<CopyProgress>();

    var result = await CopyAsync(["dir"], reportProgress: progress.Add);

    result.Should().BeEquivalentTo(new CopyResult(2, 3, false, []));
    Read("target/dir/a.txt").Should().Be("aaa");
    Read("target/dir/sub/b.txt").Should().Be("bb");
    Directory.Exists(Path.Combine(_target, "dir", "empty")).Should().BeTrue();
    progress[^1].TotalBytes.Should().Be(5);
  }

  [Test]
  public async Task Copy_WithNewName()
  {
    Write("source/a", "a");

    await CopyAsync(["a"], newName: "b");

    Read("target/b").Should().Be("a");
  }

  [TestCase(ConflictAction.Overwrite, 2, "new", "new")]
  [TestCase(ConflictAction.OverwriteAll, 1, "new", "new")]
  [TestCase(ConflictAction.Skip, 2, "old", "old")]
  [TestCase(ConflictAction.SkipAll, 1, "old", "old")]
  [TestCase(ConflictAction.Cancel, 1, "old", "old")]
  public async Task Copy_ExistingFiles(ConflictAction action, int questions, string a, string b)
  {
    foreach (var name in new[] { "a", "b" })
    {
      Write($"source/{name}", "new");
      Write($"target/{name}", "old");
    }

    var result = await CopyAsync(["a", "b"], action);

    _conflicts.Should().HaveCount(questions);
    Read("target/a").Should().Be(a);
    Read("target/b").Should().Be(b);
    result.IsCancelled.Should().Be(action == ConflictAction.Cancel);
    result.Files.Should().Be(a == "new" ? 2 : 0);
    result.Messages.Should().HaveCount(action is ConflictAction.Skip or ConflictAction.SkipAll ? 2 : 0);
  }

  [Test]
  public async Task Copy_OntoItself_ThrowsAndKeepsIt()
  {
    Write("source/a", "a");
    Write("source/dir/b", "b");

    foreach (var name in new[] { "a", "dir" })
      await this.Awaiting(t => t.CopyAsync([name], ConflictAction.Overwrite, _source)).Should().ThrowAsync<IOException>();

    Read("source/a").Should().Be("a");
    Read("source/dir/b").Should().Be("b");
  }

  [Test]
  public async Task Copy_IntoItself_Throws()
  {
    Write("source/dir/sub/b", "b");

    await this.Awaiting(t => t.CopyAsync(["dir"], targetFolder: Path.Combine(_source, "dir", "sub"))).Should().ThrowAsync<IOException>().WithMessage("*into itself*");

    Directory.GetFileSystemEntries(Path.Combine(_source, "dir", "sub")).Should().ContainSingle();
  }

  [Test]
  public async Task Copy_SimilarFolderName_IsNotInside()
  {
    Write("source/dir/b", "b");

    await CopyAsync(["dir"], targetFolder: _source, newName: "dir2");

    Read("source/dir2/b").Should().Be("b");
  }

  [Test]
  public async Task Copy_FileOverFolder_Throws()
  {
    Write("source/a", "a");
    Directory.CreateDirectory(Path.Combine(_target, "a"));

    await this.Awaiting(t => t.CopyAsync(["a"], ConflictAction.Overwrite)).Should().ThrowAsync<IOException>();
  }

  [Test]
  public async Task Copy_MissingTargetFolder_Throws()
  {
    Write("source/a", "a");

    await this.Awaiting(t => t.CopyAsync(["a"], targetFolder: Path.Combine(_root, "missing"))).Should().ThrowAsync<IOException>();
  }

  [Test]
  public async Task Copy_Cancelled_DeletesIncompleteFile()
  {
    Write("source/a", new string('a', 1_000_000));
    using var cts = new CancellationTokenSource();

    var result = await CopyAsync(["a"], reportProgress: p =>
    {
      if (p.FileBytes > 0)
        cts.Cancel();
    }, cancellationToken: cts.Token);

    result.IsCancelled.Should().BeTrue();
    result.Files.Should().Be(0);
    Directory.GetFileSystemEntries(_target).Should().BeEmpty();
  }

  [Test]
  public async Task Copy_CancelledWhileOverwriting_IsReported()
  {
    Write("source/a", new string('a', 1_000_000));
    Write("target/a", "old");
    using var cts = new CancellationTokenSource();

    var result = await CopyAsync(["a"], ConflictAction.Overwrite, reportProgress: p =>
    {
      if (p.FileBytes > 0)
        cts.Cancel();
    }, cancellationToken: cts.Token);

    result.IsCancelled.Should().BeTrue();
    result.Messages.Should().ContainSingle().Which.Should().Contain("incomplete");
  }

  [Test]
  public async Task Copy_LinkToParentFolder_IsReported()
  {
    Write("source/dir/a", "a");
    try
    {
      Directory.CreateSymbolicLink(Path.Combine(_source, "dir", "loop"), _source);
    }
    catch (IOException ex) when (OperatingSystem.IsWindows())
    {
      Assert.Ignore($"Windows does not allow links: {ex.Message}");
    }

    var result = await CopyAsync(["dir"]);

    result.Files.Should().Be(1);
    result.Messages.Should().ContainSingle().Which.Should().Contain("loop");
  }

  [Test]
  [Platform(Exclude = "Win")]
  public async Task Copy_KeepsPermissions()
  {
    Write("source/dir/a", "a");
    var file = Path.Combine(_source, "dir", "a");
    var folder = Path.Combine(_source, "dir");
#pragma warning disable CA1416
    File.SetUnixFileMode(file, (UnixFileMode)0b100_110_000_000); // set-user is not copied
    File.SetUnixFileMode(folder, (UnixFileMode)0b101_101_000);
    try
    {
      await CopyAsync(["dir"]);

      File.GetUnixFileMode(Path.Combine(_target, "dir", "a")).Should().Be((UnixFileMode)0b110_000_000);
      File.GetUnixFileMode(Path.Combine(_target, "dir")).Should().Be((UnixFileMode)0b101_101_000);
    }
    finally
    {
      foreach (var path in new[] { folder, Path.Combine(_target, "dir") }.Where(Directory.Exists))
        File.SetUnixFileMode(path, (UnixFileMode)0b111_000_000);
    }
#pragma warning restore CA1416
  }

  private async Task<CopyResult> CopyAsync(string[] names, ConflictAction action = ConflictAction.Cancel, string? targetFolder = null,
    string? newName = null, Action<CopyProgress>? reportProgress = null, CancellationToken cancellationToken = default)
  {
    var service = new FileCopyService(_files, _files, conflict =>
    {
      _conflicts.Add(conflict);
      return Task.FromResult(action);
    }, reportProgress);
    var entries = (await _files.ListAsync(_source)).Entries.Where(e => names.Contains(e.Name)).OrderBy(e => e.Name).ToList();
    return await service.CopyAsync(entries, targetFolder ?? _target, newName, cancellationToken);
  }

  private void Write(string path, string text)
  {
    var fullPath = Path.Combine(_root, path);
    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
    File.WriteAllText(fullPath, text);
  }

  private string Read(string path) => File.ReadAllText(Path.Combine(_root, path));
}
