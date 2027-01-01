using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Features.FileBrowser;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

/// <summary>
/// Tests that every file system has to pass. They only change files below <see cref="Root"/>.
/// </summary>
public abstract class FileSystemTests
{
  private const string OldText = "old and longer";

  protected IFileSystem Files { get; private set; } = null!;
  protected string Root { get; private set; } = null!;

  protected abstract IFileSystem CreateFileSystem();

  /// <summary>The folder that contains the test folder</summary>
  protected abstract string GetParentFolder();

  /// <summary>Creates a link, or skips the test if that is not possible</summary>
  protected abstract Task CreateLinkAsync(string path, string target);

  [SetUp]
  public async Task SetUp()
  {
    Files = CreateFileSystem();
    Root = Files.Combine(GetParentFolder(), $"lxc-test-{Guid.NewGuid():N}");
    await Files.CreateFolderAsync(Root);
  }

  [TearDown]
  public async Task TearDown()
  {
    await Files.DeleteAsync((await Files.FindAsync(Root))!);
    Files.Dispose();
  }

  [Test]
  public async Task List_ReturnsFilesAndFolders()
  {
    await WriteAsync("a b.txt", "12345");
    await WriteAsync(".hidden", "");
    await Files.CreateFolderAsync(GetPath("sub"));

    var content = await Files.ListAsync(Root);

    content.IsElevated.Should().BeFalse();
    content.Entries.Select(e => (e.Name, e.Kind, e.Size)).Should().BeEquivalentTo(
      [("a b.txt", FileKind.File, 5L), (".hidden", FileKind.File, 0L), ("sub", FileKind.Folder, 0L)]);
    content.Entries.Should().OnlyContain(e => e.Modified > DateTime.Now.AddMinutes(-5) && e.Modified < DateTime.Now.AddMinutes(5));
    content.Entries[0].FullPath.Should().Be(GetPath(content.Entries[0].Name));
  }

  [Test]
  public async Task Find_Missing_IsNull() => (await Files.FindAsync(GetPath("missing"))).Should().BeNull();

  [Test]
  public async Task List_Missing_Throws() =>
    await Files.Invoking(f => f.ListAsync(GetPath("missing"))).Should().ThrowAsync<IOException>();

  [Test]
  public async Task ReadStart_CutsOff()
  {
    await WriteAsync("a", "12345");

    (await Files.ReadStartAsync(GetPath("a"), 3)).Should().BeEquivalentTo(new FileStart("123"u8.ToArray(), true));
    (await Files.ReadStartAsync(GetPath("a"), 5)).Should().BeEquivalentTo(new FileStart("12345"u8.ToArray(), false));
  }

  [Test]
  public async Task CreateFile_Existing_ThrowsAndKeepsIt()
  {
    await WriteAsync("a", OldText);

    await Files.Invoking(_ => WriteAsync("a", "new")).Should().ThrowAsync<IOException>();

    (await ReadAsync("a")).Should().Be(OldText);
  }

  [Test]
  public async Task CreateFile_Failing_DeletesIt()
  {
    await Files.Invoking(f => f.CreateFileAsync(GetPath("a"), new FailingStream(), null)).Should().ThrowAsync<Exception>();

    (await Files.ListAsync(Root)).Entries.Should().BeEmpty();
  }

  [Test]
  public async Task Overwrite_ReplacesLongerContent()
  {
    await WriteAsync("a", OldText);

    await Files.OverwriteFileAsync(GetPath("a"), new MemoryStream("new"u8.ToArray()));

    (await ReadAsync("a")).Should().Be("new");
  }

  [Test]
  public async Task Move_RenamesButNeverOverwrites()
  {
    await WriteAsync("a", "a");
    await WriteAsync("b", "b");
    await Files.CreateFolderAsync(GetPath("sub"));

    await Files.MoveAsync(await GetAsync("a"), Files.Combine(GetPath("sub"), "c"));
    await Files.MoveAsync(await GetAsync("sub"), GetPath("sub2"));
    await ((Func<Task>)(async () => await Files.MoveAsync(await GetAsync("b"), GetPath("sub2")))).Should().ThrowAsync<IOException>();

    (await ReadAsync("b")).Should().Be("b");
    (await Files.ListAsync(GetPath("sub2"))).Entries.Should().ContainSingle(e => e.Name == "c");
  }

  [Test]
  public async Task CreateFolder_Existing_Throws() =>
    await Files.Invoking(f => f.CreateFolderAsync(Root)).Should().ThrowAsync<IOException>();

