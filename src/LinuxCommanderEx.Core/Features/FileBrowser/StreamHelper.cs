namespace LinuxCommanderEx.Core.Features.FileBrowser;

internal static class StreamHelper
{
  public static async Task<byte[]> ReadStartAsync(this Stream stream, int maxBytes, CancellationToken cancellationToken)
  {
    using var result = new MemoryStream();
    var buffer = new byte[Math.Min(maxBytes, 64 * 1024)];
    int count;
    while (result.Length < maxBytes
           && (count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maxBytes - result.Length)), cancellationToken).ConfigureAwait(false)) > 0)
      result.Write(buffer, 0, count);
    return result.ToArray();
  }

  /// <param name="bytes">At least one byte more than the maximum if the file is longer</param>
  /// <param name="maxBytes">The maximum length</param>
  public static FileStart CreateFileStart(byte[] bytes, int maxBytes) =>
    new(bytes.Length > maxBytes ? bytes[..maxBytes] : bytes, bytes.Length > maxBytes);
}
