using YamlDotNet.Serialization;

namespace LinuxCommanderEx.Core.Configuration;

/// <summary>
/// Source-generated YAML access, because the reflection of YamlDotNet does not work with native AOT.
/// Every class in the configuration file must be listed here.
/// </summary>
[YamlStaticContext]
[YamlSerializable(typeof(RemoteSystemsConfig))]
[YamlSerializable(typeof(RemoteSystemConfig))]
public partial class RemoteSystemsYamlContext : StaticContext
{
}
