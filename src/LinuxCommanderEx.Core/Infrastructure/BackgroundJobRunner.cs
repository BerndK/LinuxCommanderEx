using System.Globalization;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A script that runs on the managed system independently of this application
/// </summary>
/// <param name="Folder">Folder on the managed system that contains the script and its output</param>
public record BackgroundJob(string Folder);

/// <param name="Output">What was printed since the last call</param>
/// <param name="ExitCode">Null while the script is running</param>
public record BackgroundJobProgress(byte[] Output, int? ExitCode);

/// <summary>
/// Runs scripts that take a long time and must not be interrupted, e.g. the installation of packages. They go on if the
/// connection is lost or the application ends, because their output goes to a file and not to the connection.
/// </summary>
public partial class BackgroundJobRunner(ICommandExecutor executor)
{
  private const int MaxChunk = 500_000;

  [GeneratedRegex(@"^/[A-Za-z0-9_./-]*/lcx-job\.[A-Za-z0-9]+\z")]
  private static partial Regex FolderRegex();

  /// <summary>
  /// Starts a script for sh. The script itself is not visible in the process list.
  /// </summary>
  /// <param name="script">The script. It runs completely as root or completely without, so <c>$s</c> is not available.</param>
  /// <param name="errorMessage">Start of the exception message if it cannot be started</param>
  /// <param name="asRoot">Whether the script needs root</param>
  /// <param name="cancellationToken">Cancels waiting for the start, but not the script</param>
  public async Task<BackgroundJob> StartAsync(string script, string errorMessage, bool asRoot, CancellationToken cancellationToken = default)
  {
    // The environment is set again, because sudo resets it
    var content = $"PATH=\"$PATH:/usr/local/sbin:/usr/sbin:/sbin\"; LC_ALL=C.UTF-8; export PATH LC_ALL\n{script}\n".ReplaceLineEndings("\n");
    var output = await executor.ExecuteOrThrowAsync(
      """
      $s true || exit 1
      d=$(mktemp -d /tmp/lcx-job.XXXXXXXXXX) || exit 1
      base64 -d > "$d/run.sh" && : > "$d/log" || exit 1
      nohup setsid sh -c '$1 sh "$2/run.sh" >> "$2/log" 2>&1 < /dev/null; echo $? > "$2/code"; mv "$2/code" "$2/exit"' job "$s" "$d" \
        > /dev/null 2>&1 < /dev/null &
      echo "$d"
      """, errorMessage,
      (asRoot ? ScriptOptions.RootRequired : ScriptOptions.NoRoot) with { Input = ConfigFileStore.EncodeInput(content) }, cancellationToken);

    var folder = output.Trim();
    return FolderRegex().IsMatch(folder) ? new BackgroundJob(folder) : throw new InvalidOperationException($"{errorMessage}: unexpected output");
  }

  /// <summary>
  /// Reads the next part of the output
  /// </summary>
  /// <param name="job">The job</param>
  /// <param name="offset">Number of bytes that were read before</param>
  /// <param name="cancellationToken">Cancels reading</param>
  public async Task<BackgroundJobProgress> ReadAsync(BackgroundJob job, long offset, CancellationToken cancellationToken = default)
  {
    // The exit code is read first. Otherwise, the last lines could be missed.
    var output = await executor.ExecuteOrThrowAsync(
      $"""
       d={ShellHelper.Quote(job.Folder)}
       [ -f "$d/log" ] || [ -f "$d/exit" ] || exit 1
       if [ -f "$d/exit" ]; then cat "$d/exit"; else echo -; fi
       tail -c +{offset + 1} "$d/log" | head -c {MaxChunk} | base64
       """, "The output is not available any more", ScriptOptions.NoRoot with { IsSensitive = true }, cancellationToken);

    var parts = output.Split('\n', 2);
    var content = Convert.FromBase64String(parts.ElementAtOrDefault(1) ?? string.Empty);
    // There may be more than one part left
    var hasEnded = int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var exitCode) && content.Length < MaxChunk;
    return new BackgroundJobProgress(content, hasEnded ? exitCode : null);
  }

  /// <summary>
  /// Deletes the output of a job that has ended
  /// </summary>
  public async Task DeleteAsync(BackgroundJob job, CancellationToken cancellationToken = default)
  {
    if (!FolderRegex().IsMatch(job.Folder)) throw new ArgumentException("This is not the folder of a job.", nameof(job));

    await executor.ExecuteAsync($"rm -rf -- {ShellHelper.Quote(job.Folder)}", cancellationToken: cancellationToken);
  }
}
