using FluentAssertions;
using LinuxCommanderEx.Core.Configuration;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Reflection;
using System.Text;
using LinuxCommanderEx.Core;

namespace LinuxCommanderEx.Tests
{
  public class CommandLineTests
  {
    [TestCase("--file \"D:\\Data\\test data.txt\"", "D:\\Data\\test data.txt", 0, Explicit = true)]
    [TestCase("", null, 1)]
    public void SimpleTest(string commandLine, string? expectedResult, int expectedCode)
    {
      string? result = null;

      //Arrange
      Option<FileInfo> fileOption = new("--file")
      {
        Description = "The file to read and display on the console",
        Required = true,
      };

      RootCommand rootCommand = new("Sample app for System.CommandLine");
      rootCommand.Options.Add(fileOption);

      rootCommand.SetAction(parseResult =>
      {
        FileInfo? fileToParse = parseResult.GetValue(fileOption);
        result = fileToParse?.FullName;
        return 0;
      });

      //Act
      TestContext.Progress.WriteLine("Parsing...");
      ParseResult parseResult = rootCommand.Parse(commandLine);
      TestContext.Progress.WriteLine($"ParsedArgs:'{commandLine}', Errors:{parseResult.Errors.Count}");

      TestContext.Progress.WriteLine("Invoking...");
      var returnCode = parseResult.Invoke();
      TestContext.Progress.WriteLine($"ReturnCode:{returnCode} Result:'{result}'");

      if (parseResult.Errors.Any())
      {
        TestContext.Progress.WriteLine($"{parseResult.Errors.Count} Errors:");
        foreach (var parseError in parseResult.Errors)
        {
          TestContext.Progress.WriteLine($"ParseError: {parseError}");
        }
      }

      TestContext.Progress.WriteLine("Done.");

      //Assert
      returnCode.Should().Be(expectedCode);
      result.Should().Be(expectedResult);
    }


    [TestCase("", null, 0)]
    [TestCase("--scenario systemInfo", null, 0)]
    [TestCase("--scenario systemInfo remote --host dummy", null, 0)]
    public void RemoteHostInvokeTest(string args, string? expectedResult, int expectedCode)
    {
      string? result = null;

      //Arrange
      var commandLine = new CommandLine("V1.0");

      commandLine.RootCommand.SetAction(parseResult =>
      {
        TestContext.Progress.WriteLine("RootCommand");
        return 0;
      });
      commandLine.RemoteCommand.SetAction(parseResult =>
      {
        TestContext.Progress.WriteLine("RemoteCommand");
        //FileInfo? fileToParse = parseResult.GetValue(fileOption);
        //result = fileToParse.FullName;
        return 0;
      });

      //Act
      TestContext.Progress.WriteLine("Parsing...");
      ParseResult parseResult = commandLine.RootCommand.Parse(args);
      TestContext.Progress.WriteLine($"ParsedArgs:'{args}', Errors:{parseResult.Errors.Count}");

      TestContext.Progress.WriteLine("Invoking...");
      var returnCode = parseResult.Invoke();
      TestContext.Progress.WriteLine($"ReturnCode:{returnCode} Result:'{result}'");

      if (parseResult.Errors.Any())
      {
        TestContext.Progress.WriteLine($"{parseResult.Errors.Count} Errors:");
        foreach (var parseError in parseResult.Errors)
        {
          TestContext.Progress.WriteLine($"ParseError: {parseError}");
        }
      }

      TestContext.Progress.WriteLine("Done.");

      //Assert
      returnCode.Should().Be(expectedCode);
      result.Should().Be(expectedResult);
    }

