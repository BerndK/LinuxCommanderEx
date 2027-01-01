namespace LinuxCommanderEx.Core.Features.SnapperManagement;

/// <summary>
/// The known settings of a Snapper configuration, see "man snapper-configs"
/// </summary>
public static class SnapperSettings
{
  private static readonly Dictionary<string, SnapperSettingInfo> Known = new SnapperSettingInfo[]
  {
    new("TIMELINE_CREATE", "Create a snapshot every hour", SnapperSettingType.YesNo),
    new("TIMELINE_CLEANUP", "Delete old timeline snapshots", SnapperSettingType.YesNo),
    new("TIMELINE_MIN_AGE", "Minimum age in seconds before deleting", SnapperSettingType.Seconds),
    new("TIMELINE_LIMIT_HOURLY", "Hourly snapshots to keep", SnapperSettingType.Limit),
    new("TIMELINE_LIMIT_DAILY", "Daily snapshots to keep", SnapperSettingType.Limit),
    new("TIMELINE_LIMIT_WEEKLY", "Weekly snapshots to keep", SnapperSettingType.Limit),
    new("TIMELINE_LIMIT_MONTHLY", "Monthly snapshots to keep", SnapperSettingType.Limit),
    new("TIMELINE_LIMIT_QUARTERLY", "Quarterly snapshots to keep", SnapperSettingType.Limit),
    new("TIMELINE_LIMIT_YEARLY", "Yearly snapshots to keep", SnapperSettingType.Limit),
    new("NUMBER_CLEANUP", "Delete old snapshots by their number", SnapperSettingType.YesNo),
    new("NUMBER_MIN_AGE", "Minimum age in seconds before deleting", SnapperSettingType.Seconds),
    new("NUMBER_LIMIT", "Snapshots to keep", SnapperSettingType.Limit),
    new("NUMBER_LIMIT_IMPORTANT", "Important snapshots to keep", SnapperSettingType.Limit),
    new("EMPTY_PRE_POST_CLEANUP", "Delete pre/post pairs without changes", SnapperSettingType.YesNo),
    new("EMPTY_PRE_POST_MIN_AGE", "Minimum age in seconds before deleting", SnapperSettingType.Seconds),
    new("SPACE_LIMIT", "Space that snapshots may use, e.g. 0.5 for 50 %", SnapperSettingType.Text),
    new("FREE_LIMIT", "Space that should stay free, e.g. 0.2 for 20 %", SnapperSettingType.Text),
    new("QGROUP", "Btrfs quota group, needed for the space limits", SnapperSettingType.Text),
    new("ALLOW_USERS", "Users who may use it, separated by spaces", SnapperSettingType.Text),
    new("ALLOW_GROUPS", "Groups who may use it, separated by spaces", SnapperSettingType.Text),
    new("SYNC_ACL", "Give these users and groups access to .snapshots", SnapperSettingType.YesNo),
    new("BACKGROUND_COMPARISON", "Compare pre and post snapshots in the background", SnapperSettingType.YesNo),
    new("SUBVOLUME", "Path of the subvolume", SnapperSettingType.Fixed),
    new("FSTYPE", "Type of the filesystem", SnapperSettingType.Fixed),
  }.ToDictionary(i => i.Name);

  private static readonly List<string> Order = Known.Keys.ToList();

  /// <summary>
  /// Returns the description of a setting. Unknown ones, e.g. of newer versions, can be edited as text.
  /// </summary>
  public static SnapperSettingInfo GetInfo(string name) =>
    Known.GetValueOrDefault(name) ?? new SnapperSettingInfo(name, string.Empty, SnapperSettingType.Text);

  /// <summary>
  /// Sorts related settings together, unknown ones at the end
  /// </summary>
  public static List<SnapperSetting> Sort(IEnumerable<SnapperSetting> settings) =>
    settings.OrderBy(s => Order.IndexOf(s.Info.Name) is var index and >= 0 ? index : int.MaxValue).ToList();

  /// <summary>
  /// Returns an error message, or null if the value is valid
  /// </summary>
  public static string? Validate(SnapperSettingInfo info, string value) => info.Type switch
  {
    SnapperSettingType.Fixed => $"{info.Name} cannot be changed.",
    SnapperSettingType.YesNo when value is not ("yes" or "no") => "The value must be yes or no.",
    SnapperSettingType.Seconds when !IsNumber(value) => "The value must be a number of seconds.",
    SnapperSettingType.Limit when !IsLimit(value) => "The value must be a number like 10 or a range like 2-10.",
    // The configuration file has the format NAME="value"
    _ when value.Any(c => c is '"' or '\\' || char.IsControl(c)) => "The value must not contain quotes, backslashes or line breaks.",
    _ => null
  };

  private static bool IsLimit(string value) =>
    value.Split('-') is { Length: 1 or 2 } parts && parts.All(IsNumber)
    && (parts.Length == 1 || int.Parse(parts[0]) <= int.Parse(parts[1]));

  private static bool IsNumber(string value) => value.Length > 0 && value.All(char.IsAsciiDigit) && int.TryParse(value, out _);
}
