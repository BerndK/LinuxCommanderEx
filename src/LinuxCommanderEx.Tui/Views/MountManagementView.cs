using System.Globalization;
using LinuxCommanderEx.Core.Features.MountManagement;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for managing active mounts and /etc/fstab
/// </summary>
public class MountManagementView : ManagementView
{
  private static readonly string[] CriticalFolders = ["/boot", "/boot/efi", "/efi", "/usr", "/var", "/home"];

  private readonly IMountManagementService _service;
  private readonly ListTable<MountEntry> _mountTable;
  private readonly CheckBox _systemMountsCheckBox;
  private readonly ReadOnlyTextView _detailsView;
  private IReadOnlyList<MountEntry> _mounts = [];
  private string _fstab = string.Empty;

  public MountManagementView(IMountManagementService service, ILogger<MountManagementView> logger)
    : base("Mounts", 1, logger)
  {
    _service = service;

    _mountTable = new ListTable<MountEntry>("Mounts", m => m.Id, new Dictionary<string, Func<MountEntry, object>>
    {
      ["Target"] = m => m.Target,
      ["Source"] = m => m.Data.Source,
      ["Type"] = m => m.Data.FsType,
      ["State"] = FormatState,
      ["Defined in"] = m => FormatOrigin(m.Origin),
    }).WithMaxWidth("Target", 30).WithMaxWidth("Source", 26).WithMaxWidth("Type", 10);
    _mountTable.Width = Dim.Fill();
    _mountTable.Height = Dim.Percent(50);
    _mountTable.SelectedItemChanged += () => _ = RunAsync("Loading...", load: LoadDetailsAsync);
    AddTable(_mountTable, EditAsync);

    _systemMountsCheckBox = new CheckBox {Text = "Show s_ystem mounts"};
    _systemMountsCheckBox.ValueChanged += (_, _) =>
    {
      ShowMounts();
      _ = RunAsync("Loading...", load: LoadDetailsAsync);
    };
    SetStatusLineView(_systemMountsCheckBox);

    _detailsView = new ReadOnlyTextView
    {
      Y = Pos.Bottom(_mountTable),
      Width = Dim.Fill(),
      Height = Dim.Fill(),
      Title = "Details",
      BorderStyle = LineStyle.Single,
    };
    Content.Add(_detailsView);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, _mountTable, _detailsView);

