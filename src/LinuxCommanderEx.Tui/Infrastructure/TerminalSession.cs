using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Win32.SafeHandles;
using Renci.SshNet;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// Connects the console with a shell on the managed system. The user interface must not be running, as it reads the same keys.
/// A remote system is used with the existing connection, so the user does not have to log in again.
/// </summary>
public static class TerminalSession
{
  private static readonly TimeSpan InitialLineDelay = TimeSpan.FromMilliseconds(250);

  /// <summary>
  /// Opens a shell and returns when it is closed. Errors are shown in the console.
  /// </summary>
  public static void Run(CommandExecutorProvider provider, TerminalRequest request)
  {
    // Ctrl+C is meant for the programs in the shell
    ConsoleCancelEventHandler ignoreCancel = (_, e) => e.Cancel = true;
    Console.CancelKeyPress += ignoreCancel;
    try
    {
      Console.Clear();
      Console.WriteLine($"Terminal on {provider.CurrentSystem?.DisplayText}. Enter 'exit' to return to LinuxCommanderEx.");
      if (provider.IsRemote)
        RunRemote(provider, request);
      else if (provider.CurrentSystem is not null)
        RunLocal(request);
      else
        throw new InvalidOperationException("No system is selected.");
    }
    catch (Exception ex)
    {
      Console.WriteLine($"\nThe terminal could not be opened: {ex.Message}\nPress Enter to return.");
      Console.ReadLine();
    }
    finally
    {
      Console.CancelKeyPress -= ignoreCancel;
    }
  }

  private static void RunLocal(TerminalRequest request)
  {
    var startInfo = new ProcessStartInfo { UseShellExecute = false };
    if (request.Command is { } command)
    {
      startInfo.FileName = "/bin/sh";
      startInfo.ArgumentList.Add("-c");
      startInfo.ArgumentList.Add(command);
    }
    else
    {
      startInfo.FileName = Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } shell ? shell : "/bin/sh";
    }

