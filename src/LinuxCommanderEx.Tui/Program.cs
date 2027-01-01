using LinuxCommanderEx.Core;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Features.BtrfsManagement;
using LinuxCommanderEx.Core.Features.DiskManagement;
using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using LinuxCommanderEx.Core.Features.FileBrowser;
using LinuxCommanderEx.Core.Features.MountManagement;
using LinuxCommanderEx.Core.Features.SambaManagement;
using LinuxCommanderEx.Core.Features.ServiceManagement;
using LinuxCommanderEx.Core.Features.SnapperManagement;
using LinuxCommanderEx.Core.Features.SshManagement;
using LinuxCommanderEx.Core.Features.SystemInfo;
using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Logging;
using LinuxCommanderEx.Core.Scenarios;
using LinuxCommanderEx.Core.Themes;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Theme;
using LinuxCommanderEx.Tui.Views;
using LinuxCommanderEx.UI.Theme;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.CommandLine;
using System.CommandLine.Help;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui
{
  internal class Program
  {
    static int Main(string[] args)
    {
      // Best Practice: OutputEncoding must be set before any UI initialization
      // and is required for Emojis to render correctly.
      Console.OutputEncoding = System.Text.Encoding.UTF8;

      var commandLine = new CommandLine($"V{typeof(Program).Assembly.GetName().Version}");
      commandLine.RootCommand.SetAction(parseResult => Run(parseResult, useRemote: false));
      commandLine.RemoteCommand.SetAction(parseResult => Run(parseResult, useRemote: true));

      return commandLine.RootCommand.Parse(args).Invoke();
    }

    private static int Run(ParseResult parseResult, bool useRemote)
    {
      // Earlier versions stored the user data in the current directory, which usually was the program folder
      var userFolder = UserDataFolder.DefaultPath;
      var migrationErrors = UserDataFolder.Migrate(userFolder, Directory.GetCurrentDirectory(), AppContext.BaseDirectory);

      // Build configuration: the settings of the user override the defaults, which are replaced by updates
      var configuration = new ConfigurationBuilder()
        .AddJsonFile(Path.Combine(AppContext.BaseDirectory, AppSettingsStore.DefaultsFileName), optional: true)
        .AddJsonFile(Path.Combine(userFolder, AppSettingsStore.FileName), optional: true)
        .Build();

      // Setup dependency injection
      var services = new ServiceCollection();
      ConfigureServices(services, configuration, userFolder);
      using (var serviceProvider = services.BuildServiceProvider())
      {
        foreach (var error in migrationErrors)
          serviceProvider.GetRequiredService<ILogger<Program>>().LogWarning("{Error}", error);

        try
        {
          if (parseResult.GetValue(CommandLine.ScenarioOption) is { } scenarioId)
            serviceProvider.GetRequiredService<StartupScenario>().Override(scenarioId);

          InitCommandExecutorProvider(serviceProvider, parseResult, useRemote);
        }
        catch (ArgumentException ex)
        {
          // Same output as for parse errors: the message followed by the help of the command
          Console.Error.WriteLine(ex.Message);
          Console.Error.WriteLine();
          new HelpAction().Invoke(parseResult);
          return 1;
        }

        // With using statement for automatic disposal
        using (IApplication app = Application.Create().Init()) //DriverRegistry.Names.DOTNET ?
        {
          serviceProvider.GetRequiredService<ThemeService>()
            .Initialize(serviceProvider.GetRequiredService<IOptions<AppSettings>>().Value.Theme);
          ComboBox.AddBorderToPopups(app);
          serviceProvider.GetRequiredService<HostKeyConfirmation>().App = app;

          //Window window = new() { Title = "My App" };
          //app.Run(window);
          //window.Dispose();

          using (var mainWindow = serviceProvider.GetRequiredService<MainWindow>())
          {
            if (NeedsRemoteSelection(useRemote))
              mainWindow.ShowRemoteSelection();
            else
              mainWindow.ShowStartupScenario();
            app.Run(mainWindow);
          }
        }
      }

      return 0;
    }

    /// <summary>
    /// Only Linux can be managed locally. On other systems the user has to select a remote system first.
    /// </summary>
    private static bool NeedsRemoteSelection(bool useRemote) => !useRemote && !ManagedSystem.IsLocalSupported;

    private static void InitCommandExecutorProvider(ServiceProvider serviceProvider, ParseResult parseResult, bool useRemote)
    {
      var provider = serviceProvider.GetRequiredService<CommandExecutorProvider>();
      if (useRemote)
      {
        var configService = serviceProvider.GetRequiredService<RemoteSystemConfigService>();
        provider.UseSsh(CommandLine.CreateRemoteConfig(parseResult, configService.GetByName));
      }
      else if (!NeedsRemoteSelection(useRemote))
      {
        provider.UseLocal();
      }
    }

    /// <summary>
    /// Configures dependency injection services
    /// </summary>
    private static void ConfigureServices(IServiceCollection services, IConfiguration configuration, string userFolder)
    {
      // Configuration
      services.AddSingleton(configuration);
      services.Configure<AppSettings>(configuration.GetSection(AppSettingsStore.SectionName));

      services.AddSingleton(new AppSettingsStore(
        Path.Combine(userFolder, AppSettingsStore.FileName)));
      services.AddSingleton(new CustomThemeStore(
        Path.Combine(userFolder, CustomThemeStore.FileName)));
      services.AddSingleton<ThemeService>();

      // Logging
      var loggingSettings = configuration
        .GetSection($"{AppSettingsStore.SectionName}:{nameof(AppSettings.Logging)}")
        .Get<LoggingSettings>() ?? new LoggingSettings();
      services.AddLogging(builder =>
      {
        //builder.AddConsole();
        builder.AddFileLogger(loggingSettings);
        // Defaults if there is no level in the configuration. Keep them in sync with appsettings.json, which lists them as a hint
        builder.SetMinimumLevel(LogLevel.Information);
        builder.AddFilter("Microsoft", LogLevel.Warning);
        builder.AddFilter("System", LogLevel.Warning);
        builder.AddConfiguration(configuration.GetSection("Logging"));
      });

      // Theme / Icons
      // Detect functionality or allow override via config/args
      bool useEmoji = true; // ShouldUseEmoji();
      if (useEmoji)
      {
        services.AddSingleton<IIconTheme, EmojiIconTheme>();
      }
      else
      {
        services.AddSingleton<IIconTheme, AsciiIconTheme>();
      }

      services.AddSingleton<HostKeyConfirmation>();
      services.AddSingleton<IHostKeyConfirmation>(provider => provider.GetRequiredService<HostKeyConfirmation>());
      services.AddSingleton(new KnownHostsFile(KnownHostsFile.DefaultPath));
      services.AddSingleton<HostKeyVerifier>();
      services.AddSingleton<CommandExecutorProvider>();
      services.AddSingleton<IConnectionTester>(provider => provider.GetRequiredService<CommandExecutorProvider>());
      // The container also disposes the executor, but only at the end, because there are no scopes. A scope would close the shared connection.
      services.AddTransient<ICommandExecutor>(provider => provider.GetRequiredService<CommandExecutorProvider>().Get);

      // Remote system configuration service
      services.AddSingleton(new RemoteSystemConfigService(
        Path.Combine(userFolder, RemoteSystemConfigService.FileName)));

      // Feature services (transient: they must pick up the current executor after switching the remote system)
      services.AddTransient<ISystemInfoService, SystemInfoService>();
      services.AddTransient<IEnvironmentVariableService, EnvironmentVariableService>();
      services.AddTransient<IUserManagementService, UserManagementService>();
      services.AddTransient<IServiceManagementService, ServiceManagementService>();
      services.AddTransient<IBtrfsManagementService, BtrfsManagementService>();
      services.AddTransient<ISnapperManagementService, SnapperManagementService>();
      services.AddTransient<IDiskManagementService, DiskManagementService>();
      services.AddTransient<IMountManagementService, MountManagementService>();
      services.AddTransient<ISshManagementService, SshManagementService>();
      services.AddTransient<ISambaManagementService, SambaManagementService>();
      services.AddSingleton<FileSystemFactory>();

      // UI Views
      services.AddTransient<MainWindow>();
      services.AddTransient<WelcomeView>();
      services.AddTransient<EnvironmentVariableEditDialog>();
      services.AddTransient<RemoteSystemEditDialog>();

      // Scenarios: views that are available in the menus, in this order
      var scenarios = new ScenarioRegistry();
      services.AddScenario<SpecialFoldersView>(scenarios, "specialFolders", "_Special Folders", "Shows the special folders of the local system");
      services.AddScenario<SystemInfoView>(scenarios, "systemInfo", "S_ystem Info", "Shows system info");
      services.AddScenario<FileBrowserView>(scenarios, "files", "_Files", "Browses and copies files of the local and remote systems");
      services.AddScenario<EnvironmentVariablesView>(scenarios, "environmentVariables", "_Environment Variables", "Shows and edits environment variables");
      services.AddScenario<UserManagementView>(scenarios, "users", "_Users and Groups", "Manages users and groups");
      services.AddScenario<ServiceManagementView>(scenarios, "services", "Ser_vices", "Controls systemd services and shows their logs");
      services.AddScenario<BtrfsManagementView>(scenarios, "btrfs", "_Btrfs", "Manages Btrfs subvolumes and snapshots");
      services.AddScenario<SnapperManagementView>(scenarios, "snapper", "S_napper", "Manages Snapper configurations and snapshots");
      services.AddScenario<DiskManagementView>(scenarios, "disks", "_Disks", "Shows disks, partitions and filesystems");
      services.AddScenario<MountManagementView>(scenarios, "mounts", "_Mounts", "Manages mounts and /etc/fstab");
      services.AddScenario<SshManagementView>(scenarios, "ssh", "SS_H Server", "Manages settings, connections and users of the SSH server");
      services.AddScenario<SambaManagementView>(scenarios, "samba", "S_amba", "Manages shares, users and connections of the Samba server");
      services.AddScenario<RemoteSystemListView>(scenarios, "remoteSystems", "_Remote System", "Configure remote systems", ScenarioGroup.Settings);
      services.AddScenario<SettingsView>(scenarios, "settings", "_Settings", "Choose the startup view", ScenarioGroup.Settings);
      services.AddScenario<ThemesView>(scenarios, "themes", "_Themes", "Choose a theme or design your own", ScenarioGroup.Settings);
      services.AddSingleton(scenarios);
      services.AddSingleton(provider => new StartupScenario(scenarios,
        provider.GetRequiredService<IOptions<AppSettings>>().Value.StartupScenario));
    }

  }
}
