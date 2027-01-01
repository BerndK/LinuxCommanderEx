using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace LinuxCommanderEx.Core.Configuration;

/// <summary>
/// Loads and saves the remote systems. Each one is identified by its name; several can have the same host.
/// </summary>
public class RemoteSystemConfigService
{
    private readonly string _configPath;
    private readonly IDeserializer _deserializer;
    private readonly ISerializer _serializer;

    public const string FileName = "remotesystems.yaml";

    /// <param name="configPath">Path of the configuration file. It does not have to exist.</param>
    public RemoteSystemConfigService(string configPath)
    {
        _configPath = configPath;

        _deserializer = new StaticDeserializerBuilder(new RemoteSystemsYamlContext())
            .WithNamingConvention(PascalCaseNamingConvention.Instance)
            .Build();
            
        _serializer = new StaticSerializerBuilder(new RemoteSystemsYamlContext())
            .WithNamingConvention(PascalCaseNamingConvention.Instance)
            .Build();
    }

    public List<RemoteSystemConfig> LoadAll()
    {
        try
        {
            return Read();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading remote systems: {ex.Message}");
            return new List<RemoteSystemConfig>();
        }
    }

    /// <summary>
    /// Changes must use this method instead of <see cref="LoadAll"/>, so that they do not overwrite an unreadable file
    /// </summary>
    private List<RemoteSystemConfig> Read()
    {
        if (!File.Exists(_configPath))
            return new List<RemoteSystemConfig>();

        var yaml = File.ReadAllText(_configPath);
        return _deserializer.Deserialize<RemoteSystemsConfig>(yaml)?.RemoteSystems ?? new List<RemoteSystemConfig>();
    }

    public void SaveAll(List<RemoteSystemConfig> remoteSystems)
    {
        try
        {
            var config = new RemoteSystemsConfig
            {
                RemoteSystems = remoteSystems
            };

            var yaml = _serializer.Serialize(config);
            PrivateFile.WriteAllText(_configPath, yaml); // may contain passwords
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error saving remote systems: {ex.Message}");
            throw;
        }
    }

    public RemoteSystemConfig? GetByName(string name)
    {
        var systems = LoadAll();
        return systems.FirstOrDefault(s => IsSameName(s.Name, name));
    }

    /// <summary>
    /// Checks whether another system already has a name. Upper and lower case do not matter, as in <see cref="GetByName"/>.
    /// </summary>
    /// <param name="name">The name to check</param>
    /// <param name="editedSystem">The system that is being edited and may keep its name, or null for a new one</param>
    public bool IsNameUsed(string name, RemoteSystemConfig? editedSystem = null)
    {
        var systems = LoadAll();
        return IsNameUsed(systems, name, editedSystem is null ? -1 : FindIndex(systems, editedSystem));
    }

    /// <summary>
    /// Returns a copy of a system with an unused name, e.g. "server (copy)" or "server (copy 2)". The copy is not saved.
    /// </summary>
    public RemoteSystemConfig CreateCopy(RemoteSystemConfig config)
    {
        var systems = LoadAll();
        var baseName = string.IsNullOrWhiteSpace(config.Name) ? config.Host : config.Name.Trim();
        var name = $"{baseName} (copy)";
        for (var number = 2; IsNameUsed(systems, name, -1); number++)
            name = $"{baseName} (copy {number})";

        return config.CopyWithName(name);
    }

    /// <exception cref="InvalidOperationException">The name is already used</exception>
    public void Add(RemoteSystemConfig config)
    {
        var systems = Read();
        ThrowIfNameUsed(systems, config.Name, -1);
        systems.Add(config);
        SaveAll(systems);
    }

    /// <exception cref="InvalidOperationException">The system does not exist, or the new name is already used</exception>
    public void Update(RemoteSystemConfig oldConfig, RemoteSystemConfig newConfig)
    {
        var systems = Read();
        var index = GetIndex(systems, oldConfig);
        ThrowIfNameUsed(systems, newConfig.Name, index);
        systems[index] = newConfig;
        SaveAll(systems);
    }

    /// <summary>
    /// Deletes exactly one system
    /// </summary>
    /// <exception cref="InvalidOperationException">The system does not exist</exception>
    public void Delete(RemoteSystemConfig config)
    {
        var systems = Read();
        systems.RemoveAt(GetIndex(systems, config));
        SaveAll(systems);
    }

    private static int GetIndex(List<RemoteSystemConfig> systems, RemoteSystemConfig config)
    {
        var index = FindIndex(systems, config);
        return index >= 0 ? index : throw new InvalidOperationException($"The remote system '{config.GetDisplayText()}' does not exist any more.");
    }

    /// <summary>
    /// A file that was edited manually may contain a name twice, so the other values are compared, too
    /// </summary>
    private static int FindIndex(List<RemoteSystemConfig> systems, RemoteSystemConfig config) =>
        systems.FindIndex(s => s.Name == config.Name && s.Host == config.Host && s.Username == config.Username
            && s.Port == config.Port && s.PrivateKeyPath == config.PrivateKeyPath && s.Password == config.Password);

    private static void ThrowIfNameUsed(List<RemoteSystemConfig> systems, string name, int ignoredIndex)
    {
        if (IsNameUsed(systems, name, ignoredIndex))
            throw new InvalidOperationException($"A remote system with the name '{name}' already exists.");
    }

    private static bool IsNameUsed(List<RemoteSystemConfig> systems, string name, int ignoredIndex) =>
        systems.Where((s, index) => index != ignoredIndex && IsSameName(s.Name, name)).Any();

    private static bool IsSameName(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Opens a connection and executes a command. Throws an exception if that fails.
    /// </summary>
    public async Task TestConnectionAsync(RemoteSystemConfig config, ILogger<SshCommandExecutor> sshLogger, HostKeyVerifier hostKeyVerifier, CancellationToken cancellationToken = default)
    {
        using var testExecutor = new SshCommandExecutor(sshLogger, config, hostKeyVerifier);
        await testExecutor.ExecuteOrThrowAsync("true", "The test command failed", cancellationToken: cancellationToken);
    }
}