  [Test]
  public async Task Links_AreChangedInsteadOfTheirTargets()
  {
    await WriteAsync("file", "content");
    await Files.CreateFolderAsync(GetPath("folder"));
    await Files.CreateFileAsync(Files.Combine(GetPath("folder"), "inner"), new MemoryStream(), null);
    await Files.CreateFolderAsync(GetPath("parent"));
    await CreateLinkAsync(GetPath("fileLink"), GetPath("file"));
    await CreateLinkAsync(GetPath("folderLink"), GetPath("folder"));
    await CreateLinkAsync(GetPath("broken"), GetPath("nothing"));
    await CreateLinkAsync(Files.Combine(GetPath("parent"), "nested"), GetPath("folder"));

    (await GetAsync("fileLink")).Should().BeEquivalentTo(new { Kind = FileKind.File, IsLink = true, Size = 7L });
    (await GetAsync("folderLink")).Should().BeEquivalentTo(new { Kind = FileKind.Folder, IsLink = true });
    (await GetAsync("broken")).Should().BeEquivalentTo(new { Kind = FileKind.BrokenLink, IsLink = true });
    (await GetAsync("file")).LinkTarget.Should().BeNull();
    (await GetAsync("fileLink")).LinkTarget.Should().Be(GetPath("file"));
    (await GetAsync("folderLink")).LinkTarget.Should().Be(GetPath("folder"));
    (await GetAsync("broken")).LinkTarget.Should().Be(GetPath("nothing"));
    (await Files.GetRealPathAsync(await GetAsync("fileLink"))).Should().Be(await Files.GetRealPathAsync(await GetAsync("file")));
    (await Files.GetRealPathAsync(await GetAsync("folderLink"))).Should().Be(await Files.GetRealPathAsync(await GetAsync("folder")));

    await Files.MoveAsync(await GetAsync("fileLink"), GetPath("fileLink2"));
    await Files.MoveAsync(await GetAsync("folderLink"), GetPath("folderLink2"));
    foreach (var name in new[] { "fileLink2", "folderLink2", "broken", "parent" })
      await Files.DeleteAsync(await GetAsync(name));

    (await Files.ListAsync(Root)).Entries.Select(e => e.Name).Should().BeEquivalentTo("file", "folder");
    (await Files.ListAsync(GetPath("folder"))).Entries.Should().ContainSingle();
  }

  [Test]
  public async Task Details_ContainTheOwner()
  {
    await WriteAsync("a", "a");
    await Files.CreateFolderAsync(GetPath("sub"));

    (await Files.GetDetailsAsync(await GetAsync("a"))).Owner.Should().NotBeNullOrEmpty();
    (await Files.GetDetailsAsync(await GetAsync("sub"))).Owner.Should().NotBeNullOrEmpty();
  }

  [Test]
  public async Task Permissions_AreSet()
  {
    if (!Files.SupportsPermissions)
      Assert.Ignore("Not supported by this system");

    await Files.CreateFileAsync(GetPath("a"), new MemoryStream("x"u8.ToArray()), FileModeText.ParseOctal("400"));
    (await GetAsync("a")).Mode.Should().Be(FileModeText.ParseOctal("400"));

    foreach (var octal in new[] { "777", "1600", "000" })
    {
      await Files.SetModeAsync(GetPath("a"), FileModeText.ParseOctal(octal)!.Value);
      (await GetAsync("a")).Mode.Should().Be(FileModeText.ParseOctal(octal));
      (await Files.GetPermissionsAsync(GetPath("a"))).Mode.Should().Be(FileModeText.ParseOctal(octal));
    }
  }

  protected string GetPath(string name) => Files.Combine(Root, name);

  protected async Task<FileEntry> GetAsync(string name) => (await Files.ListAsync(Root)).Entries.Single(e => e.Name == name);

  private Task WriteAsync(string name, string text) =>
    Files.CreateFileAsync(GetPath(name), new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), null);

  private async Task<string> ReadAsync(string name) => FileText.Decode(await Files.ReadStartAsync(GetPath(name), 1000))!;
}

[TestFixture]
public class LocalFileSystemTests : FileSystemTests
{
  protected override IFileSystem CreateFileSystem() => new LocalFileSystem(OperatingSystem.IsLinux()
    ? new UnixFileReader(new LocalCommandExecutor(NullLogger<LocalCommandExecutor>.Instance))
    : null);

  protected override string GetParentFolder() => Path.TrimEndingDirectorySeparator(Path.GetTempPath());

  protected override Task CreateLinkAsync(string path, string target)
  {
    try
    {
      if (Directory.Exists(target))
        Directory.CreateSymbolicLink(path, target);
      else
        File.CreateSymbolicLink(path, target);
    }
    catch (IOException ex) when (OperatingSystem.IsWindows())
    {
      Assert.Ignore($"Windows does not allow links: {ex.Message}");
    }

    return Task.CompletedTask;
  }

