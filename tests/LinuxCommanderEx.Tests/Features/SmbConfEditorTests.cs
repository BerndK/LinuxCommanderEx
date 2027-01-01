using LinuxCommanderEx.Core.Features.SambaManagement;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class SmbConfEditorTests
{
  private const string Conf =
    "# main\n[global]\n   workgroup = WG\n; old = 1\n   interfaces = lo \\\n      eth0\n\n[data]\n\tpath = /srv/data\n\tWriteable = yes\n\n# next share\n[Bob's files]\n   directory = /srv/bob\n   read only = Yes\n";

  private static SmbSection Get(string content, string name) => SmbConfEditor.Parse(content).Single(s => s.Name == name);

  private static string Set(string section, string name, string? value) =>
    SmbConfEditor.SetOptions(Conf, section, new Dictionary<string, string?> { [name] = value });

  [Test]
  public void Parse_ReadsSectionsAndSynonyms()
  {
    Assert.That(SmbConfEditor.Parse(Conf).Select(s => s.Name), Is.EqualTo(new[] { "global", "data", "Bob's files" }));
    Assert.That(Get(Conf, "global").GetValue("interfaces"), Is.EqualTo("lo eth0"));
    Assert.That(Get(Conf, "data").GetValue("read only"), Is.EqualTo("no"));
    Assert.That(Get(Conf, "Bob's files").GetValue("path"), Is.EqualTo("/srv/bob"));
    Assert.That(Get(Conf, "Bob's files").GetValue("writable"), Is.EqualTo("no"));
    Assert.That(Get(Conf, "data").GetValue("comment"), Is.Null);
  }

  [Test]
  public void SetOptions_KeepsNameAndIndent()
  {
    Assert.That(Set("data", "read only", "yes"), Is.EqualTo(Conf.Replace("Writeable = yes", "Writeable = no")));
    Assert.That(Set("global", "interfaces", "lo"), Is.EqualTo(Conf.Replace("lo \\\n      eth0", "lo")));
    Assert.That(Set("DATA", "comment", "x"), Is.EqualTo(Conf.Replace("Writeable = yes\n", "Writeable = yes\n\tcomment = x\n")));
    Assert.That(Set("global", "workgroup", null), Is.EqualTo(Conf.Replace("   workgroup = WG\n", "")));
    Assert.That(Set("data", "writeable", "yes"), Is.EqualTo(Conf));
  }

  [Test]
  public void SetOptions_ReplacingTheLastOptionAndAddingAnother()
  {
    var values = new Dictionary<string, string?> { ["read only"] = null, ["comment"] = "x" };
    Assert.That(SmbConfEditor.SetOptions(Conf, "data", values), Is.EqualTo(Conf.Replace("\tWriteable = yes\n", "   comment = x\n")));
  }

  [Test]
  public void SetOptions_MissingSection_IsCreated() =>
    Assert.That(SmbConfEditor.SetOptions("", "global", new Dictionary<string, string?> { ["workgroup"] = "A" }), Does.StartWith("[global]\n   workgroup = A\n"));

  [Test]
  public void AddAndDeleteShare_AreInverse()
  {
    var added = SmbConfEditor.AddShare(Conf, "new", new Dictionary<string, string?> { ["path"] = "/srv/new" });
    Assert.That(added, Is.EqualTo(Conf + "\n[new]\n   path = /srv/new\n"));
    Assert.That(SmbConfEditor.DeleteShare(added, "new"), Is.EqualTo(Conf));
  }

  [Test]
  public void DeleteShare_KeepsCommentOfNextShare() =>
    Assert.That(SmbConfEditor.DeleteShare(Conf, "data"), Is.EqualTo(Conf.Replace("[data]\n\tpath = /srv/data\n\tWriteable = yes\n\n", "")));

  [Test]
  public void Rename()
  {
    Assert.That(SmbConfEditor.Rename(Conf, "data", "Data2"), Is.EqualTo(Conf.Replace("[data]", "[Data2]")));
    Assert.Throws<ArgumentException>(() => SmbConfEditor.Rename(Conf, "data", "bob's files"));
  }

  [TestCase("")]
  [TestCase("global")]
  [TestCase("a]")]
  [TestCase("a\n[b")]
  public void AddShare_InvalidName_Throws(string name) =>
    Assert.Throws<ArgumentException>(() => SmbConfEditor.AddShare(Conf, name, new Dictionary<string, string?>()));

  [TestCase("comment", "a\nguest ok = yes")]
  [TestCase("comment", "a\\")]
  [TestCase("a = b", "c")]
  public void SetOptions_Invalid_Throws(string name, string value) =>
    Assert.Throws<ArgumentException>(() => Set("data", name, value));
}
