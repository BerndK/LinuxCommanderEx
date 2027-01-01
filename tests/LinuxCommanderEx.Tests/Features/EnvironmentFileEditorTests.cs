using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests.Features;

[TestFixture]
public class EnvironmentFileEditorTests
{
  private static readonly EnvironmentFile Pam =
    new("/etc/environment", EnvironmentVariableScope.System, EnvironmentFileFormat.PamEnvironment);

  private static readonly EnvironmentFile Shell =
    new("/root/.profile", EnvironmentVariableScope.User, EnvironmentFileFormat.Shell);

  [TestCase("A=1", "1")]
  [TestCase("A=\"x y\"", "x y")]
  [TestCase("export A='x'", "x")]
  [TestCase("A=1 # comment", "1")]
  [TestCase("A=$HOME", "$HOME")]
  [TestCase("A=", "")]
  public void Parse_PamLine(string line, string expected)
  {
    var variable = EnvironmentFileEditor.Parse(line, Pam).Single();

    Assert.That(variable.Value, Is.EqualTo(expected));
    Assert.That(variable.IsEditable, Is.True);
  }

  [TestCase("export A=1", "1")]
  [TestCase("  export A=1  # comment", "1")]
  [TestCase("export A=\"$HOME/bin:$PATH\"", "$HOME/bin:$PATH")]
  [TestCase("export A=\"$HOME\"/bin", "$HOME/bin")]
  [TestCase("export A=\"$B\"c", "${B}c")]
  [TestCase("export A=~/bin:~", "$HOME/bin:$HOME")]
  [TestCase("export A='a$b'", @"a\$b")]
  [TestCase(@"export A=a\ b", "a b")]
  [TestCase(@"export A='C:\x'", @"C:\\x")]
  [TestCase("export A=\"say \\\"hi\\\"\"", "say \"hi\"")]
  [TestCase("export A=a#b", "a#b")]
  [TestCase("export A=", "")]
  public void Parse_SimpleShellLine_IsEditable(string line, string expected)
  {
    var variable = EnvironmentFileEditor.Parse(line, Shell).Single();

    Assert.That(variable.Value, Is.EqualTo(expected));
    Assert.That(variable.IsEditable, Is.True);
  }

  [TestCase("export A=$(tty)")]
  [TestCase("export A=`tty`")]
  [TestCase("export A=\"${B:-c}\"")]
  [TestCase("export A=1; echo x")]
  [TestCase("export A=1 B=2")]
  [TestCase("export A=\"open")]
  [TestCase("export A=$'a\\n'")]
  [TestCase("export A=~bob/x")]
  [TestCase("export A=x\\")]
  public void Parse_ComplexShellLine_IsReadOnly(string line)
  {
    Assert.That(EnvironmentFileEditor.Parse(line, Shell).Single().IsEditable, Is.False);
  }

  [TestCase("# export A=1")]
  [TestCase("A=1")]
  [TestCase("export A")]
  [TestCase("echo export A=1")]
  public void Parse_OtherShellLine_IsIgnored(string line)
  {
    Assert.That(EnvironmentFileEditor.Parse(line, Shell), Is.Empty);
  }

  [TestCase("$HOME/bin:${PATH}")]
  [TestCase(@"\$5 \\ end")]
  [TestCase("it's `x` \"y\" #z")]
  [TestCase(" spaces ")]
  public void Add_ShellValue_IsReadBackUnchanged(string value)
  {
    var content = EnvironmentFileEditor.Add("", EnvironmentFileFormat.Shell, "A", value);

    Assert.That(EnvironmentFileEditor.Parse(content, Shell).Single().Value, Is.EqualTo(value));
  }

  [Test]
  public void Add_CommandSubstitution_IsWrittenLiterally()
  {
    Assert.That(EnvironmentFileEditor.Add("", EnvironmentFileFormat.Shell, "A", "$(reboot)"),
      Is.EqualTo("export A=\"\\$(reboot)\"\n"));
  }

  [Test]
  public void Add_CompletesLastLine()
  {
    Assert.That(EnvironmentFileEditor.Add("A=1", EnvironmentFileFormat.PamEnvironment, "B", "x y"),
      Is.EqualTo("A=1\nB=\"x y\"\n"));
  }

  [Test]
  public void Update_KeepsOtherLinesIndentationAndComment()
  {
    const string content = "# head\n  export A=1 # why\nfoo\n";
    var variable = EnvironmentFileEditor.Parse(content, Shell).Single();

    Assert.That(EnvironmentFileEditor.Update(content, variable, "B", "2"),
      Is.EqualTo("# head\n  export B=\"2\" # why\nfoo\n"));
  }

  [Test]
  public void Update_PamComment_IsMovedToOwnLine()
  {
    var variable = EnvironmentFileEditor.Parse("A=1 # why\n", Pam).Single();

    Assert.That(EnvironmentFileEditor.Update("A=1 # why\n", variable, "A", "2"), Is.EqualTo("# why\nA=\"2\"\n"));
  }

  [Test]
  public void Delete_RemovesOnlyTheSelectedDuplicate()
  {
    const string content = "export A=1\nexport A=2\n";
    var variable = EnvironmentFileEditor.Parse(content, Shell)[1];

    Assert.That(EnvironmentFileEditor.Delete(content, variable), Is.EqualTo("export A=1\n"));
  }

  [Test]
  public void Delete_ChangedFile_Throws()
  {
    var variable = EnvironmentFileEditor.Parse("A=1\n", Pam).Single();

    Assert.Throws<InvalidOperationException>(() => EnvironmentFileEditor.Delete("B=1\nA=1\n", variable));
  }

  [TestCase(EnvironmentFileFormat.Shell, "1A", "x")]
  [TestCase(EnvironmentFileFormat.Shell, "", "x")]
  [TestCase(EnvironmentFileFormat.Shell, "A;reboot", "x")]
  [TestCase(EnvironmentFileFormat.Shell, "A\n", "x")]
  [TestCase(EnvironmentFileFormat.Shell, "A", "x\ny")]
  [TestCase(EnvironmentFileFormat.PamEnvironment, "A", "x#y")]
  public void Validate_InvalidInput_Throws(EnvironmentFileFormat format, string name, string value)
  {
    Assert.Throws<ArgumentException>(() => EnvironmentFileEditor.Validate(format, name, value));
  }
}
