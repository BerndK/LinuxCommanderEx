using FluentAssertions;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Themes;
using NUnit.Framework;

namespace LinuxCommanderEx.Tests;

[TestFixture]
public class ThemeTests
{
  private static IEnumerable<ColorTheme> AllThemes => ThemeLibrary.Themes.Concat(ThemeLibrary.ExtendedThemes);

  private string _directory = string.Empty;
  private string _filePath = string.Empty;
  private CustomThemeStore _store = null!;

  [SetUp]
  public void SetUp()
  {
    _directory = Directory.CreateTempSubdirectory("lcex").FullName;
    _filePath = Path.Combine(_directory, CustomThemeStore.FileName);
    _store = new CustomThemeStore(_filePath);
  }

  [TearDown]
  public void TearDown() => Directory.Delete(_directory, recursive: true);

  [Test]
  public void Library_HasManyThemesWithValidUniqueNames()
  {
    var names = AllThemes.Select(t => t.Name).ToList();

    ThemeLibrary.Themes.Should().HaveCount(19);
    ThemeLibrary.ExtendedThemes.Should().HaveCount(356);
    names.Should().OnlyHaveUniqueItems(n => n.ToLowerInvariant());
    names.Should().OnlyContain(n => ThemeName.GetError(n, Array.Empty<string>()) == null);
  }

  [TestCase("Catppuccin Latte", false)]
  [TestCase("Catppuccin Mocha", true)]
  [TestCase("Dracula", true)]
  [TestCase("Gruvbox Dark", true)]
  [TestCase("Nord", true)]
  [TestCase("Solarized Dark", true)]
  [TestCase("Midnight Teal", true)]
  public void Library_ContainsStandardThemes(string name, bool isDark) =>
    ThemeLibrary.Themes.Should().ContainSingle(t => t.Name == name).Which.IsDark.Should().Be(isDark);

  [TestCase(ThemeColor.Text, ThemeColor.Background)]
  [TestCase(ThemeColor.Text, ThemeColor.Field)]
  [TestCase(ThemeColor.DialogText, ThemeColor.Dialog)]
  [TestCase(ThemeColor.MenuText, ThemeColor.Menu)]
  public void Library_TextIsReadable(ThemeColor text, ThemeColor background) =>
    AllThemes.Where(t => t[text].GetContrast(t[background]) < 3.4).Select(t => t.Name).Should().BeEmpty();

  [Test]
  public void Library_SelectionIsReadable() =>
    AllThemes.Where(t => t[ThemeColor.SelectionText].GetContrast(t[ThemeColor.Selection]) < 2.4)
      .Select(t => t.Name).Should().BeEmpty();

  [Test]
  public void With_ChangesOnlyTheCopy()
  {
    var theme = CreateTheme("A");

    var copy = theme.With(ThemeColor.Menu, new RgbColor(1, 2, 3));

    copy[ThemeColor.Menu].Should().Be(new RgbColor(1, 2, 3));
    copy[ThemeColor.Text].Should().Be(theme[ThemeColor.Text]);
    copy.HasSameColors(theme).Should().BeFalse();
    theme.HasSameColors(CreateTheme("B")).Should().BeTrue();
  }

  [Test]
  public void Load_MissingFile_ReturnsNothing()
  {
    _store.Load(out var errors).Should().BeEmpty();
    errors.Should().BeEmpty();
  }

  [Test]
  public void Save_CanBeLoadedAgain()
  {
    var theme = CreateTheme("Mein Thème").With(ThemeColor.Cyan, new RgbColor(0, 171, 255));

    _store.Save(theme);

    var loaded = _store.Load(out var errors).Should().ContainSingle().Subject;
    errors.Should().BeEmpty();
    loaded.Name.Should().Be("Mein Thème");
    loaded.HasSameColors(theme).Should().BeTrue();
  }

  [Test]
  public void Save_ReplacesRenamedTheme()
  {
    _store.Save(CreateTheme("Other"));
    _store.Save(CreateTheme("Old"));

    _store.Save(CreateTheme("New"), "Old");
    _store.Save(CreateTheme("NEW"), "New");

    _store.Load(out _).Select(t => t.Name).Should().Equal("Other", "NEW");
  }

  [Test]
  public void Delete_KeepsOtherThemes()
  {
    _store.Save(CreateTheme("A"));
    _store.Save(CreateTheme("B"));

    _store.Delete("A");

    _store.Load(out _).Select(t => t.Name).Should().Equal("B");
  }

  [Test]
  public void InvalidTheme_IsReportedAndKeptInFile()
  {
    File.WriteAllText(_filePath, """{ "Themes": { "Broken": { "Text": "#12" } } }""");

    _store.Save(CreateTheme("A"));

    _store.Load(out var errors).Select(t => t.Name).Should().Equal("A");
    errors.Should().ContainSingle().Which.Should().Contain("Broken");
    File.ReadAllText(_filePath).Should().Contain("\"#12\"");
  }

  [Test]
  public void InvalidFile_IsReportedAndNotOverwritten()
  {
    File.WriteAllText(_filePath, "{ broken");

    _store.Load(out var errors).Should().BeEmpty();
    var act = () => _store.Save(CreateTheme("A"));

    errors.Should().ContainSingle();
    act.Should().Throw<System.Text.Json.JsonException>();
    File.ReadAllText(_filePath).Should().Be("{ broken");
  }

  [TestCase("Mine", true)]
  [TestCase(" ", false)]
  [TestCase("a:b", false)]
  [TestCase("DARK", false)]
  public void GetError_ChecksName(string name, bool isValid) =>
    (ThemeName.GetError(name, ["Dark"]) == null).Should().Be(isValid);

  [Test]
  public void GetCopyName_IsUnused()
  {
    ThemeName.GetCopyName("Nord", ["Nord"]).Should().Be("My Nord");
    ThemeName.GetCopyName("Nord", ["Nord", "my nord", "My Nord 2"]).Should().Be("My Nord 3");
  }

  [TestCase("#0aFF10", true)]
  [TestCase("0AFF10", true)]
  [TestCase("#0AFF1", false)]
  [TestCase("#0AFF1G", false)]
  [TestCase(null, false)]
  public void RgbColor_TryParse(string? text, bool isValid)
  {
    RgbColor.TryParse(text, out var color).Should().Be(isValid);
    if (isValid)
      color.ToHex().Should().Be("#0AFF10");
  }

  private static ColorTheme CreateTheme(string name) =>
    new(name, ColorTheme.AllColors.Select(c => new RgbColor((byte)c, 0, 0)));
}
