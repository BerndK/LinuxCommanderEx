namespace LinuxCommanderEx.UI.Theme;

/// <summary>
/// Defines the iconography for the application.
/// </summary>
public interface IIconTheme
{
  string AppLogo { get; }
  string SystemInfo { get; }
  string UserManagement { get; }
  string ServiceManagement { get; }
  string BtrfsManagement { get; }
  string SnapperManagement { get; }
  string Quit { get; }
  string About { get; }
}

/// <summary>
/// Theme for modern terminals with Emoji support.
/// </summary>
public class EmojiIconTheme : IIconTheme
{
  public string AppLogo => "💻";
  public string SystemInfo => "🖥️";
  public string UserManagement => "👤";
  public string ServiceManagement => "⚙️";
  public string BtrfsManagement => "💾";
  public string SnapperManagement => "📸";
  public string Quit => "🔚"; //🚪
  public string About => "ℹ️";
}

/// <summary>
/// Fallback theme for simple terminals (ASCII only).
/// </summary>
public class AsciiIconTheme : IIconTheme
{
  public string AppLogo => "";
  public string SystemInfo => "[Sys]";
  public string UserManagement => "[Usr]";
  public string ServiceManagement => "[Svc]";
  public string BtrfsManagement => "[Btr]";
  public string SnapperManagement => "[Snp]";
  public string Quit => "[X]";
  public string About => "[?]";
}