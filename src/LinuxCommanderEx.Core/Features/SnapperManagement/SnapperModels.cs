namespace LinuxCommanderEx.Core.Features.SnapperManagement;

/// <summary>
/// Snapper configuration information
/// </summary>
public record SnapperConfig(string Name, string Subvolume);

/// <summary>
/// Snapper snapshot information
/// </summary>
public record SnapperSnapshot
{
  /// <summary>Number that stands for the current state of the subvolume</summary>
  public const int Current = 0;

  public int Number { get; init; }

  /// <summary>single, pre or post</summary>
  public string Type { get; init; } = string.Empty;

  /// <summary>For a post snapshot, the snapshot that was made before the change</summary>
  public int? PreNumber { get; init; }
  public DateTime? Date { get; init; }
  public string User { get; init; } = string.Empty;

  /// <summary>Needs Btrfs quotas, otherwise it is empty</summary>
  public string UsedSpace { get; init; } = string.Empty;

  /// <summary>Algorithm that deletes the snapshot later. Empty if it is kept.</summary>
  public string Cleanup { get; init; } = string.Empty;
  public string Description { get; init; } = string.Empty;

  public bool IsCurrent => Number == Current;
}

/// <summary>
/// Snapshot comparison information
/// </summary>
/// <param name="Status">Kind of change as shown by snapper: + created, - deleted, c content, p permissions, ...</param>
/// <param name="Path">The changed file</param>
public record SnapshotDifference(string Status, string Path);
