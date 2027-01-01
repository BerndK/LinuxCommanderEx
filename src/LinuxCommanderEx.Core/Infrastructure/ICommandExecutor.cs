using System.Diagnostics.CodeAnalysis;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Executes commands on the managed system.
/// </summary>
/// <remarks>
/// Use the methods without "Raw": their scripts run with sh, a fixed language and a complete path, so that the output
/// is the same on all systems. In the scripts, <c>$s</c> is the prefix for commands that need root, see
/// <see cref="RootAccess"/>. Values must be inserted with <see cref="ShellHelper.Quote"/>.
/// The Raw methods pass the command unchanged to the login shell of the user, with the language of the system.
/// Services share the executor: only its owner, the <see cref="CommandExecutorProvider"/>, may close the connection.
/// </remarks>
public interface ICommandExecutor
{
  /// <summary>
  /// Executes a script and returns the result, also if it fails. The caller must check it.
  /// </summary>
  /// <param name="script">The script for sh</param>
  /// <param name="options">The options; null for <see cref="ScriptOptions.NoRoot"/></param>
  /// <param name="cancellationToken">Cancels waiting for the script</param>
  Task<CommandResult> ExecuteAsync(
    string script,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Executes a script that must succeed, and returns its output
  /// </summary>
  /// <param name="script">The script for sh</param>
  /// <param name="errorMessage">Start of the exception message if the script fails</param>
  /// <param name="options">The options; null for <see cref="ScriptOptions.NoRoot"/></param>
  /// <param name="cancellationToken">Cancels waiting for the script</param>
  /// <returns>The standard output</returns>
  /// <exception cref="CommandException">The script has failed</exception>
  Task<string> ExecuteOrThrowAsync(
    string script,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Executes a script and parses the lines of its output with a regex. Its groups are mapped to the properties.
  /// </summary>
  /// <inheritdoc cref="ExecuteOrThrowAsync"/>
  Task<List<T>> ExecuteAndParseAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string script,
    string linePattern,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) where T : new();

  /// <summary>
  /// Executes a script and parses the lines of its output with a custom parser
  /// </summary>
  /// <inheritdoc cref="ExecuteOrThrowAsync"/>
  Task<List<T>> ExecuteAndParseAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string script,
    Func<string, T?> lineParser,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Executes a script and parses its output to a single object, or null if the pattern does not match
  /// </summary>
  /// <inheritdoc cref="ExecuteOrThrowAsync"/>
  Task<T?> ExecuteAndParseSingleAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string script,
    string pattern,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) where T : new();

  /// <summary>
  /// Executes a script and parses the lines of its output to dictionaries
  /// </summary>
  /// <inheritdoc cref="ExecuteOrThrowAsync"/>
  Task<List<Dictionary<string, string>>> ExecuteAndParseToDictionaryAsync(
    string script,
    string linePattern,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Executes an unchanged command and returns the result, also if it fails
  /// </summary>
  /// <param name="command">The command line for the login shell of the user</param>
  /// <param name="input">Text for the standard input, or null. It is never logged.</param>
  /// <param name="isSensitive">Whether the command or its output may contain secrets: neither of them is logged</param>
  /// <param name="cancellationToken">Cancels waiting for the command</param>
  Task<CommandResult> ExecuteRawAsync(
    string command,
    string? input = null,
    bool isSensitive = false,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Executes an unchanged command and parses output to a list of objects, or null if it fails
  /// </summary>
  Task<List<T>?> ExecuteAndParseRawAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string command,
    string linePattern,
    CancellationToken cancellationToken = default) where T : new();

  /// <summary>
  /// Executes an unchanged command and parses output to a list of objects using a custom parser, or null if it fails
  /// </summary>
  Task<List<T>?> ExecuteAndParseRawAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string command,
    Func<string, T?> lineParser,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Executes an unchanged command and parses output to a single object, or null if it fails
  /// </summary>
  Task<T?> ExecuteAndParseSingleRawAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string command,
    string pattern,
    CancellationToken cancellationToken = default) where T : new();

  /// <summary>
  /// Executes an unchanged command and returns parsed lines as dictionaries, or null if it fails
  /// </summary>
  Task<List<Dictionary<string, string>>?> ExecuteAndParseToDictionaryRawAsync(
    string command,
    string linePattern,
    CancellationToken cancellationToken = default);
}
