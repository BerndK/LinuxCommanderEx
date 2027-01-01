using System.Text;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.EnvironmentVariables;

/// <summary>
/// Implementation of the environment variable service. File contents are transferred Base64-encoded,
/// so that neither the shell nor the executor can change them.
/// </summary>
public class EnvironmentVariableService : IEnvironmentVariableService
{
  private const string BackupSuffix = ".lxc-bak";
  private const string StartMarker = "LXC_ENV_START";
  private const string EndMarker = "LXC_ENV_END";

  private static readonly EnvironmentFile SystemFile =
    new("/etc/environment", EnvironmentVariableScope.System, EnvironmentFileFormat.PamEnvironment);

  // Throws for invalid bytes: writing back replacement characters would damage the file
  private static readonly UTF8Encoding StrictUtf8 = new(false, true);

  // The values of variables may be secret
  private static readonly ScriptOptions Sensitive = new() { IsSensitive = true };

  private readonly ICommandExecutor _executor;
  private readonly ILogger<EnvironmentVariableService> _logger;

  public EnvironmentVariableService(ICommandExecutor executor, ILogger<EnvironmentVariableService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<List<EnvironmentVariable>> GetAllAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving environment variables");

    var environment = await GetCurrentVariablesAsync(cancellationToken);

    var variables = new List<EnvironmentVariable>();
    foreach (var file in await GetFilesAsync(cancellationToken))
      variables.AddRange(EnvironmentFileEditor.Parse(await ReadFileAsync(file, cancellationToken), file));

    var definedNames = variables.Select(v => v.Name).ToHashSet();
    return variables
      .Select(v => v with
      {
        CurrentValue = environment.GetValueOrDefault(v.Name),
        State = EnvironmentVariableEvaluator.GetState(v, environment)
      })
      .Concat(environment.Where(s => !definedNames.Contains(s.Key)).Select(s => new EnvironmentVariable
      {
        Name = s.Key,
        Value = s.Value,
        CurrentValue = s.Value,
        Scope = EnvironmentVariableScope.Session
      }))
      .OrderBy(v => v.Scope)
      .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
      .ToList();
  }

  public async Task AddAsync(EnvironmentVariableScope scope, string name, string value, CancellationToken cancellationToken = default)
  {
    if (scope == EnvironmentVariableScope.Session)
      throw new ArgumentException("Variables can only be added to the system or user scope.");

    var files = (await GetFilesAsync(cancellationToken)).Where(f => f.Scope == scope).ToList();
    var target = files[0];
    EnvironmentFileEditor.Validate(target.Format, name, value);
    await EnsureNotDefinedAsync(files, name, cancellationToken);

    _logger.LogInformation("Adding environment variable {Name} to {Path}", name, target.Path);
    var content = await ReadFileAsync(target, cancellationToken);
    await WriteFileAsync(target, EnvironmentFileEditor.Add(content, target.Format, name, value), cancellationToken);
  }

  public async Task UpdateAsync(EnvironmentVariable variable, string name, string value, CancellationToken cancellationToken = default)
  {
    var file = GetEditableFile(variable);
    EnvironmentFileEditor.Validate(file.Format, name, value);
    if (name != variable.Name)
    {
      var files = (await GetFilesAsync(cancellationToken)).Where(f => f.Scope == file.Scope);
      await EnsureNotDefinedAsync(files, name, cancellationToken);
    }

    _logger.LogInformation("Changing environment variable {Name} in {Path}", variable.Name, file.Path);
    var content = await ReadFileAsync(file, cancellationToken);
    await WriteFileAsync(file, EnvironmentFileEditor.Update(content, variable, name, value), cancellationToken);
  }

  public async Task DeleteAsync(EnvironmentVariable variable, CancellationToken cancellationToken = default)
  {
    var file = GetEditableFile(variable);

    _logger.LogInformation("Deleting environment variable {Name} from {Path}", variable.Name, file.Path);
    var content = await ReadFileAsync(file, cancellationToken);
    await WriteFileAsync(file, EnvironmentFileEditor.Delete(content, variable), cancellationToken);
  }

  public async Task ApplyToServicesAsync(EnvironmentVariableScope scope, string name, string? value, CancellationToken cancellationToken = default)
  {
    if (scope == EnvironmentVariableScope.Session)
      throw new ArgumentException("Only the system and user scope have services.");
    var format = scope == EnvironmentVariableScope.System ? EnvironmentFileFormat.PamEnvironment : EnvironmentFileFormat.Shell;
    EnvironmentFileEditor.Validate(format, name, value ?? string.Empty);

    _logger.LogInformation("Applying environment variable {Name} to new services ({Scope})", name, scope);

    var arguments = $"unset-environment {name}";
    if (value is not null)
    {
      // systemd does not expand references
      if (scope == EnvironmentVariableScope.User)
        value = EnvironmentVariableEvaluator.Resolve(name, value, format, await GetCurrentVariablesAsync(cancellationToken));
      arguments = $"set-environment {ShellHelper.Quote($"{name}={value}")}";
    }

    var script = scope == EnvironmentVariableScope.System
      ? $"$s systemctl {arguments}"
      : $$"""
         export XDG_RUNTIME_DIR="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}"
         systemctl --user {{arguments}}
         """;
    await _executor.ExecuteOrThrowAsync(script, "Failed to apply the variable to services", GetOptions(scope), cancellationToken);
  }

