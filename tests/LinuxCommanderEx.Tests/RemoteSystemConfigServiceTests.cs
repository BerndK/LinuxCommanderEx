using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests;

[TestFixture]
public class RemoteSystemConfigServiceTests
{
  private string _directory = string.Empty;
  private string _filePath = string.Empty;
  private RemoteSystemConfigService _service = null!;

  [SetUp]
  public void SetUp()
  {
    _directory = Directory.CreateTempSubdirectory("lcex").FullName;
    _filePath = Path.Combine(_directory, RemoteSystemConfigService.FileName);
    _service = new RemoteSystemConfigService(_filePath);
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_directory, recursive: true);

  [Test]
  public void Delete_SameHost_DeletesOnlyTheGivenSystem()
  {
    _service.SaveAll([Create("a", "root"), Create("b", "admin"), Create("c", "guest")]);

    _service.Delete(_service.LoadAll()[1]);

    GetNames().Should().Equal("a", "c");
  }

  [Test]
  public void Delete_DuplicateNameInFile_DeletesOnlyTheGivenSystem()
  {
    _service.SaveAll([Create("a", "root"), Create("a", "admin")]);

    _service.Delete(_service.LoadAll()[1]);

    _service.LoadAll().Should().ContainSingle().Which.Username.Should().Be("root");
  }

  [Test]
  public void Update_SameHost_ChangesOnlyTheGivenSystem()
  {
    _service.SaveAll([Create("a", "root"), Create("b", "admin")]);

    _service.Update(_service.LoadAll()[1], Create("new", "admin"));

    GetNames().Should().Equal("a", "new");
  }

  [Test]
  public void Update_KeepsOrChangesCaseOfItsName()
  {
    _service.SaveAll([Create("a", "root")]);

    _service.Update(_service.LoadAll()[0], Create("A", "admin"));

    GetNames().Should().Equal("A");
  }

  [TestCase("b")]
  [TestCase("B")]
  [TestCase(" b ")]
  public void DuplicateName_IsRejected(string name)
  {
    _service.SaveAll([Create("a", "root"), Create("b", "admin")]);
    var first = _service.LoadAll()[0];

    var add = () => _service.Add(Create(name, "guest"));
    var update = () => _service.Update(first, Create(name, "root"));

    add.Should().Throw<InvalidOperationException>().WithMessage("*already exists*");
    update.Should().Throw<InvalidOperationException>().WithMessage("*already exists*");
    _service.IsNameUsed(name).Should().BeTrue();
    _service.IsNameUsed(name, first).Should().BeTrue();
    _service.IsNameUsed(first.Name, first).Should().BeFalse();
    GetNames().Should().Equal("a", "b");
  }

  [Test]
  public void CreateCopy_CopiesAllValuesExceptTheName_AndDoesNotSave()
  {
    var original = new RemoteSystemConfig
      { Name = "a", Host = "server", Username = "root", Port = 2222, PrivateKeyPath = "/key", Password = "x", HostKey = "SHA256:x" };
    _service.SaveAll([original]);

    var copy = _service.CreateCopy(original);

    copy.Should().NotBeSameAs(original);
    copy.Should().BeEquivalentTo(original, options => options.Excluding(s => s.Name));
    copy.Name.Should().Be("a (copy)");
    original.Name.Should().Be("a");
    GetNames().Should().Equal("a");
  }

  [Test]
  public void CreateCopy_NameOfCopyIsUsed_AddsNumber()
  {
    _service.SaveAll([Create("a", "root"), Create("A (Copy)", "root"), Create("a (copy 2)", "root")]);

    _service.CreateCopy(_service.LoadAll()[0]).Name.Should().Be("a (copy 3)");
  }

  [Test]
  public void CreateCopy_NoName_UsesHost()
  {
    _service.CreateCopy(Create("", "root")).Name.Should().Be("server (copy)");
  }

  [Test]
  public void Delete_MissingSystem_Throws()
  {
    _service.SaveAll([Create("a", "root")]);

    var act = () => _service.Delete(Create("x", "root"));

    act.Should().Throw<InvalidOperationException>();
    GetNames().Should().Equal("a");
  }

  [Test]
  public void Add_UnreadableFile_IsNotOverwritten()
  {
    const string content = "RemoteSystems: [ invalid";
    File.WriteAllText(_filePath, content);

    var act = () => _service.Add(Create("a", "root"));

    act.Should().Throw<Exception>();
    File.ReadAllText(_filePath).Should().Be(content);
  }

  [TestCase(false)]
  [TestCase(true)]
  [Platform(Exclude = "Win", Reason = "Windows has no Unix file modes")]
  public void Save_OnlyOwnerHasAccess(bool fileExists)
  {
    if (OperatingSystem.IsWindows()) return; // for the compiler

    if (fileExists)
    {
      File.WriteAllText(_filePath, "");
      File.SetUnixFileMode(_filePath, (UnixFileMode)0b110_100_100);
    }

    _service.Add(Create("a", "root"));

    File.GetUnixFileMode(_filePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    GetNames().Should().Equal("a");
  }

  [Test]
  public void Save_ShorterContent_ReplacesWholeFile()
  {
    _service.SaveAll([Create("a", "root"), Create("b", "root")]);

    _service.SaveAll([Create("a", "root")]);

    GetNames().Should().Equal("a");
  }

  private IEnumerable<string> GetNames() => _service.LoadAll().Select(s => s.Name);

  private static RemoteSystemConfig Create(string name, string user) =>
    new() { Name = name, Host = "server", Username = user, Password = "x" };
}
