using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Reads and writes JSON files that may also be edited by the user. Comments are lost.
/// </summary>
public static class JsonFile
{
  /// <summary>
  /// Reads a file. The keys are not case-sensitive.
  /// </summary>
  /// <returns>The content; empty if the file does not exist</returns>
  public static JsonObject Read(string path)
  {
    var nodeOptions = new JsonNodeOptions { PropertyNameCaseInsensitive = true };
    if (!File.Exists(path))
      return new JsonObject(nodeOptions);

    // Same tolerance as the JSON configuration provider
    var node = JsonNode.Parse(File.ReadAllText(path), nodeOptions,
      new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    return node as JsonObject
           ?? throw new InvalidDataException($"'{path}' does not contain a JSON object.");
  }

  /// <summary>
  /// Writes a file. The folder is created if it does not exist.
  /// </summary>
  public static void Write(string path, JsonObject root)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

    // Write to a temporary file first, so that a failure cannot leave a truncated configuration behind
    var tempPath = path + ".tmp";
    using (var stream = File.Create(tempPath))
    using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
           {
             Indented = true,
             Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
           }))
    {
      root.WriteTo(writer);
    }

    File.Move(tempPath, path, overwrite: true);
  }
}