    AddButtons(1, "",
      ("_Add", AddMountAsync),
      ("_Edit", EditAsync),
      ("M_ount", MountAsync),
      ("_Unmount", UnmountAsync),
      ("_Delete", DeleteAsync));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var overview = await _service.GetAllAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _mounts = overview.Mounts;
    _fstab = overview.Fstab;
    ShowMounts();
    return await LoadDetailsAsync(cancellationToken);
  }

  private void ShowMounts()
  {
    var isShowingAll = _systemMountsCheckBox.Value == CheckState.Checked;
    _mountTable.SetItems(_mounts.Where(m => isShowingAll || !m.IsSystem).ToList());
  }

  /// <summary>
  /// Loads the details of the selected mount
  /// </summary>
  private async Task<string> LoadDetailsAsync(CancellationToken cancellationToken)
  {
    // Another mount may be selected while the details are loaded
    MountEntry? mount;
    var text = string.Empty;
    do
    {
      mount = _mountTable.SelectedItem;
      if (mount is null) continue;

      try
      {
        text = FormatDetails(mount, await _service.GetDetailsAsync(mount, cancellationToken));
      }
      catch (CommandException ex)
      {
        // A server that does not respond must not hide the other mounts
        text = $"{ex.Message}\n\n{FormatDetails(mount, null)}";
      }

      cancellationToken.ThrowIfCancellationRequested();
    } while (mount != _mountTable.SelectedItem);

    _detailsView.Text = text;
    var systemMounts = _mounts.Count(m => m.IsSystem);
    return $"{_mounts.Count(m => m.IsMounted) - systemMounts} mounted, {_mounts.Count(m => !m.IsMounted && !m.IsSwap)} not mounted, {systemMounts} system mounts";
  }

  private static string FormatDetails(MountEntry mount, MountDetails? details)
  {
    var lines = new List<string>
    {
      $"Target:       {mount.Target}",
      $"Source:       {mount.Data.Source}{(mount.Label.Length > 0 ? $"  LABEL={mount.Label}" : "")}{(mount.Uuid.Length > 0 ? $"  UUID={mount.Uuid}" : "")}",
      $"Type:         {mount.Data.FsType}",
      $"State:        {FormatState(mount)}, {(mount.Origin == MountOrigin.Temporary ? "not defined in /etc/fstab or a systemd unit" : $"defined by {FormatOrigin(mount.Origin)}")}",
    };
    if (mount.UnitFile.Length > 0)
      lines.Add($"Unit file:    {mount.UnitFile}");
    if (mount.IsMounted)
      lines.Add($"Propagation:  {mount.Propagation}");
    if (details?.Usage.Length > 0)
      lines.Add($"Usage:        {details.Usage}");

    if (details is not null && !mount.IsSwap)
    {
      lines.Add(string.Empty);
      lines.Add(mount.IsMounted ? "Permissions of the mounted filesystem (they hide those of the folder below):" : "Permissions of the target folder:");
      lines.Add(details.Folder.Permissions is { } permissions
        ? $"  {details.Folder.ModeText} ({permissions.Mode}), owner {permissions.Owner}, group {permissions.Group}"
        : "  The folder does not exist or cannot be read.");
      if (HasExtendedAcl(details.Folder.Acl))
        lines.AddRange(details.Folder.Acl.Split('\n').Select(l => $"  {l}"));
    }

    if (mount.Active is { } active)
    {
      lines.Add(string.Empty);
      lines.Add("Active options:");
      lines.AddRange(FormatOptions(active));
    }

    if (mount.Fstab is { } fstab)
    {
      lines.Add(string.Empty);
      lines.Add($"/etc/fstab, line {fstab.LineIndex + 1}:");
      lines.Add($"  Source:     {fstab.Data.Source}");
      lines.Add($"  Dump:       {fstab.Data.Dump} ({(fstab.Data.Dump == 0 ? "not saved" : "saved")} by the dump command)");
      lines.Add($"  Pass:       {fstab.Data.Pass} ({(fstab.Data.Pass == 0 ? "not checked at boot" : "order of the check at boot")})");
      lines.Add("  Options:");
      lines.AddRange(FormatOptions(fstab.Data).Select(l => $"  {l}"));
    }

    return string.Join('\n', lines);
  }

  // Three entries are the normal permissions
  private static bool HasExtendedAcl(string acl) => acl.Split('\n').Count(l => l.Length > 0 && !l.StartsWith('#')) > 3;

  private static IEnumerable<string> FormatOptions(MountData data) =>
    data.OptionList.Select(o => $"  {HidePassword(o),-28} {MountOptions.Describe(o)}".TrimEnd());

  private static string HidePassword(string option) =>
    option.StartsWith("password=") || option.StartsWith("pass=") ? $"{option.Split('=')[0]}=***" : option;

  private async Task AddMountAsync()
  {
    if (await TryReadAsync("Reading the devices...", _service.GetDevicesAsync) is not { } devices) return;

    using var form = new MountForm("Add Mount", "Add", null, isPersistent: false, devices, "_Mount now");
    if (!form.Run(this.App!)) return;

    if (await AskForCredentialsAsync(form.Mount) is not { } data) return;
    if (await AskForFolderAsync(data.Target) is not { } folder) return;

    var change = form.IsPersistent ? TryCreateFstabChange(() => FstabEditor.Add(_fstab, data)) : null;
    if (form.IsPersistent && change is null) return;

    var mount = new NewMount(data, form.IsApplied, change, folder.ToCreate);
    await RunAsync($"Adding {data.Target}...", token => _service.AddAsync(mount, token));
  }

  private async Task EditAsync()
  {
    if (_mountTable.SelectedItem is not { } mount || !CanChange(mount)) return;

    // The active options contain default values of the filesystem, so the definition is easier to edit
    var oldData = mount.Fstab?.Data ?? mount.Active!;
    using var form = new MountForm($"Edit Mount {mount.Target}", "Save", oldData, mount.Fstab is not null, [],
      mount.IsMounted ? "_Apply to the active mount" : "_Mount now");
    if (!form.Run(this.App!)) return;

    if (await AskForCredentialsAsync(form.Mount) is not { } data) return;
    if (form.IsPersistent == mount.Fstab is not null && data == oldData && !form.IsApplied) return;

    var isRemount = MountManagementService.IsRemountPossible(mount, data);
    if (form.IsApplied && mount.IsMounted && !isRemount)
    {
      if (mount.Target == "/")
      {
        ShowMessage("Edit Mount", "Only the options of the root filesystem can be changed while it is active.");
        return;
      }

      if (mount.IsBind && mount.Fstab is null)
      {
        ShowMessage("Edit Mount", "The original folder of this bind mount is not known.\nUnmount it and add a new mount.");
        return;
      }

      if (!Confirm("Confirm Edit", $"{mount.Target} must be unmounted for this change.\nContinue?")) return;
    }

    FolderPermissions? newFolder = null;
    if (data.Target != mount.Target)
    {
      if (await AskForFolderAsync(data.Target) is not { } folder) return;
      newFolder = folder.ToCreate;
    }

    var change = CreateFstabChange(mount, data, form.IsPersistent, out var isCancelled);
    if (isCancelled) return;

    await RunAsync($"Changing {mount.Target}...",
      token => _service.UpdateAsync(mount, data, change, form.IsApplied, newFolder, token));
  }

  private FileChange? CreateFstabChange(MountEntry mount, MountData data, bool isPersistent, out bool isCancelled)
  {
    isCancelled = false;
    if (!isPersistent && mount.Fstab is null || isPersistent && mount.Fstab?.Data == data) return null;

    var change = TryCreateFstabChange(() =>
      !isPersistent ? FstabEditor.Delete(_fstab, mount.Fstab!)
      : mount.Fstab is null ? FstabEditor.Add(_fstab, data)
      : FstabEditor.Update(_fstab, mount.Fstab, data));
    isCancelled = change is null;
    return change;
  }

  private async Task MountAsync()
  {
    if (_mountTable.SelectedItem is not { } mount || !CanChange(mount)) return;
    if (mount.IsMounted || mount.Fstab is not { } fstab)
    {
      ShowMessage("Mount", $"{mount.Target} is already mounted.");
      return;
    }

    if (await AskForFolderAsync(mount.Target) is not { } folder) return;
    await RunAsync($"Mounting {mount.Target}...", token => folder.ToCreate is null
      ? _service.MountAsync(fstab, token)
      : _service.AddAsync(new NewMount(fstab.Data, true, null, folder.ToCreate), token));
  }

  private async Task UnmountAsync()
  {
    if (_mountTable.SelectedItem is not { } mount || !CanRemove(mount)) return;
    if (!mount.IsMounted)
    {
      ShowMessage("Unmount", $"{mount.Target} is not mounted.");
      return;
    }

    if (Confirm("Confirm Unmount", $"Unmount {mount.Target}?{GetCriticalWarning(mount)}"))
      await UnmountAsync(mount.Target);
  }

  /// <returns>Whether it is unmounted</returns>
  private async Task<bool> UnmountAsync(string target)
  {
    var isUnmounted = false;
    MountBusyException? busy = null;
    await RunAsync($"Unmounting {target}...", async token =>
    {
      try
      {
        await _service.UnmountAsync(target, false, token);
        isUnmounted = true;
      }
      catch (MountBusyException ex)
      {
        busy = ex;
      }
    });

    if (busy is null || !Confirm("Target is busy",
          $"{busy.Message}\n\nDetach it anyway? It disappears now, but stays in use\nuntil these processes have finished."))
      return isUnmounted;

    await RunAsync($"Detaching {target}...", async token =>
    {
      await _service.UnmountAsync(target, true, token);
      isUnmounted = true;
    });
    return isUnmounted;
  }

  private async Task DeleteAsync()
  {
    if (_mountTable.SelectedItem is not { } mount || !CanRemove(mount)) return;

    CheckBox? unmountCheckBox = null, fstabCheckBox = null;
    using var dialog = new FormDialog("Delete Mount", "Delete", 0);
    dialog.AddHint($"Target: {mount.Target}{GetCriticalWarning(mount)}");
    if (mount.IsMounted)
      unmountCheckBox = dialog.AddCheckBox("_Unmount", true);
    if (mount.Fstab is not null)
      fstabCheckBox = dialog.AddCheckBox("Remove from /etc/_fstab", true);
    var folderCheckBox = dialog.AddCheckBox("Delete the _target folder if it is empty");
    if (!dialog.Run(this.App!)) return;

    if (fstabCheckBox?.Value == CheckState.Checked)
    {
      if (TryCreateFstabChange(() => FstabEditor.Delete(_fstab, mount.Fstab!)) is not { } change) return;

      var isSaved = false;
      await RunAsync("Changing /etc/fstab...", async token =>
      {
        await _service.SaveFstabAsync(change, token);
        isSaved = true;
      });
      if (!isSaved) return;
    }

    if (unmountCheckBox?.Value == CheckState.Checked && !await UnmountAsync(mount.Target)) return;

    if (folderCheckBox.Value == CheckState.Checked)
    {
      if (mount.IsMounted && unmountCheckBox?.Value != CheckState.Checked)
        ShowMessage("Delete Mount", "The folder was kept, because it is still in use.");
      else
        await RunAsync($"Deleting {mount.Target}...", token => _service.DeleteFolderAsync(mount.Target, token));
    }
  }

  private bool CanChange(MountEntry mount)
  {
    var reason = mount.IsSwap ? "This is swap space, not a mount.\nEdit it in /etc/fstab."
      : mount.Origin == MountOrigin.SystemdUnit ? $"This mount is defined in a systemd unit:\n{mount.UnitFile}"
      : mount.IsSystem ? "This mount belongs to the system."
      : null;
    if (reason is not null)
      ShowMessage("Read-only", reason);
    return reason is null;
  }

  private bool CanRemove(MountEntry mount)
  {
    if (!CanChange(mount)) return false;
    if (mount.Target != "/") return true;

    ShowMessage("Mount", "The root filesystem cannot be removed.");
    return false;
  }

  private static string GetCriticalWarning(MountEntry mount) =>
    CriticalFolders.Contains(mount.Target) ? "\n\nThe system needs this folder. Without it, the system may no longer work or boot!" : string.Empty;

  /// <summary>
  /// Checks the target folder and asks what to do if it is missing or not empty
  /// </summary>
  /// <returns>Null if the user has cancelled</returns>
  private async Task<TargetFolder?> AskForFolderAsync(string target)
  {
    if (await TryReadAsync("Checking the folder...", token => _service.GetFolderAsync(target, token)) is not { } folder)
      return null;

    if (!folder.Exists)
    {
      return CreateFolderDialog.Run(this.App!, target,
          "While it is mounted, the permissions of the filesystem apply.") is { } permissions
        ? new TargetFolder(permissions)
        : null;
    }

    if (!folder.IsDirectory)
    {
      ShowMessage("Target", $"{target} is not a folder.");
      return null;
    }

    return folder.IsEmpty || Confirm("Folder is not empty", $"{target} is not empty.\nIts files are hidden while something is mounted there. Continue?")
      ? new TargetFolder(null)
      : null;
  }

  /// <summary>
  /// Asks for the password of a Windows share if none is configured
  /// </summary>
  /// <returns>The data with a credentials file, or null if the user has cancelled</returns>
  private async Task<MountData?> AskForCredentialsAsync(MountData data)
  {
    string[] knownOptions = ["credentials", "cred", "guest", "username", "user", "sec"];
    if (data.FsType is not ("cifs" or "smb3") || data.OptionList.Any(o => knownOptions.Contains(o.Split('=')[0]))) return data;

    using var dialog = new FormDialog("Windows Share", "OK");
    var userField = dialog.AddTextField("User:");
    var passwordField = dialog.AddTextField("Password:", isSecret: true);
    var domainField = dialog.AddTextField("Domain:");
    dialog.AddHint("Leave the user empty to connect as a guest. The password is saved\nin a file that only root can read, not in /etc/fstab.");
    if (!dialog.Run(this.App!)) return null;

    var user = userField.Text.Trim();
    if (user.Length == 0)
      return AddOption("guest");

    var credentials = new CifsCredentials(user, passwordField.Text, domainField.Text.Trim());
    var path = await TryReadAsync("Saving the password...", token => _service.SaveCredentialsAsync(data.Target, credentials, token));
    return path is null ? null : AddOption($"credentials={path}");

    MountData AddOption(string option) => data with { Options = string.Join(',', data.OptionList.Append(option)) };
  }

  /// <summary>
  /// Creates the change of /etc/fstab and shows it
  /// </summary>
  /// <returns>Null if the user has cancelled or the change is not possible</returns>
  private FileChange? TryCreateFstabChange(Func<string> edit)
  {
    try
    {
      var change = new FileChange(MountManagementService.FstabPath, _fstab, edit());
      return ChangePreviewDialog.Run(this.App!, [change],
        ["An invalid entry can prevent the system from booting."],
        "The file is checked before it is saved.")
        ? change
        : null;
    }
    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
    {
      ShowMessage("Error", ex.Message);
      return null;
    }
  }

  private static string FormatState(MountEntry mount) =>
    mount.IsSwap ? "swap"
    : mount.Active?.FsType == "autofs" ? "waiting for access"
    : mount.State switch
    {
      MountState.Mounted => "mounted",
      MountState.Different => "mounted, differs",
      _ => "not mounted"
    };

  private static string FormatOrigin(MountOrigin origin) => origin switch
  {
    MountOrigin.Fstab => "fstab",
    MountOrigin.SystemdUnit => "systemd unit",
    MountOrigin.Automount => "automount",
    _ => "(not persistent)"
  };

  /// <param name="ToCreate">The permissions if the folder must be created, otherwise null</param>
  private sealed record TargetFolder(FolderPermissions? ToCreate);

  /// <summary>
  /// Dialog for the data of a mount
  /// </summary>
  private sealed class MountForm : FormDialog
  {
    private const string OtherSource = "(enter below)";

    private readonly TextField _sourceField;
    private readonly TextField _targetField;
    private readonly TextField _typeField;
    private readonly TextField _optionsField;
    private readonly TextField _checkField;
    private readonly CheckBox _persistentCheckBox;
    private readonly CheckBox _applyCheckBox;
    private readonly CheckBox? _noFailCheckBox;

    public MountForm(string title, string confirmText, MountData? data, bool isPersistent, IReadOnlyList<BlockDevice> devices, string applyText)
      : base(title, confirmText)
    {
      Validate = ValidateData;

      var items = devices.ToDictionary(Format, d => d);
      var deviceBox = items.Count > 0 ? AddComboBox("Device:", items.Keys.Prepend(OtherSource), OtherSource) : null;
      _sourceField = AddTextField("Source:", data?.Source ?? "");
      _targetField = AddTextField("Target:", data?.Target ?? "/mnt/");
      _typeField = AddTextField("Type:", data?.FsType ?? "auto");
      _optionsField = AddTextField("Options:", data?.Options ?? "defaults");
      _checkField = AddTextField("Dump, pass:", $"{data?.Dump ?? 0} {data?.Pass ?? 0}");
      _persistentCheckBox = AddCheckBox("_Persistent (in /etc/fstab)", isPersistent);
      if (data is null)
        _noFailCheckBox = AddCheckBox("Boot even if it is missing (_nofail, only for fstab)", true);
      _applyCheckBox = AddCheckBox(applyText, true);

      if (deviceBox is null) return;

      deviceBox.Width = Dim.Fill(2);
      deviceBox.TextChanged += (_, _) =>
      {
        if (!items.TryGetValue(deviceBox.Text, out var device)) return;

        _sourceField.Text = device.StableSource;
        _typeField.Text = device.FsType;
      };
    }

    public bool IsPersistent => _persistentCheckBox.Value == CheckState.Checked;
    public bool IsApplied => _applyCheckBox.Value == CheckState.Checked;

    public MountData Mount
    {
      get
      {
        var numbers = GetNumbers();
        var target = _targetField.Text.Trim();
        var options = _optionsField.Text.Trim();
        if (IsPersistent && _noFailCheckBox?.Value == CheckState.Checked && !options.Split(',').Contains("nofail"))
          options = options.Length > 0 ? $"{options},nofail" : "nofail";
        return new MountData(_sourceField.Text.Trim(), target.Length > 1 ? target.TrimEnd('/') : target, _typeField.Text.Trim(),
          options, numbers.ElementAtOrDefault(0), numbers.ElementAtOrDefault(1));
      }
    }

    private static string Format(BlockDevice device) =>
      $"{device.Path}  {device.FsType} {device.Size} {device.Label}{(device.MountPoint.Length > 0 ? $" (at {device.MountPoint})" : "")}";

    private string? ValidateData()
    {
      if (GetNumbers() is not {Length: 2} numbers || numbers.Any(n => n is < 0 or > 9))
        return "Dump and pass must be two numbers, e.g. 0 2.";
      if (_noFailCheckBox is not null && !IsPersistent && !IsApplied)
        return "Select 'Persistent' or 'Mount now'.";

      try
      {
        FstabEditor.Validate(Mount);
        return null;
      }
      catch (ArgumentException ex)
      {
        return ex.Message;
      }
    }

    private int[] GetNumbers() =>
      _checkField.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1)
        .ToArray();
  }
}
