namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// Emoji icons for files and folders
/// </summary>
/// <remarks>
/// Only use emojis that are always two cells wide. Others, e.g. those that need the variation selector U+FE0F, are
/// drawn differently by each terminal and would shift the columns. A test checks this.
/// </remarks>
public static class FileIcons
{
  public const string Folder = "📁";
  public const string LinkToFolder = "📂";
  public const string LinkToFile = "🔗";
  public const string BrokenLink = "💔";
  public const string Drive = "💽";
  public const string Special = "🔌";
  public const string Executable = "🚀";
  public const string File = "📄";

  private const string Config = "🔧";
  private const string Script = "📜";
  private const string Text = "📝";
  private const string Image = "🌄";
  private const string Audio = "🎵";
  private const string Video = "🎬";
  private const string Archive = "📦";
  private const string Table = "📊";
  private const string Key = "🔑";
  private const string Certificate = "🔏";
  private const string Web = "🌐";
  private const string Style = "🎨";
  private const string Code = "💻";
  private const string Git = "🌱";
  private const string Docker = "🐳";
  private const string Build = "🔨";
  private const string Lock = "🔒";

  private static readonly Dictionary<string, string> ByName = Create(StringComparer.OrdinalIgnoreCase,
    (Docker, "Dockerfile Containerfile .dockerignore docker-compose.yml docker-compose.yaml compose.yml compose.yaml"),
    (Git, ".git .gitignore .gitattributes .gitmodules .gitconfig"),
    (Build, "Makefile CMakeLists.txt Jenkinsfile Vagrantfile Rakefile"),
    (Text, "README LICENSE COPYING CHANGELOG AUTHORS NOTICE TODO"),
    (Key, "authorized_keys known_hosts id_rsa id_ecdsa id_ed25519"),
    (Lock, "shadow gshadow sudoers"),
    (Config, "fstab hosts hostname passwd group crontab environment .env .editorconfig sshd_config ssh_config"),
    (Script, ".bashrc .bash_profile .bash_login .bash_logout .profile .zshrc .vimrc"));

  private static readonly Dictionary<string, string> ByExtension = Create(StringComparer.OrdinalIgnoreCase,
    (Text, "txt md markdown rst adoc org tex rtf doc docx odt"),
    ("📕", "pdf ps"),
    ("📚", "epub mobi azw3 djvu"),
    (Table, "xls xlsx ods csv tsv"),
    ("📈", "ppt pptx odp"),
    (Image, "png jpg jpeg gif bmp webp avif heic tif tiff ico svg xcf psd raw"),
    (Audio, "mp3 flac ogg opus wav m4a aac wma mid midi"),
    (Video, "mp4 mkv avi mov webm mpg mpeg wmv flv m4v srt"),
    (Archive, "zip tar gz tgz bz2 xz zst 7z rar lz4 cpio deb rpm apk snap flatpak nupkg cab"),
    ("💿", "iso"),
    ("💾", "img qcow2 vmdk vdi vhd vhdx vma"),
    (Config, "conf config cfg cnf ini yaml yml toml json xml properties env rules network netdev"),
    ("⏰", "timer"),
    (Build, "service socket target mount automount path slice mk cmake gradle sln slnx csproj props targets"),
    (Script, "sh bash zsh fish ps1 psm1 bat cmd awk sed vim"),
    ("🐍", "py pyc pyw ipynb"),
    ("☕", "java jar class war kt"),
    ("🐘", "php"),
    ("💎", "rb gem"),
    ("🦀", "rs"),
    ("🐹", "go"),
    ("🐪", "pl pm"),
    ("🌙", "lua"),
    ("⚡", "js mjs cjs ts jsx tsx"),
    (Code, "c h cpp hpp cc cxx cs fs vb swift asm s r scala dart zig"),
    (Web, "html htm xhtml php3 vue svelte url"),
    (Style, "css scss sass less"),
    ("🧮", "db sqlite sqlite3 sql mdb accdb dump"),
    (Key, "key pem pub ppk kdbx"),
    (Certificate, "crt cer csr p12 pfx gpg asc sig"),
    ("📋", "log out err journal"),
    (Lock, "lock pid"),
    ("🔙", "bak old orig lxc-bak"),
    ("🧩", "so dll ko o a lib"),
    (Executable, "exe msi appimage"),
    ("🔤", "ttf otf woff woff2"),
    ("🧲", "torrent"),
    ("⏳", "tmp part swp"),
    ("🩹", "patch diff"));

  /// <summary>
  /// All icons, for tests
  /// </summary>
  public static IEnumerable<string> All =>
    new[] { Folder, LinkToFolder, LinkToFile, BrokenLink, Drive, Special, Executable, File }
      .Concat(ByName.Values).Concat(ByExtension.Values).Distinct();

  public static string Get(FileEntry entry) => entry.Kind switch
  {
    FileKind.Folder => entry.IsLink ? LinkToFolder : Folder,
    FileKind.Drive => Drive,
    FileKind.BrokenLink => BrokenLink,
    FileKind.Special => Special,
    _ => entry.IsLink ? LinkToFile : GetForFile(entry)
  };

  private static string GetForFile(FileEntry entry)
  {
    if (ByName.TryGetValue(entry.Name, out var icon) || ByExtension.TryGetValue(GetExtension(entry.Name), out icon))
      return icon;

    const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    return entry.Mode is { } mode && (mode & execute) != 0 ? Executable : File;
  }

  private static string GetExtension(string name)
  {
    // Rotated logs and versioned libraries, e.g. syslog.log.1 or libc.so.6
    var parts = name.Split('.');
    var index = parts.Length - 1;
    while (index > 1 && parts[index].Length > 0 && parts[index].All(char.IsAsciiDigit))
      index--;
    return index > 0 ? parts[index] : string.Empty;
  }

  private static Dictionary<string, string> Create(StringComparer comparer, params (string Icon, string Keys)[] groups) =>
    groups.SelectMany(g => g.Keys.Split(' ').Select(key => (key, g.Icon))).ToDictionary(p => p.key, p => p.Icon, comparer);
}
