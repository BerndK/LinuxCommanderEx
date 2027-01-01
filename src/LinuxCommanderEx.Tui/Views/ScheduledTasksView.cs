using LinuxCommanderEx.Core.Features.ScheduledTasks;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Manages the timers of systemd and the cron jobs of all users
/// </summary>
public class ScheduledTasksView : TabbedManagementView
{
  private readonly IScheduledTaskService _service;
  private readonly BackgroundJobRunner _runner;
  private readonly ScenarioNavigator _navigator;
  private readonly ListTable<SystemdTimer> _timerTable;
  private readonly ListTable<CronJob> _cronTable;
  private CronState _cron = new([], string.Empty, []);

  public ScheduledTasksView(IScheduledTaskService service, BackgroundJobRunner runner, ScenarioNavigator navigator, ILogger<ScheduledTasksView> logger)
    : base("Scheduled Tasks", logger)
  {
    _service = service;
    _runner = runner;
    _navigator = navigator;

    var timerTab = AddTab("T_imers",
      ("_New", CreateTimerAsync),
      ("_Schedule", ChangeScheduleAsync),
      ("Run No_w", RunTimerAsync),
      ("_Enable/Disable", ToggleTimerAsync),
      ("_Logs", ShowLogsAsync));
    _timerTable = new ListTable<SystemdTimer>("Timers", t => t.Name, new()
    {
      {"Name", t => t.Name},
      {"Next Run", t => t.NextRun.Length > 0 ? t.NextRun : "-"},
      {"Last Run", t => t.LastRun.Length > 0 ? t.LastRun : "-"},
      {"Enabled", t => t.EnabledState},
      {"Schedule", t => t.Schedule},
      {"Description", t => t.Description}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _timerTable.WithMaxWidth("Name", 30).WithMaxWidth("Schedule", 35);
    AddTable(_timerTable, ChangeScheduleAsync, timerTab);

    var cronTab = AddTab("_Cron Jobs",
      ("_New", CreateJobAsync),
      ("_Edit", EditJobAsync),
      ("_Delete", DeleteJobAsync),
      ("Run No_w", RunJobNowAsync));
    _cronTable = new ListTable<CronJob>("Cron Jobs", j => $"{j.File.DisplayName}|{j.LineIndex}|{j.Line}", new()
    {
      {"Runs", j => CronSchedule.Describe(j.Schedule)},
      {"User", j => j.User},
      {"Command", j => j.Command},
      {"File", j => j.File.DisplayName}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _cronTable.WithMaxWidth("Runs", 32).WithMaxWidth("User", 12).WithMaxWidth("Command", 60);
    AddTable(_cronTable, EditJobAsync, cronTab);

    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var timers = await _service.GetTimersAsync(cancellationToken);
    var cron = await _service.GetCronAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _cron = cron;
    _timerTable.SetItems(timers);
    _cronTable.SetItems(cron.Jobs);
    return $"{timers.Count} timers, {timers.Count(t => t.IsActive)} active, {cron.Jobs.Count} cron jobs in {cron.Files.Count} files";
  }

  private async Task CreateTimerAsync()
  {
    TextField nameField = null!, calendarField = null!, userField = null!, commandField = null!;
    string name, calendar, user, command;
    using (var dialog = new FormDialog("New Timer", "_Continue", validate: () => ScheduledTaskService.ValidateTimer(
             nameField.Text.Trim(), calendarField.Text.Trim(), userField.Text.Trim(), commandField.Text.Trim())))
    {
      nameField = dialog.AddTextField("Name:");
      calendarField = dialog.AddTextField("Schedule:", "daily");
      userField = dialog.AddTextField("User:", "root");
      commandField = dialog.AddTextField("Command:");
      AddCalendarHint(dialog);
      if (!dialog.Run(this.App!)) return;
      (name, calendar, user, command) = (nameField.Text.Trim(), calendarField.Text.Trim(), userField.Text.Trim(), commandField.Text.Trim());
    }

    if (await TryReadAsync("Checking the schedule...", token => _service.CheckCalendarAsync(calendar, token)) is not { } runs) return;
    if (await TryReadAsync("Preparing the files...", token => _service.CreateTimerChangesAsync(name, calendar, user, command, token)) is not { } changes) return;
    if (ChangePreviewDialog.Run(this.App!, changes, [], $"The timer is enabled and started.\n\n{runs}"))
      await RunAsync($"Creating {name}...", token => _service.SaveTimerAsync($"{name}.timer", changes, token));
  }

  private async Task ChangeScheduleAsync()
  {
    if (_timerTable.SelectedItem is not { } timer) return;

    string calendar;
    TextField field = null!;
    using (var dialog = new FormDialog($"Schedule of {timer.Name}", "_Continue",
             validate: () => string.IsNullOrWhiteSpace(field.Text) ? "Enter a schedule." : null))
    {
      field = dialog.AddTextField("Schedule:", timer.Calendar ?? "");
      if (timer.Calendar is null && timer.Schedule.Length > 0)
        dialog.AddHint(Shorten($"It replaces: {timer.Schedule}"));
      AddCalendarHint(dialog);
      if (!dialog.Run(this.App!)) return;
      calendar = field.Text.Trim();
    }

    if (await TryReadAsync("Checking the schedule...", token => _service.CheckCalendarAsync(calendar, token)) is not { } runs) return;
    if (await TryReadAsync("Preparing the file...", token => _service.CreateScheduleChangeAsync(timer, calendar, token)) is not { } change) return;
    if (!change.HasChanges)
      ShowMessage("Schedule", "The schedule is not changed.");
    else if (ChangePreviewDialog.Run(this.App!, [change], [], $"The original file of the timer is not changed.\n\n{runs}"))
      await RunAsync($"Changing {timer.Name}...", token => _service.SaveTimerAsync(timer.Name, [change], token));
  }

  private static void AddCalendarHint(FormDialog dialog) =>
    dialog.AddHint("Examples: hourly, daily, weekly, Mon..Fri 08:00, *-*-01 03:30,\n*:0/15 (every 15 minutes)");

  private async Task RunTimerAsync()
  {
    if (_timerTable.SelectedItem is { } timer && Confirm("Confirm Run", $"Run {(timer.Activates.Length > 0 ? timer.Activates : timer.Name)} now?"))
      await RunAsync($"Starting {timer.Activates}...", token => _service.RunTimerAsync(timer, token));
  }

  private async Task ToggleTimerAsync()
  {
    if (_timerTable.SelectedItem is not { } timer) return;

    // Static timers cannot be enabled, but they can be running
    var isEnabled = timer.IsActive || timer.EnabledState == "enabled";
    if (Confirm("Confirm Change", $"{(isEnabled ? "Disable" : "Enable")} {timer.Name}?"))
      await RunAsync($"Changing {timer.Name}...", token => _service.SetTimerEnabledAsync(timer, !isEnabled, token));
  }

  private Task ShowLogsAsync()
  {
    if (_timerTable.SelectedItem is { Activates.Length: > 0 } timer)
      _navigator.Open(ScenarioIds.Logs, timer.Activates);
    return Task.CompletedTask;
  }

  private async Task CreateJobAsync()
  {
    // Users without a crontab get a new one
    var files = _cron.Files
      .Concat(_cron.Users.Where(u => _cron.Files.All(f => f.IsSystemFile || f.User != u)).Select(u => new CronFile("", u, "")))
      .ToDictionary(f => f.DisplayName);
    if (files.Count == 0)
    {
      ShowMessage("Cron Jobs", "No users were found that can have a crontab.");
      return;
    }

    var selected = files.Values.FirstOrDefault(f => !f.IsSystemFile && f.User == _cron.CurrentUser) ?? files.Values.First();
    if (AskForJob("New Cron Job", files, selected, null) is { } job)
      await SaveJobAsync(job.File, () => CrontabEditor.Add(job.File, job.Schedule, job.User, job.Command));
  }

  private async Task EditJobAsync()
  {
    if (_cronTable.SelectedItem is not { } old) return;

    if (AskForJob("Edit Cron Job", null, old.File, old) is { } job)
      await SaveJobAsync(old.File, () => CrontabEditor.Replace(old, job.Schedule, job.User, job.Command));
  }

  private async Task DeleteJobAsync()
  {
    if (_cronTable.SelectedItem is { } job)
      await SaveJobAsync(job.File, () => CrontabEditor.Delete(job));
  }

  /// <param name="title">Title of the dialog</param>
  /// <param name="files">The files to choose from; null if it cannot be changed</param>
  /// <param name="file">The selected file</param>
  /// <param name="old">The job to edit, or null for a new one</param>
  /// <returns>The input, or null if it was cancelled</returns>
  private (CronFile File, string Schedule, string User, string Command)? AskForJob(string title, Dictionary<string, CronFile>? files, CronFile file, CronJob? old)
  {
    ComboBox? fileList = null;
    TextField scheduleField = null!, commandField = null!;
    TextField? userField = null;
    using var dialog = new FormDialog(title, "_Continue", validate: () =>
    {
      var input = GetInput();
      return CrontabEditor.Validate(input.Schedule, input.User, input.Command);
    });
    if (files is null)
      dialog.AddHint(Shorten($"File: {file.DisplayName}"));
    else
      fileList = dialog.AddComboBox("File:", files.Keys, file.DisplayName);
    scheduleField = dialog.AddTextField("Schedule:", old?.Schedule ?? "0 3 * * *");
    // Only system files contain the user
    if (files is not null || file.IsSystemFile)
      userField = dialog.AddTextField("User:", old?.User ?? "root");
    commandField = dialog.AddTextField("Command:", old?.Command ?? "");
    if (files is not null)
      dialog.AddHint("The user is only needed for the files of the system.");
    dialog.AddHint("Schedule: minute, hour, day, month, weekday (0 is Sunday), e.g.\n*/15 * * * * for every 15 minutes. Or a name like @daily, @reboot.");
    return dialog.Run(this.App!) ? GetInput() : null;

    (CronFile File, string Schedule, string User, string Command) GetInput()
    {
      var target = fileList is null ? file : files![fileList.Text];
      var schedule = string.Join(' ', scheduleField.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
      return (target, schedule, target.IsSystemFile ? userField?.Text.Trim() ?? "" : target.User, commandField.Text.Trim());
    }
  }

  private async Task SaveJobAsync(CronFile file, Func<string> getContent)
  {
    var content = getContent();
    if (content == file.Content)
      ShowMessage("Cron Jobs", "Nothing was changed.");
    else if (ChangePreviewDialog.Run(this.App!, [new FileChange(file.DisplayName, file.Content, content)], [], "Cron uses the change immediately."))
      await RunAsync($"Saving {file.DisplayName}...", token => _service.SaveCronAsync(file, content, token));
  }

  private async Task RunJobNowAsync()
  {
    if (_cronTable.SelectedItem is { } job && Confirm("Confirm Run", $"Run this command now as {job.User}?\n{Shorten(job.Command)}"))
      await RunJobAsync("Starting the job...", "Cron Job", _runner, token => _service.RunCronJobAsync(_cron, job, token));
  }

  private static string Shorten(string text) => text.Length > 68 ? $"{text[..65]}..." : text;
}