  [Test]
  [Platform("Win")]
  public void WindowsPaths()
  {
    Files.GetParent(@"C:\").Should().Be(LocalFileSystem.DrivesPath);
    Files.GetParent(LocalFileSystem.DrivesPath).Should().BeNull();
    Files.GetParent(@"C:\a\b").Should().Be(@"C:\a");
    Files.GetFullPath(@"C:\a", @"..\b\").Should().Be(@"C:\b");
    Files.GetName(@"C:\a\b\").Should().Be("b");
  }

  [Platform("Win")]
  [TestCase(@"..\evil")]
  [TestCase("a:b")]
  [TestCase("con.txt")]
  [TestCase("a.")]
  [TestCase("..")]
  public void WindowsNames_AreChecked(string name) => Files.ValidateName(name).Should().NotBeNull();
}

/// <summary>
/// Needs a test system: LXC_TEST_SSH=user@host:port and LXC_TEST_SSH_KEY=path of the private key
/// </summary>
[TestFixture, Explicit]
public class SftpFileSystemTests : FileSystemTests
{
  protected override IFileSystem CreateFileSystem() =>
    new SftpFileSystem(GetConfig(), NullLogger<SftpFileSystem>.Instance, NullLogger<SshCommandExecutor>.Instance,
      HostKeyTests.CreateVerifier(new TestConfirmation(true)));

  protected override string GetParentFolder() => "/tmp";

  protected override async Task CreateLinkAsync(string path, string target)
  {
    using var executor = HostKeyTests.Create(GetConfig(), new TestConfirmation(true));
    await executor.ExecuteOrThrowAsync($"ln -s {ShellHelper.Quote(target)} {ShellHelper.Quote(path)}", "Failed to create a link");
  }

  /// <summary>
  /// Needs a user that is not root, but has passwordless sudo
  /// </summary>
  [Test]
  public async Task Elevated_ReadsPrivateFiles()
  {
    (await Files.ListAsync("/root")).IsElevated.Should().BeTrue();
    FileText.Decode(await Files.ReadStartAsync("/etc/shadow", 100_000)).Should().Contain("root:");
    await Files.Invoking(f => f.OpenReadAsync("/etc/shadow")).Should().ThrowAsync<UnauthorizedAccessException>();
  }

  [Test]
  public async Task Copy_LocalToRemoteToRemoteToLocal()
  {
    const int size = 50_000_000;
    var data = new byte[size];
    new Random(1).NextBytes(data);
    var localFolder = Directory.CreateTempSubdirectory("lxc-test-").FullName;
    try
    {
      await File.WriteAllBytesAsync(Path.Combine(localFolder, "big"), data);
      using var local = new LocalFileSystem(null);
      using var second = CreateFileSystem();
      var watch = System.Diagnostics.Stopwatch.StartNew();
      await CopyAsync(local, (await local.FindAsync(Path.Combine(localFolder, "big")))!, Files, Root, "1");
      TestContext.Out.WriteLine($"Upload: {watch.Elapsed}");
      watch.Restart();
      await CopyAsync(Files, await GetAsync("1"), second, Root, "2");
      TestContext.Out.WriteLine($"Remote to remote: {watch.Elapsed}");
      watch.Restart();
      await CopyAsync(Files, await GetAsync("2"), local, localFolder, "3");
      TestContext.Out.WriteLine($"Download: {watch.Elapsed}");

      (await File.ReadAllBytesAsync(Path.Combine(localFolder, "3"))).AsSpan().SequenceEqual(data).Should().BeTrue();
      await ((Func<Task>)(async () => await CopyAsync(Files, await GetAsync("1"), second, Root, "1"))).Should().ThrowAsync<IOException>();
    }
    finally
    {
      Directory.Delete(localFolder, true);
    }
  }

  private static async Task CopyAsync(IFileSystem source, FileEntry entry, IFileSystem target, string folder, string name) =>
    await new FileCopyService(source, target, _ => Task.FromResult(ConflictAction.Overwrite)).CopyAsync([entry], folder, name);

  internal static RemoteSystemConfig GetConfig()
  {
    if (Environment.GetEnvironmentVariable("LXC_TEST_SSH")?.Split('@', ':') is not [var user, var host, var port])
      throw new IgnoreException("LXC_TEST_SSH is not set");

    return new RemoteSystemConfig
    {
      Name = "test", Username = user, Host = host, Port = int.Parse(port), PrivateKeyPath = Environment.GetEnvironmentVariable("LXC_TEST_SSH_KEY")
    };
  }
}

internal sealed class FailingStream : MemoryStream
{
  private bool _wasRead;

  public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
  {
    if (_wasRead) throw new IOException("Connection lost");

    _wasRead = true;
    buffer.Span[..10].Fill(65);
    return new ValueTask<int>(10);
  }

  public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
    ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

  public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).Result;

  public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
    throw new IOException("Connection lost");
}