  private static EnvironmentFile GetEditableFile(EnvironmentVariable variable) =>
    variable is { IsEditable: true, File: { } file }
      ? file
      : throw new InvalidOperationException($"{variable.Name} cannot be changed here.");

  private async Task EnsureNotDefinedAsync(IEnumerable<EnvironmentFile> files, string name, CancellationToken cancellationToken)
  {
    foreach (var file in files)
    {
      var variables = EnvironmentFileEditor.Parse(await ReadFileAsync(file, cancellationToken), file);
      if (variables.Any(v => v.Name == name))
        throw new InvalidOperationException($"{name} is already defined in {file.Path}.");
    }
  }

  /// <summary>
  /// Gets the files of all scopes. The first file of a scope receives new variables.
  /// </summary>
  private async Task<List<EnvironmentFile>> GetFilesAsync(CancellationToken cancellationToken)
  {
    // A bash login shell only reads the first of these files
    var output = await _executor.ExecuteOrThrowAsync(
      """
      for f in "$HOME/.bash_profile" "$HOME/.bash_login" "$HOME/.profile"; do [ -r "$f" ] && break; done
      echo "$f"
      echo "$HOME/.bashrc"
      """, "Failed to determine the home directory", Sensitive, cancellationToken);

    var userFiles = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Select(path => new EnvironmentFile(path, EnvironmentVariableScope.User, EnvironmentFileFormat.Shell,
        IsInteractiveOnly: path.EndsWith("/.bashrc")));
    return [SystemFile, .. userFiles];
  }

  /// <summary>
  /// Gets the variables of a login shell. Startup files may print anything, hence the markers.
  /// </summary>
  private async Task<Dictionary<string, string>> GetCurrentVariablesAsync(CancellationToken cancellationToken)
  {
    // The login shell inherits the environment of the script, so that must not be changed
    var output = await _executor.ExecuteOrThrowAsync(
      $"""
       c='echo; echo {StartMarker}; env -0 | base64; echo {EndMarker}'
       if command -v bash > /dev/null; then bash -lc "$c"; else sh -c "$c"; fi < /dev/null 2> /dev/null
       """, "Failed to read the environment", Sensitive with { KeepsEnvironment = true }, cancellationToken);

    var start = output.IndexOf(StartMarker, StringComparison.Ordinal);
    var end = output.LastIndexOf(EndMarker, StringComparison.Ordinal);
    if (start < 0 || end < start)
      throw new InvalidOperationException("Failed to read the environment: the login shell returned no variables.");

    var environment = Encoding.UTF8.GetString(Convert.FromBase64String(output[(start + StartMarker.Length)..end]));
    var variables = new Dictionary<string, string>();
    foreach (var entry in environment.Split('\0', StringSplitOptions.RemoveEmptyEntries))
    {
      var separator = entry.IndexOf('=');
      if (separator > 0 && entry[..separator] != "_") // _ is the last command of the shell
        variables[entry[..separator]] = entry[(separator + 1)..];
    }

    return variables;
  }

  /// <summary>
  /// Reads a file. A missing file is treated as empty; any other problem is an error, because the content is written back.
  /// </summary>
  private async Task<string> ReadFileAsync(EnvironmentFile file, CancellationToken cancellationToken)
  {
    var output = await _executor.ExecuteOrThrowAsync(
      $"""
       f={ShellHelper.Quote(file.Path)}
       [ ! -e "$f" ] || base64 < "$f"
       """, $"Failed to read {file.Path}", Sensitive, cancellationToken);
    try
    {
      return StrictUtf8.GetString(Convert.FromBase64String(output));
    }
    catch (DecoderFallbackException)
    {
      throw new InvalidOperationException($"{file.Path} is not encoded in UTF-8.");
    }
  }

  /// <summary>
  /// Replaces the content of a file. Owner, permissions and symbolic links are kept, the old content is backed up.
  /// </summary>
  private async Task WriteFileAsync(EnvironmentFile file, string content, CancellationToken cancellationToken)
  {
    // A syntax error in a startup file could prevent the user from logging in
    var check = file.Format == EnvironmentFileFormat.Shell
      ? "if command -v bash > /dev/null; then bash -n \"$t\" || exit 1; fi"
      : ":";

    await _executor.ExecuteOrThrowAsync(
      $"""
       f={ShellHelper.Quote(file.Path)}
       t=$(mktemp) || exit 1
       trap 'rm -f "$t"' EXIT
       printf %s '{Convert.ToBase64String(StrictUtf8.GetBytes(content))}' | base64 -d > "$t" || exit 1
       {check}
       if [ -e "$f" ]; then $s cp -p "$f" "$f{BackupSuffix}" || exit 1; fi
       $s tee "$f" < "$t" > /dev/null
       """, $"Failed to write {file.Path}", GetOptions(file.Scope), cancellationToken);
  }

  /// <summary>
  /// Changes of the system need root, changes of the user do not
  /// </summary>
  private static ScriptOptions GetOptions(EnvironmentVariableScope scope) =>
    scope == EnvironmentVariableScope.System ? Sensitive with { Root = RootAccess.Required } : Sensitive;
}
