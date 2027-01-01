using LinuxCommanderEx.Core.Features.SshManagement;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class AuthorizedKeysEditorTests
{
  // GitHub's published host key, whose fingerprint is documented
  private const string Key = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl";
  private const string Fingerprint = "SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU";

  [Test]
  public void Parse_ReadsOptionsAndComment()
  {
    var keys = AuthorizedKeysEditor.Parse($"# {Key}\nfrom=\"10.0.0.1\",command=\"echo \\\"a b\\\"\" {Key} bob smith\nbroken\n");

    Assert.That(keys, Has.Count.EqualTo(1));
    Assert.That((keys[0].Type, keys[0].Fingerprint, keys[0].Comment, keys[0].Options, keys[0].LineIndex),
      Is.EqualTo(("ssh-ed25519", Fingerprint, "bob smith", "from=\"10.0.0.1\",command=\"echo \\\"a b\\\"\"", 1)));
  }

  [Test]
  public void AddAndDelete_AreInverse()
  {
    var added = AuthorizedKeysEditor.Add("# x\n", $" {Key} bob ");
    Assert.That(added, Is.EqualTo($"# x\n{Key} bob\n"));
    Assert.That(AuthorizedKeysEditor.Delete(added, AuthorizedKeysEditor.Parse(added)[0]), Is.EqualTo("# x\n"));
    Assert.Throws<ArgumentException>(() => AuthorizedKeysEditor.Add(added, $"{Key} other"));
  }

  [TestCase("")]
  [TestCase("ssh-ed25519")]
  [TestCase("ssh-rsa AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl")]
  [TestCase("-----BEGIN OPENSSH PRIVATE KEY-----")]
  public void Add_Invalid_Throws(string line) =>
    Assert.Throws<ArgumentException>(() => AuthorizedKeysEditor.Add("", line));
}
