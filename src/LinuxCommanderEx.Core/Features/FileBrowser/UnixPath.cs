namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// Functions for the paths of Linux systems. They do not depend on the system that runs the application.
/// </summary>
public static class UnixPath
{
  public static string Combine(string folder, string name) => folder.EndsWith('/') ? folder + name : $"{folder}/{name}";

  public static string GetFullPath(string folder, string input)
  {
    var parts = new List<string>();
    foreach (var part in (input.StartsWith('/') ? input : Combine(folder, input)).Split('/'))
    {
      if (part == "..")
      {
        if (parts.Count > 0)
          parts.RemoveAt(parts.Count - 1);
      }
      else if (part is not ("" or "."))
      {
        parts.Add(part);
      }
    }

    return "/" + string.Join('/', parts);
  }

  public static string? GetParent(string path)
  {
    path = GetFullPath("/", path);
    return path == "/" ? null : path[..Math.Max(1, path.LastIndexOf('/'))];
  }

  public static string GetName(string path) => path.TrimEnd('/').Split('/')[^1];

  public static string? ValidateName(string name) =>
    name.Length == 0 ? "Enter a name."
    : name is "." or ".." ? $"'{name}' cannot be used as a name."
    : name.Contains('/') || name.Contains('\0') ? $"The name '{name}' must not contain slashes."
    : null;
}