    [TestCase("", null, 0)]
    [TestCase("--scenario systemInfo", "systemInfo", 0)]
    [TestCase("--scenario systemInfo remote --host dummy", "systemInfo Host:'dummy' Port:22 User:'' KeyFile:''", 0)]
    [TestCase("remote --host dummy --scenario systemInfo", "systemInfo Host:'dummy' Port:22 User:'' KeyFile:''", 0)]
    [TestCase("--scenario systemInfo remote --user root --host dummy --privkeyfile=\"D:\\Data\\test data.txt\"", "systemInfo Host:'dummy' Port:22 User:'root' KeyFile:'D:\\Data\\test data.txt'", 0)]
    public void RemoteHostParseTest(string args, string? expectedResult, int expectedCode)
    {
      string? result = null;

      //Arrange
      var commandLine = new CommandLine("V1.0");

      commandLine.RootCommand.SetAction(parseResult =>
      {
        TestContext.Progress.WriteLine("RootCommand");
        return 0;
      });
      //commandLine.RemoteCommand.SetAction(parseResult =>
      //{
      //  TestContext.Progress.WriteLine("RemoteCommand");
      //  //FileInfo? fileToParse = parseResult.GetValue(fileOption);
      //  //result = fileToParse.FullName;
      //  return 0;
      //});

      //Act
      TestContext.Progress.WriteLine("Parsing...");
      ParseResult parseResult = commandLine.RootCommand.Parse(args);
      TestContext.Progress.WriteLine($"ParsedArgs:'{args}', Errors:{parseResult.Errors.Count}");

      TestContext.Progress.WriteLine("Invoking won't work -> manually...");
      
      //var returnCode = parseResult.Invoke();
      int RunMain(string? scenario, CommandResult? remoteResult)
      {
        if (scenario is not null)
        {
          result = scenario;
        }
        if (remoteResult is not null)
        {
          if (!string.IsNullOrEmpty(result))
            result += " ";
          result += $"Host:'{remoteResult.GetValue(CommandLine.HostOption)}' Port:{remoteResult.GetValue(CommandLine.PortOption)} User:'{remoteResult.GetValue(CommandLine.UserOption)}' KeyFile:'{remoteResult.GetValue(CommandLine.PrivkeyfileOption)}'";
        }


        return 0;
      }

      var scenario = parseResult.GetValue(CommandLine.ScenarioOption);
      var remoteResult = parseResult.GetResult(commandLine.RemoteCommand);
      int returnCode = RunMain(scenario, remoteResult);

      TestContext.Progress.WriteLine($"ReturnCode:{returnCode} Result:'{result}'");

      if (parseResult.Errors.Any())
      {
        TestContext.Progress.WriteLine($"{parseResult.Errors.Count} Errors:");
        foreach (var parseError in parseResult.Errors)
        {
          TestContext.Progress.WriteLine($"ParseError: {parseError}");
        }
      }

      TestContext.Progress.WriteLine("Done.");

      //Assert
      returnCode.Should().Be(expectedCode);
      result.Should().Be(expectedResult);
    }

    [TestCase("remote --host h --user u --privkeyfile KEY", "h", "u", 22, "KEY", null)]
    [TestCase("remote -h h -u u -p 2222 -i KEY", "h", "u", 2222, "KEY", null)]
    [TestCase("remote --config stored", "storedHost", "storedUser", 2200, null, "secret")]
    [TestCase("remote -c stored --user u --port 22", "storedHost", "u", 22, null, "secret")]
    public void CreateRemoteConfigTest(string args, string host, string user, int port, string? keyFile, string? password)
    {
      var parseResult = new CommandLine("V1.0").RootCommand.Parse(args);
      parseResult.Errors.Should().BeEmpty();

      var config = CommandLine.CreateRemoteConfig(parseResult, FindStoredConfig);

      config.Host.Should().Be(host);
      config.Username.Should().Be(user);
      config.Port.Should().Be(port);
      config.PrivateKeyPath.Should().Be(keyFile is null ? null : Path.GetFullPath(keyFile));
      config.Password.Should().Be(password);
    }

    [TestCase("remote --host h --user u --privkeyfile ~/.ssh/KEY")]
    [TestCase("remote --config stored -i ~/.ssh/KEY")]
    public void CreateRemoteConfigReplacesTildeInKeyFileTest(string args)
    {
      var parseResult = new CommandLine("V1.0").RootCommand.Parse(args);

      CommandLine.CreateRemoteConfig(parseResult, FindStoredConfig).PrivateKeyPath.Should()
        .Be(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "KEY"));
    }

    [TestCase("remote --config stored", "stored storedUser@storedHost")]
    [TestCase("remote --config stored --host STOREDHOST", "stored storedUser@STOREDHOST")]
    [TestCase("remote --config stored --host other", "storedUser@other")]
    [TestCase("remote --host h --user u --privkeyfile KEY", "u@h")]
    public void CreateRemoteConfigShowsNameOnlyForItsHostTest(string args, string expectedText)
    {
      var parseResult = new CommandLine("V1.0").RootCommand.Parse(args);

      CommandLine.CreateRemoteConfig(parseResult, FindStoredConfig).GetDisplayText().Should().Be(expectedText);
    }

    [TestCase("remote --config stored --user u", "storedKey")]
    [TestCase("remote --config stored --host other", null)]
    public void CreateRemoteConfigUsesHostKeyOnlyForItsHostTest(string args, string? expectedKey)
    {
      var parseResult = new CommandLine("V1.0").RootCommand.Parse(args);

      CommandLine.CreateRemoteConfig(parseResult, FindStoredConfig).HostKey.Should().Be(expectedKey);
    }

