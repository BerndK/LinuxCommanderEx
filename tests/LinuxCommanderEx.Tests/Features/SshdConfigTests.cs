using LinuxCommanderEx.Core.Features.SshManagement;
using LinuxCommanderEx.Core.Features.UserManagement;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class SshdConfigTests
{
  private const string Main = "Include /etc/ssh/sshd_config.d/*.conf\n#Port 22\n#PermitRootLogin yes\nAllowUsers bob # note\nAllowUsers eve\nX11Forwarding yes\nMatch User bob\n  X11Forwarding no\n";
  private const string DropIn = "PasswordAuthentication no\nMatch User x\nMaxSessions 1\n";
  private const string DropInPath = "/etc/ssh/sshd_config.d/50-cloud.conf";

  private static SshdConfig Create(string main = Main) => new(
    new Dictionary<string, string> { [SshdConfig.MainPath] = main, [DropInPath] = DropIn },
    new Dictionary<string, IReadOnlyList<string>> { ["/etc/ssh/sshd_config.d/*.conf"] = [DropInPath] });

  private static string Change(string keyword, string value, string main = Main) =>
    Create(main).CreateChanges(new Dictionary<string, string> { [keyword] = value }).Single().NewContent;

  [Test]
  public void Lines_FollowIncludesAndMatchBlocks() =>
    Assert.That(Create().Lines.Select(l => (Path.GetFileName(l.File), l.LineIndex, l.Keyword, l.Value, l.Match)), Is.EqualTo(new (string, int, string, string, string?)[]
    {
      ("50-cloud.conf", 0, "PasswordAuthentication", "no", null),
      ("50-cloud.conf", 2, "MaxSessions", "1", "User x"),
      ("sshd_config", 3, "AllowUsers", "bob", null),
      ("sshd_config", 4, "AllowUsers", "eve", null),
      ("sshd_config", 5, "X11Forwarding", "yes", null),
      ("sshd_config", 7, "X11Forwarding", "no", "User bob"),
    }));

  [Test]
  public void CreateChanges_ChangesTheFileThatDefinesTheSetting()
  {
    var change = Create().CreateChanges(new Dictionary<string, string> { ["PasswordAuthentication"] = "yes" }).Single();
    Assert.That((change.Path, change.NewContent), Is.EqualTo((DropInPath, DropIn.Replace("no\n", "yes\n"))));
  }

  [Test]
  public void CreateChanges_NewSettings_AreAddedBeforeMatchBlocks()
  {
    Assert.That(Change("Port", "22 2222"), Is.EqualTo(Main.Replace("#Port 22\n", "#Port 22\nPort 22\nPort 2222\n")));
    Assert.That(Change("MaxSessions", "5"), Is.EqualTo(Main.Replace("Match User bob", "MaxSessions 5\nMatch User bob")));
    Assert.That(Change("MaxSessions", "5", "X11Forwarding yes\n"), Is.EqualTo("X11Forwarding yes\nMaxSessions 5\n"));
    Assert.That(Change("MaxSessions", "5", "X11Forwarding yes"), Is.EqualTo("X11Forwarding yes\nMaxSessions 5\n"));
  }

  [Test]
  public void CreateChanges_ListsAndRemoval()
  {
    Assert.That(Change("AllowUsers", "bob eve tom"), Is.EqualTo(Main.Replace("AllowUsers bob # note\nAllowUsers eve\n", "AllowUsers bob eve tom\n")));
    Assert.That(Change("X11Forwarding", ""), Is.EqualTo(Main.Replace("AllowUsers eve\nX11Forwarding yes\n", "AllowUsers eve\n")));
  }

  [Test]
  public void CreateChanges_SameValues_HasNoChanges() =>
    Assert.That(Create().CreateChanges(new Dictionary<string, string> { ["X11Forwarding"] = "yes" }), Is.Empty);

  [Test]
  public void CreateChanges_LineBreak_Throws() =>
    Assert.Throws<ArgumentException>(() => Create().CreateChanges(new Dictionary<string, string> { ["Banner"] = "a\nPermitRootLogin yes" }));

  [TestCase("bob", 1000, "", "", "", "yes", SshAccess.Allowed)]
  [TestCase("bob", 1000, "eve", "", "", "yes", SshAccess.Denied)]
  [TestCase("bob", 1000, "b*", "", "", "yes", SshAccess.Allowed)]
  [TestCase("bob", 1000, "bob@10.0.0.1", "", "", "yes", SshAccess.Restricted)]
  [TestCase("bob", 1000, "bob", "bob", "", "yes", SshAccess.Denied)]
  [TestCase("bob", 1000, "", "", "admins", "yes", SshAccess.Denied)]
  [TestCase("bob", 1000, "", "", "admins users", "yes", SshAccess.Allowed)]
  [TestCase("root", 0, "", "", "", "no", SshAccess.Denied)]
  [TestCase("root", 0, "", "", "", "prohibit-password", SshAccess.Restricted)]
  public void Evaluate(string name, int uid, string allowUsers, string denyUsers, string allowGroups, string rootLogin, SshAccess expected)
  {
    var values = new Dictionary<string, string>
      { ["AllowUsers"] = allowUsers, ["DenyUsers"] = denyUsers, ["AllowGroups"] = allowGroups, ["PermitRootLogin"] = rootLogin };
    Assert.That(SshAccessEvaluator.Evaluate(new UserAccount { Username = name, Uid = uid }, ["users"],
      k => values.GetValueOrDefault(k, "")).Access, Is.EqualTo(expected));
  }

  [TestCase("", "", "")]
  [TestCase("eve", "", "AllowUsers=eve bob")]
  [TestCase("eve", "bob x", "DenyUsers=x;AllowUsers=eve bob")]
  [TestCase("bob@host", "", "AllowUsers=bob@host bob")]
  public void Allow(string allowed, string denied, string expected) =>
    Assert.That(Format(SshAccessEvaluator.Allow("bob", k => k == "AllowUsers" ? allowed : k == "DenyUsers" ? denied : "")), Is.EqualTo(expected));

  [TestCase("", "", "DenyUsers=bob")]
  [TestCase("bob", "", "DenyUsers=bob")] // an empty AllowUsers would allow everyone
  [TestCase("eve bob bob@host", "", "AllowUsers=eve")]
  [TestCase("b* bob", "x", "DenyUsers=x bob")]
  public void Deny(string allowed, string denied, string expected) =>
    Assert.That(Format(SshAccessEvaluator.Deny("bob", k => k == "AllowUsers" ? allowed : k == "DenyUsers" ? denied : "")), Is.EqualTo(expected));

  private static string Format(Dictionary<string, string> changes) => string.Join(';', changes.Select(c => $"{c.Key}={c.Value}"));
}
