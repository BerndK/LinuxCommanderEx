using System.Text;
using FluentAssertions;
using LinuxCommanderEx.Core.Features.FileBrowser;
using NUnit.Framework;
using Wcwidth;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class FileBrowserTests
{
  [Test]
  public void Icons_AreExactlyTwoCellsWide()
  {
    foreach (var icon in FileIcons.All)
    {
      var runes = icon.EnumerateRunes().ToList();
      runes.Should().ContainSingle($"{icon} must not need a variation selector");
      UnicodeCalculator.GetWidth(runes[0]).Should().Be(2, $"{icon} must have a fixed width");
    }
  }

  [TestCase("a.PY", "🐍")]
  [TestCase("Dockerfile", "🐳")]
  [TestCase("docker-compose.yml", "🐳")]
  [TestCase("a.tar.gz", "📦")]
  [TestCase("syslog.log.2", "📋")]
  [TestCase("libc.so.6", "🧩")]
  [TestCase(".hidden", FileIcons.File)]
  [TestCase("name.", FileIcons.File)]
  [TestCase("unknown.1", FileIcons.File)]
  public void Icons_ByName(string name, string icon) =>
    FileIcons.Get(new FileEntry(name, "/" + name, FileKind.File)).Should().Be(icon);

  [Test]
  public void Icons_ByKind()
  {
    var file = new FileEntry("tool", "/tool", FileKind.File);
    FileIcons.Get(file with { Mode = UnixFileMode.UserExecute }).Should().Be(FileIcons.Executable);
    FileIcons.Get(file with { IsLink = true }).Should().Be(FileIcons.LinkToFile);
    FileIcons.Get(file with { Kind = FileKind.Folder }).Should().Be(FileIcons.Folder);
    FileIcons.Get(file with { Kind = FileKind.Folder, IsLink = true }).Should().Be(FileIcons.LinkToFolder);
  }

  [TestCase(".ssh")]
  [TestCase(".git")]
  [TestCase("hosts")]
  [TestCase("backup.zip")]
  public void Icons_FoldersStayFolders(string name) =>
    FileIcons.Get(new FileEntry(name, "/" + name, FileKind.Folder)).Should().Be(FileIcons.Folder);

  [TestCase("0777", "777", "rwxrwxrwx")]
  [TestCase("644", "644", "rw-r--r--")]
  [TestCase("1777", "1777", "rwxrwxrwt")]
  [TestCase("04755", "4755", "rwsr-xr-x")]
  [TestCase("2640", "2640", "rw-r-S---")]
  [TestCase("000", "000", "---------")]
  public void Mode_IsConverted(string input, string octal, string symbolic)
  {
    var mode = FileModeText.ParseOctal(input)!.Value;

    FileModeText.ToOctal(mode).Should().Be(octal);
    FileModeText.ToSymbolic(mode).Should().Be(symbolic);
  }

  [TestCase("")]
  [TestCase("77")]
  [TestCase("788")]
  [TestCase("17777")]
  [TestCase("rwx")]
  public void Mode_Invalid_IsNull(string input) => FileModeText.ParseOctal(input).Should().BeNull();

  [TestCase("/a/b", "c", "/a/b/c")]
  [TestCase("/a/b", "../c/", "/a/c")]
  [TestCase("/a", "/x//y/./z", "/x/y/z")]
  [TestCase("/", "../..", "/")]
  [TestCase("/", "a", "/a")]
  public void UnixPath_GetFullPath(string folder, string input, string expected) =>
    UnixPath.GetFullPath(folder, input).Should().Be(expected);

  [TestCase("/", null)]
  [TestCase("/a", "/")]
  [TestCase("/a/b/", "/a")]
  public void UnixPath_GetParent(string path, string? expected) => UnixPath.GetParent(path).Should().Be(expected);

  [Test]
  public void Text_IsDecoded()
  {
    var utf8 = "Grüße €"u8.ToArray();
    FileText.Decode(new FileStart(utf8, false)).Should().Be("Grüße €");
    FileText.Decode(new FileStart(utf8[..^1], true)).Should().Be("Grüße ");
    FileText.Decode(new FileStart(Encoding.Latin1.GetBytes("Grüße"), false)).Should().Be("Grüße");
    FileText.Decode(new FileStart([1, 0, 2], false)).Should().BeNull();
    FileText.Decode(new FileStart([.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes("ab")], false)).Should().Be("ab");
    FileText.Decode(new FileStart("a\r\n\e[2Jb"u8.ToArray(), false)).Should().Be("a\n·[2Jb");
    FileText.Decode(new FileStart([], false)).Should().BeEmpty();
  }

  [Test]
  public async Task UnixReader_ParsesNamesWithSpecialCharacters()
  {
    var executor = new FakeExecutor().Returns("-printf",
      "f|f|12|1700000000.5000000000|1700000060.0|640|a|b 'c'\nd\0\0d|d|4096|1700000000.0|1700000000.0|1777|dir\0\0"
      + "l|d|3|1700000000.0|1700000000.0|777|link\0x|y z\0l|N|3|1700000000.0|1700000000.0|777|broken\0/gone\0p|p|0|1700000000.0|1700000000.0|600|pipe\0\0\n");

    var entries = await new UnixFileReader(executor).ListAsync("/it's");

    executor.Commands.Should().ContainSingle().Which.Should().Contain("p='/it").And.Contain("$s find");
    entries.Select(e => (e.Name, e.Kind, e.IsLink)).Should().Equal(
      ("a|b 'c'\nd", FileKind.File, false), ("dir", FileKind.Folder, false), ("link", FileKind.Folder, true),
      ("broken", FileKind.BrokenLink, true), ("pipe", FileKind.Special, false));
    entries[0].FullPath.Should().Be("/it's/a|b 'c'\nd");
    entries[0].Size.Should().Be(12);
    entries[0].Mode.Should().Be(FileModeText.ParseOctal("640"));
    entries[1].Mode.Should().Be(FileModeText.ParseOctal("1777"));
    (entries[0].Accessed - entries[0].Modified).Should().Be(TimeSpan.FromSeconds(59.5));
    entries.Select(e => e.LinkTarget).Should().Equal(null, null, "x|y z", "/gone", null);
  }

  [Test]
  public async Task UnixReader_ReadsLinkTargets()
  {
    var executor = new FakeExecutor().Returns("-type l", "lib\0usr/lib\0a|b\0c\nd\0\n");

    (await new UnixFileReader(executor).GetLinkTargetsAsync("/")).Should()
      .Equal(new Dictionary<string, string> { ["lib"] = "usr/lib", ["a|b"] = "c\nd" });
  }

  [TestCase("777", "0777")]
  [TestCase("1777", "1777")]
  [TestCase("000", "0000")]
  public void Mode_FourDigits(string input, string expected) =>
    FileModeText.ToFourDigits(FileModeText.ParseOctal(input)!.Value).Should().Be(expected);

  [TestCase("root|www-data|1700000000\n", true)]
  [TestCase("root|www-data|0\n", false)]
  [TestCase("root|www-data|?\n", false)]
  public async Task UnixReader_ReadsDetails(string output, bool hasCreated)
  {
    var executor = new FakeExecutor().Returns("stat -L", output);

    var details = await new UnixFileReader(executor).GetDetailsAsync(new FileEntry("x", "/x", FileKind.File));

    details.Should().Be(new FileDetails("root", "www-data",
      hasCreated ? DateTimeOffset.FromUnixTimeSeconds(1700000000).LocalDateTime : null));
  }

  [TestCase("www-data", null, "'www-data'")]
  [TestCase(null, "adm", "':adm'")]
  [TestCase("www-data", "adm", "'www-data:adm'")]
  public async Task UnixReader_SetsOwnerBeforeMode(string? owner, string? group, string expected)
  {
    var executor = new FakeExecutor();

    await new UnixFileReader(executor).SetOwnerAsync("/x", owner, group, FileModeText.ParseOctal("4755"));

    executor.Commands.Should().ContainSingle().Which.Should().Contain("m=04755")
      .And.Contain($"$s chown -- {expected} \"$p\" && $s chmod -- \"$m\" \"$p\"");
  }

  [Test]
  public async Task UnixReader_SetOwner_KeepsMode()
  {
    var executor = new FakeExecutor();

    await new UnixFileReader(executor).SetOwnerAsync("/x", "root", null, null);

    executor.Commands.Should().ContainSingle().Which.Should().Contain("m=$(stat -L -c %a");
  }

  [Test]
  public async Task UnixReader_ReadsSortedOwners()
  {
    var executor = new FakeExecutor().Returns("getent passwd", "root\nbob\nAlice\nbob\n:\nwww-data\nadm\n");

    var owners = await new UnixFileReader(executor).GetOwnersAsync();

    owners.Users.Should().Equal("Alice", "bob", "root");
    owners.Groups.Should().Equal("adm", "www-data");
  }

  [Test]
  public async Task UnixReader_ReadsPermissions()
  {
    var executor = new FakeExecutor().Returns("stat", "root|www-data|4755\n");

    (await new UnixFileReader(executor).GetPermissionsAsync("/x")).Should()
      .Be(new FilePermissions("root", "www-data", FileModeText.ParseOctal("4755")!.Value));
  }
}
