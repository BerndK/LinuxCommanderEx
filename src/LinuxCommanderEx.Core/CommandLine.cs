using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text;

namespace LinuxCommanderEx.Core
{
  public class CommandLine
  {
    static CommandLine()
    {
      //Scenario option
      ScenarioOption = new Option<string>("--scenario", "-s")
      {
        Description = "The scenario to show at startup and after connecting to a remote system, e.g. systemInfo. Overrides the settings",
        Required = false,
        Recursive = true, // also accepted after "remote"
      };

      //for Remote command
      HostOption = new Option<string>("--host", "-h")
      {
        Description = "The remote host to connect to (required unless --config is given)",
        Required = false,
      };
      ConfigOption = new Option<string>("--config", "-c")
      {
        Description = "The name of a stored remote system. Its values are used unless overridden by the other options",
        Required = false,
      };
      UserOption = new Option<string>("--user", "-u")
      {
        Description = "The user to authenticate as",
        Required = false,
      };
      PortOption = new Option<int>("--port", "-p")
      {
        Description = "The port to connect to",
        Required = false,
        DefaultValueFactory = (_) => 22
      };
      PrivkeyfileOption = new Option<FileInfo>("--privkeyfile", "-i")
      {
        Description = "The private key file to use for authentication",
        Required = false,
      };
      //Option<string> passwordOption = new("--password", "-P")
      //{
      //  Description = "The password to use for authentication",
      //  Required = false,
      //};
    }

    public static Option<string> ScenarioOption { get; }

    public static Option<FileInfo> PrivkeyfileOption { get;  }

    public static Option<int> PortOption { get; }

    public static Option<string> UserOption { get; }

    public static Option<string> HostOption { get; }

    public static Option<string> ConfigOption { get; }

    public Command RemoteCommand { get; }

    public RootCommand RootCommand { get; }

    public CommandLine(string versionInfo)
    {
      RootCommand = new("Linux Commander Extended (LXC) ");
      RootCommand.Description += versionInfo;
      RootCommand.Options.Add(ScenarioOption);

      RemoteCommand = new Command("remote", "Connect to a remote system via SSH");
      RemoteCommand.Options.Add(ConfigOption);
      RemoteCommand.Options.Add(HostOption);
      RemoteCommand.Options.Add(UserOption);
      RemoteCommand.Options.Add(PortOption);
      RemoteCommand.Options.Add(PrivkeyfileOption);
      //RemoteCommand.Options.Add(passwordOption);

      RemoteCommand.Validators.Add(result =>
      {
        if (result.GetResult(HostOption) is null && result.GetResult(ConfigOption) is null)
          result.AddError("Either --host or --config is required.");
      });

      RootCommand.Subcommands.Add(RemoteCommand);
    }

    /// <summary>
    /// Creates the SSH configuration from the options of the remote command.
    /// Starts with the stored configuration (if --config is given); explicitly given options take precedence.
    /// </summary>
    /// <param name="parseResult">The parsed command line</param>
    /// <param name="findStoredConfig">Looks up a stored configuration by name; returns null if there is none</param>
    /// <exception cref="ArgumentException">The configuration is unknown or incomplete</exception>
    public static RemoteSystemConfig CreateRemoteConfig(ParseResult parseResult, Func<string, RemoteSystemConfig?> findStoredConfig)
    {
      var config = new RemoteSystemConfig();

      var configName = parseResult.GetValue(ConfigOption);
      if (configName is not null)
      {
        config = findStoredConfig(configName)
          ?? throw new ArgumentException($"No stored remote system named '{configName}' found.");
      }

      if (parseResult.GetValue(HostOption) is { } host)
      {
        // The name and the key belong to the stored host and would be misleading for another one
        if (!string.Equals(host, config.Host, StringComparison.OrdinalIgnoreCase))
        {
          config.Name = string.Empty;
          config.HostKey = null;
        }
        config.Host = host;
      }
      config.Username = parseResult.GetValue(UserOption) ?? config.Username;
      // ToString() returns the path as it was entered. FullName would take a ~ as a folder in the current directory
      if (parseResult.GetValue(PrivkeyfileOption) is { } keyFile)
        config.PrivateKeyPath = UserPath.Resolve(keyFile.ToString());

      // The port option has a default value, which must not override the stored port
      if (parseResult.GetResult(PortOption) is { Implicit: false })
        config.Port = parseResult.GetValue(PortOption);

      if (string.IsNullOrWhiteSpace(config.Host))
        throw new ArgumentException("No host given. Use --host.");
      if (string.IsNullOrWhiteSpace(config.Username))
        throw new ArgumentException("No user given. Use --user.");
      if (config.Port is < 1 or > 65535)
        throw new ArgumentException("The port must be between 1 and 65535.");
      if (string.IsNullOrEmpty(config.PrivateKeyPath) && string.IsNullOrEmpty(config.Password))
        throw new ArgumentException("No authentication given. Use --privkeyfile, or --config with a stored key file or password.");

      return config;
    }
  }
}
