using LinuxCommanderEx.Core.Features.MountManagement;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class FstabEditorTests
{
  private const string Fstab =
    "# comment\n\nUUID=1-2  /   ext4  errors=remount-ro  0 1\n//srv/a\\040b\t/mnt/my\\040share/\tcifs\tguest # note\n/swapfile none swap sw 0 0\n";

  [Test]
  public void Parse_DecodesFields()
  {
    var entries = FstabEditor.Parse(Fstab);

    Assert.That(entries.Select(e => e.Data), Is.EqualTo(new[]
    {
      new MountData("UUID=1-2", "/", "ext4", "errors=remount-ro", 0, 1),
      new MountData("//srv/a b", "/mnt/my share", "cifs", "guest"),
      new MountData("/swapfile", "none", "swap", "sw"),
    }));
    Assert.That(entries.Select(e => (e.LineIndex, e.IsSwap)), Is.EqualTo(new[] { (2, false), (3, false), (4, true) }));
  }

  [Test]
  public void Update_KeepsSpacesAndComments()
  {
    var entries = FstabEditor.Parse(Fstab);

    var changed = FstabEditor.Update(Fstab, entries[0], entries[0].Data with { Options = "ro" });
    Assert.That(changed, Is.EqualTo(Fstab.Replace("errors=remount-ro", "ro")));

    changed = FstabEditor.Update(Fstab, entries[1], entries[1].Data with { Pass = 2 });
    Assert.That(changed, Does.Contain("//srv/a\\040b\t/mnt/my\\040share\tcifs\tguest\t0\t2 # note\n"));
  }

  [Test]
  public void AddAndDelete_AreInverse()
  {
    var added = FstabEditor.Add(Fstab, new MountData("/dev/sdb1", "/mnt/a\\b c", "auto", ""));

    Assert.That(added, Is.EqualTo(Fstab + "/dev/sdb1\t/mnt/a\\134b\\040c\tauto\tdefaults\t0\t0\n"));
    Assert.That(FstabEditor.Parse(added)[^1].Data.Target, Is.EqualTo("/mnt/a\\b c"));
    Assert.That(FstabEditor.Delete(added, FstabEditor.Parse(added)[^1]), Is.EqualTo(Fstab));
  }

  [Test]
  public void Delete_ChangedFile_Throws() =>
    Assert.Throws<InvalidOperationException>(() => FstabEditor.Delete("# new\n" + Fstab, FstabEditor.Parse(Fstab)[0]));

  [TestCase("", "/mnt/a", "auto", "")]
  [TestCase("/dev/a", "mnt", "auto", "")]
  [TestCase("/dev/a", "/mnt/../etc", "auto", "")]
  [TestCase("/dev/a", "/mnt/a", "", "")]
  [TestCase("/dev/a", "/mnt/a", "auto", "ro\n/dev/b / ext4")]
  public void Validate_Invalid_Throws(string source, string target, string type, string options) =>
    Assert.Throws<ArgumentException>(() => FstabEditor.Validate(new MountData(source, target, type, options)));
}