    startInfo.WorkingDirectory = request.Folder is { } folder && Directory.Exists(folder)
      ? folder
      : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("The shell did not start.");
    process.WaitForExit();
    // The command of a container may have failed at once, and its message would disappear
    if (request.Command is not null && process.ExitCode != 0)
      throw new InvalidOperationException($"the command has ended with exit code {process.ExitCode}.");
  }

  private static void RunRemote(CommandExecutorProvider provider, TerminalRequest request)
  {
    // On Windows, the name of the terminal is not set, but all supported ones understand the same as xterm
    var terminal = Environment.GetEnvironmentVariable("TERM") is { Length: > 0 } name ? name : "xterm-256color";
    var (columns, rows) = (Console.WindowWidth, Console.WindowHeight);
    using var shell = provider.OpenShellAsync(terminal, columns, rows).GetAwaiter().GetResult()
                      ?? throw new InvalidOperationException("The system is not connected.");
    using var console = RawConsole.Open();

    var hasEnded = false;
    var input = new Thread(() =>
    {
      try
      {
        while (console.Read() is { Length: > 0 } bytes && !Volatile.Read(ref hasEnded))
        {
          shell.Write(bytes, 0, bytes.Length);
          shell.Flush();
        }
      }
      catch (Exception)
      {
        // The shell was closed
      }
    }) { IsBackground = true };
    input.Start();

    // The space keeps the line out of the history of most shells
    var initialLine = request.Command is { } command ? $" exec {command}\r"
      : request.Folder is { } folder ? $" cd {ShellHelper.Quote(folder)}\r"
      : null;
    var isLineSent = initialLine is null;
    // Before the shell is ready, the line would be shown twice
    using var initialLineTimer = new Timer(_ => TryWrite(shell, initialLine));
    using (new Timer(_ => UpdateSize(shell, ref columns, ref rows), null, 500, 500))
    {
      try
      {
        var buffer = new byte[16384];
        while (shell.Read(buffer, 0, buffer.Length) is > 0 and var count)
        {
          console.Write(buffer.AsSpan(0, count));
          if (isLineSent) continue;

          initialLineTimer.Change(InitialLineDelay, Timeout.InfiniteTimeSpan);
          isLineSent = true;
        }
      }
      catch (Exception ex) when (ex is ObjectDisposedException or Renci.SshNet.Common.SshException or IOException)
      {
        // The connection was lost
      }
    }

    // Reading a key cannot be cancelled, so the thread waits for one more
    Volatile.Write(ref hasEnded, true);
    console.Write("\r\n[The terminal is closed. Press any key to return.]"u8);
    input.Join();
  }

  private static void TryWrite(ShellStream shell, string? text)
  {
    try
    {
      shell.Write(text);
      shell.Flush();
    }
    catch (Exception)
    {
      // The shell was closed in the meantime
    }
  }

  private static void UpdateSize(ShellStream shell, ref int columns, ref int rows)
  {
    try
    {
      var (newColumns, newRows) = (Console.WindowWidth, Console.WindowHeight);
      if (newColumns == columns && newRows == rows) return;

      (columns, rows) = (newColumns, newRows);
      shell.ChangeWindowSize((uint)columns, (uint)rows, 0, 0);
    }
    catch (Exception)
    {
      // The shell was closed in the meantime
    }
  }

  /// <summary>
  /// The console without any processing: all keys and the complete output are passed unchanged. Disposing restores the settings.
  /// </summary>
  private abstract class RawConsole : IDisposable
  {
    public static RawConsole Open() => OperatingSystem.IsWindows() ? new WindowsConsole() : new UnixConsole();

    /// <summary>
    /// Waits for input
    /// </summary>
    /// <returns>The input in UTF-8; empty at its end</returns>
    public abstract byte[] Read();

    public abstract void Write(ReadOnlySpan<byte> output);

    public abstract void Dispose();
  }

  private sealed class UnixConsole : RawConsole
  {
    private const int TcsaFlush = 2;

    // More than the structure needs on any platform. Its content depends on the platform and is not used.
    private readonly byte[] _oldSettings = new byte[256];

    // The input stream of the class Console would edit and print the lines itself
    private readonly FileStream _input = new(new SafeFileHandle(0, ownsHandle: false), FileAccess.Read, bufferSize: 0);
    private readonly Stream _output = Console.OpenStandardOutput();

    public UnixConsole()
    {
      if (tcgetattr(0, _oldSettings) != 0) throw new InvalidOperationException("This is not a terminal.");

      var settings = (byte[])_oldSettings.Clone();
      cfmakeraw(settings);
      tcsetattr(0, TcsaFlush, settings);
    }

    public override byte[] Read()
    {
      var buffer = new byte[4096];
      return buffer[.._input.Read(buffer, 0, buffer.Length)];
    }

    public override void Write(ReadOnlySpan<byte> output)
    {
      _output.Write(output);
      _output.Flush();
    }

    public override void Dispose() => tcsetattr(0, TcsaFlush, _oldSettings);

    [DllImport("libc")]
    private static extern int tcgetattr(int descriptor, [Out] byte[] settings);

    [DllImport("libc")]
    private static extern int tcsetattr(int descriptor, int when, [In] byte[] settings);

    [DllImport("libc")]
    private static extern void cfmakeraw([In, Out] byte[] settings);
  }

  private sealed class WindowsConsole : RawConsole
  {
    private const int InputHandle = -10;
    private const int OutputHandle = -11;

    // Ctrl+C as a key, line input, echo, window events and mouse events
    private const uint ProcessedInputs = 0x1 | 0x2 | 0x4 | 0x8 | 0x10;
    private const uint VirtualTerminalInput = 0x200;

    // Processed output, escape sequences, and no automatic carriage return
    private const uint VirtualTerminalOutput = 0x1 | 0x4 | 0x8;

    private readonly nint _input = GetStdHandle(InputHandle);
    private readonly nint _output = GetStdHandle(OutputHandle);
    private readonly uint _oldInputMode;
    private readonly uint _oldOutputMode;

    // A character may be split into two parts
    private readonly Encoder _encoder = new UTF8Encoding(false).GetEncoder();
    private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();

    public WindowsConsole()
    {
      if (GetConsoleMode(_input, out _oldInputMode) == 0 || GetConsoleMode(_output, out _oldOutputMode) == 0)
        throw new InvalidOperationException("This is not a console.");

      SetConsoleMode(_input, _oldInputMode & ~ProcessedInputs | VirtualTerminalInput);
      SetConsoleMode(_output, _oldOutputMode | VirtualTerminalOutput);
    }

    public override byte[] Read()
    {
      var characters = new char[2048];
      var bytes = new byte[8192];
      int length;
      do
      {
        if (ReadConsoleW(_input, characters, (uint)characters.Length, out var count, 0) == 0) return [];
        length = _encoder.GetBytes(characters, 0, (int)count, bytes, 0, flush: false);
      } while (length == 0);

      return bytes[..length];
    }

    public override void Write(ReadOnlySpan<byte> output)
    {
      var characters = new char[output.Length + 1];
      var length = _decoder.GetChars(output, characters, flush: false);
      Console.Out.Write(characters, 0, length);
      Console.Out.Flush();
    }

    public override void Dispose()
    {
      SetConsoleMode(_input, _oldInputMode);
      SetConsoleMode(_output, _oldOutputMode);
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    private static extern int GetConsoleMode(nint handle, out uint mode);

    [DllImport("kernel32.dll")]
    private static extern int SetConsoleMode(nint handle, uint mode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int ReadConsoleW(nint handle, [Out] char[] buffer, uint length, out uint count, nint control);
  }
}
