namespace LinuxCommanderEx.Core.Features.Containers;

/// <summary>
/// A container engine that can be used
/// </summary>
/// <param name="Tool">docker or podman</param>
/// <param name="UsesRoot">Whether it is run as root. With podman, each user has other containers.</param>
public record ContainerEngine(string Tool, bool UsesRoot)
{
  public string DisplayName => UsesRoot ? $"{Tool} (root)" : Tool;
}

/// <param name="Id">Identifies the container</param>
/// <param name="Name">Name</param>
/// <param name="Image">The image it was created from</param>
/// <param name="State">State, e.g. running or exited</param>
/// <param name="Status">State with its duration, e.g. Up 3 hours (healthy)</param>
/// <param name="Ports">Published ports</param>
public record Container(string Id, string Name, string Image, string State, string Status, string Ports)
{
  public bool IsRunning => State.Equals("running", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Current resource usage of a running container, as shown by the engine
/// </summary>
public record ContainerUsage(string Name, string Cpu, string Memory, string MemoryPercent, string Network, string Disk);

/// <param name="Id">Identifies the image</param>
/// <param name="Name">Name with its tag, or empty if a newer image has the name</param>
/// <param name="Size">Size</param>
/// <param name="Created">Age</param>
public record ContainerImage(string Id, string Name, string Size, string Created);

public record ContainerVolume(string Name, string Driver, string MountPoint);

public record ContainerState(IReadOnlyList<Container> Containers, IReadOnlyList<ContainerImage> Images, IReadOnlyList<ContainerVolume> Volumes);

public enum ContainerAction
{
  Start,
  Stop,
  Restart,
  Remove
}
