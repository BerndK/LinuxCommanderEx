using LinuxCommanderEx.Core.Infrastructure;
using NUnit.Framework;
using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LinuxCommanderEx.Core.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinuxCommanderEx.Tests.Infrastructure
{
  public class SshClientTests
  {
    [Test, Explicit]
    public async Task SshFirstTest()
    {
      var connectionInfo = new ConnectionInfo("dummy", "root", new PrivateKeyAuthenticationMethod("root", new PrivateKeyFile(@"C:\Users\bklaiber\.ssh\id_rsa_pve")));
      
      using var sshClient = new SshClient(connectionInfo);
      Console.WriteLine("Connecting...");
      await sshClient.ConnectAsync(CancellationToken.None);
      Console.WriteLine($"Connected: {sshClient.IsConnected}");
      
      var command = sshClient.CreateCommand("ls -al");
      await command.ExecuteAsync(CancellationToken.None);
      var result = command.Result;
      Console.WriteLine($"Command output: {result}");
      sshClient.Disconnect();
      Console.WriteLine($"Connected: {sshClient.IsConnected}");
    }

    [Explicit]
    [TestCase("dummy", "root", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    [TestCase("dummy", "german", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    public async Task SshLocaleTest(string host, string username, string privateKeyPath)
    {
      var connectionInfo = new ConnectionInfo(host, username, 
        new PrivateKeyAuthenticationMethod(username, new PrivateKeyFile(privateKeyPath)));
      
      using var sshClient = new SshClient(connectionInfo);
      Console.WriteLine("Connecting...");
      await sshClient.ConnectAsync(CancellationToken.None);
      Console.WriteLine($"Connected: {sshClient.IsConnected}");
      
      var command = sshClient.CreateCommand("df -hT");
      await command.ExecuteAsync(CancellationToken.None);
      var result = command.Result;
      Console.WriteLine($"Command output: {result}");
      sshClient.Disconnect();
      Console.WriteLine($"Connected: {sshClient.IsConnected}");
    }
    
    [Explicit]
    [TestCase("dummy", "root", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    [TestCase("dummy", "german", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    public async Task SshLocaleWithRawCommandTest(string host, string username, string privateKeyPath)
    {
      var remoteConfig = new RemoteSystemConfig
      {
        Name = host,
        Host = host,
        Username = username,
        Port = 22,
        PrivateKeyPath = privateKeyPath
      };

      using var commandExecutor = HostKeyTests.Create(remoteConfig, new TestConfirmation(true));

      var result = await commandExecutor.ExecuteRawAsync("df -hT");
      Console.WriteLine($"Command output - Success:{result.IsSuccess} ExitCode:{result.ExitCode}\r\n{result.StandardOutput}");
    }

    [Explicit]
    [TestCase("dummy", "root", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    [TestCase("dummy", "german", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    public async Task SshLocaleWithScriptTest(string host, string username, string privateKeyPath)
    {
      var remoteConfig = new RemoteSystemConfig
      {
        Name = host,
        Host = host,
        Username = username,
        Port = 22,
        PrivateKeyPath = privateKeyPath
      };

      using var commandExecutor = HostKeyTests.Create(remoteConfig, new TestConfirmation(true));

      var result = await commandExecutor.ExecuteOrThrowAsync("df -hT", "df did not succeed", new ScriptOptions { RequiredTool = "df" });
      Console.WriteLine($"Command output:{result}");
    }

    [Explicit]
    [TestCase("dummy", "german", @"C:\Users\bklaiber\.ssh\id_rsa_pve")]
    public async Task SshCloseTest(string host, string username, string privateKeyPath)
    {
      var remoteConfig = new RemoteSystemConfig { Name = host, Host = host, Username = username, Port = 22, PrivateKeyPath = privateKeyPath };
      using var executor = HostKeyTests.Create(remoteConfig, new TestConfirmation(true));
      const string script = "echo \"$SSH_CONNECTION\"";
      var first = await executor.ExecuteOrThrowAsync(script, "Failed");
      Assert.That(await executor.ExecuteOrThrowAsync(script, "Failed"), Is.EqualTo(first), "the connection is reused");

      // A running command is completed, and the next step of a change still works, with a new connection
      var running = executor.ExecuteOrThrowAsync("sleep 2; echo done", "Failed");
      await Task.Delay(500);
      executor.CloseWhenIdle();
      Assert.That((await running).Trim(), Is.EqualTo("done"));
      Assert.That(await executor.ExecuteOrThrowAsync(script, "Failed"), Is.Not.EqualTo(first));

      executor.Dispose();
      Assert.ThrowsAsync<ObjectDisposedException>(() => executor.ExecuteOrThrowAsync(script, "Failed"));
    }
  }
}