    [TestCase("remote --config unknown", "*'unknown'*")]
    [TestCase("remote --host h --privkeyfile KEY", "*--user*")]
    [TestCase("remote --host h --user u", "*--privkeyfile*")]
    [TestCase("remote --config stored --port 70000", "*port*")]
    public void CreateRemoteConfigRejectsInvalidInputTest(string args, string expectedMessage)
    {
      var parseResult = new CommandLine("V1.0").RootCommand.Parse(args);

      var act = () => CommandLine.CreateRemoteConfig(parseResult, FindStoredConfig);

      act.Should().Throw<ArgumentException>().WithMessage(expectedMessage);
    }

    [Test]
    public void RemoteWithoutHostAndConfigIsAnErrorTest()
    {
      new CommandLine("V1.0").RootCommand.Parse("remote --user root").Errors.Should().ContainSingle();
    }

    private static RemoteSystemConfig? FindStoredConfig(string name) => name != "stored"
      ? null
      : new RemoteSystemConfig { Name = name, Host = "storedHost", Username = "storedUser", Port = 2200, Password = "secret", HostKey = "storedKey" };

    //[TestCase("--remote myhost root", "myhost", "root", 22, null, null)]
    //[TestCase("--remote myhost root 2222", "myhost", "root", 2222, null, null)]
    //[TestCase("--remote myhost root 2222 \"C:\\keys\\id_rsa\"", "myhost", "root", 2222, "C:\\keys\\id_rsa", null)]
    //[TestCase("--remote myhost root 2222 \"C:\\keys\\id_rsa\" \"secret\"", "myhost", "root", 2222, "C:\\keys\\id_rsa",
    //  "secret")]
    //public void RemoteOption_ParsesToRemoteSystemConfig(
    //  string commandLine,
    //  string expectedHost,
    //  string expectedUsername,
    //  int expectedPort,
    //  string? expectedPrivateKeyPath,
    //  string? expectedPassword)
    //{
    //  RemoteSystemConfig? config = null;
    //  RootCommand rootCommand = CreateRootCommand(() => config);

    //  ParseResult parseResult = rootCommand.Parse(commandLine);
    //  parseResult.Errors.Should().BeEmpty();

    //  var returnCode = parseResult.Invoke();
    //  returnCode.Should().Be(0);

    //  config.Should().NotBeNull();
    //  config!.Host.Should().Be(expectedHost);
    //  config.Username.Should().Be(expectedUsername);
    //  config.Port.Should().Be(expectedPort);
    //  config.PrivateKeyPath.Should().Be(expectedPrivateKeyPath);
    //  config.Password.Should().Be(expectedPassword);
    //}

    //private static RootCommand CreateRootCommand(Func<RemoteSystemConfig?> getConfig)
    //{
    //  RootCommand rootCommand = new("Sample app for System.CommandLine");

    //  Option<string[]> remoteOption = new("--remote")
    //  {
    //    Description = "Remote target: <host> <username> [port] [privateKeyPath] [password]"
    //  };
    //  remoteOption.Arity = new ArgumentArity(2, 5);
    //  remoteOption.AllowMultipleArgumentsPerToken = true;

    //  rootCommand.Options.Add(remoteOption);

    //  rootCommand.SetAction(parseResult =>
    //  {
    //    var tokens = parseResult.GetValue(remoteOption);
    //    if (tokens is null || tokens.Length < 2)
    //    {
    //      return 1;
    //    }

    //    var host = tokens[0];
    //    var username = tokens[1];

    //    var port = 22;
    //    if (tokens.Length >= 3 && !string.IsNullOrWhiteSpace(tokens[2]))
    //    {
    //      if (!int.TryParse(tokens[2], out port))
    //      {
    //        return 1;
    //      }
    //    }

    //    string? privateKeyPath = tokens.Length >= 4 ? tokens[3] : null;
    //    string? password = tokens.Length >= 5 ? tokens[4] : null;

    //    var current = getConfig();
    //    if (current is null)
    //    {
    //      return 1;
    //    }

    //    current.Host = host;
    //    current.Username = username;
    //    current.Port = port;
    //    current.PrivateKeyPath = string.IsNullOrWhiteSpace(privateKeyPath) ? null : privateKeyPath;
    //    current.Password = string.IsNullOrWhiteSpace(password) ? null : password;

    //    return 0;
    //  });

    //  return rootCommand;
    //}
  }
}