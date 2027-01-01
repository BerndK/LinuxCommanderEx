namespace LinuxCommanderEx.Core.Features.EnvironmentVariables;

/// <summary>
/// Service interface for system-wide and user-specific environment variables.
/// All methods throw an <see cref="InvalidOperationException"/> with a displayable message on failure
/// and an <see cref="ArgumentException"/> for invalid names or values.
/// </summary>
public interface IEnvironmentVariableService
{
  /// <summary>
  /// Lists the variables of all scopes
  /// </summary>
  Task<List<EnvironmentVariable>> GetAllAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Adds a variable to the system or user scope
  /// </summary>
  Task AddAsync(EnvironmentVariableScope scope, string name, string value, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes the name and value of a variable
  /// </summary>
  Task UpdateAsync(EnvironmentVariable variable, string name, string value, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a variable
  /// </summary>
  Task DeleteAsync(EnvironmentVariable variable, CancellationToken cancellationToken = default);

  /// <summary>
  /// Sets a variable for services that systemd starts from now on, until systemd is restarted. Running services are not affected.
  /// </summary>
  /// <param name="scope">System services, or the services of the current user</param>
  /// <param name="name">The name of the variable</param>
  /// <param name="value">The value as defined, or null to remove the variable</param>
  /// <param name="cancellationToken">Cancels the operation</param>
  Task ApplyToServicesAsync(EnvironmentVariableScope scope, string name, string? value, CancellationToken cancellationToken = default);
}
