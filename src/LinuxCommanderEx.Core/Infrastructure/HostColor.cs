using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A color that helps to recognize a host. It is calculated from its name, so it is the same after each start.
/// </summary>
/// <param name="Background">The color of the host</param>
/// <param name="Foreground">Black or white, whichever is easier to read on the background</param>
public record HostColor(RgbColor Background, RgbColor Foreground)
{
  private const int HueCount = 12;
  private static readonly double[] Lightnesses = [0.3, 0.7];

  /// <summary>
  /// Black and white for the local system. No host has this color.
  /// </summary>
  public static HostColor Local { get; } = new(new RgbColor(0, 0, 0), new RgbColor(255, 255, 255));

  /// <param name="host">The host name or address. Upper and lower case do not matter.</param>
  public static HostColor FromHost(string host)
  {
    var index = GetStableHash(host.Trim().ToLowerInvariant()) % (uint)(HueCount * Lightnesses.Length);
    var hue = index % HueCount * (360.0 / HueCount);
    var background = FromHsl(hue, 0.65, Lightnesses[index / HueCount]);

    return new HostColor(background, background.GetReadableTextColor());
  }

  /// <summary>
  /// FNV-1a hash. <see cref="string.GetHashCode()"/> would return another value after each start.
  /// </summary>
  private static uint GetStableHash(string text)
  {
    var hash = 2166136261;
    foreach (var c in text)
      hash = unchecked((hash ^ c) * 16777619);

    // Mix the upper bits into the lower ones, which select the color
    return hash ^ (hash >> 16);
  }

  private static RgbColor FromHsl(double hue, double saturation, double lightness)
  {
    var amplitude = saturation * Math.Min(lightness, 1 - lightness);
    return new RgbColor(GetChannel(0), GetChannel(8), GetChannel(4));

    byte GetChannel(int offset)
    {
      var k = (offset + hue / 30) % 12;
      return (byte)Math.Round(255 * (lightness - amplitude * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1)));
    }
  }
}

/// <summary>
/// A color without dependency on the user interface
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
  /// <summary>
  /// Contrast ratio according to WCAG: 1 (same color) to 21 (black and white). Text needs at least 4.5.
  /// </summary>
  public double GetContrast(RgbColor other)
  {
    var (a, b) = (GetLuminance(), other.GetLuminance());
    return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
  }

  /// <summary>
  /// Black or white, whichever is easier to read on this color
  /// </summary>
  public RgbColor GetReadableTextColor()
  {
    var (black, white) = (new RgbColor(0, 0, 0), new RgbColor(255, 255, 255));
    return GetContrast(white) >= GetContrast(black) ? white : black;
  }

  public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

  /// <param name="text">Six hexadecimal digits, optionally after a #</param>
  /// <param name="color">The parsed color</param>
  public static bool TryParse([NotNullWhen(true)] string? text, out RgbColor color)
  {
    color = default;
    var digits = text?.Trim().TrimStart('#');
    if (digits is not { Length: 6 }
        || !int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
      return false;

    color = new RgbColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    return true;
  }

  public static RgbColor Parse(string text) =>
    TryParse(text, out var color) ? color : throw new FormatException($"'{text}' is not a color in the format #RRGGBB.");

  private double GetLuminance()
  {
    return 0.2126 * GetLinear(R) + 0.7152 * GetLinear(G) + 0.0722 * GetLinear(B);

    static double GetLinear(byte channel)
    {
      var value = channel / 255.0;
      return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
  }
}
