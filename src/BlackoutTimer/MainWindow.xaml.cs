using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinRT.Interop;

namespace BlackoutTimer;

public sealed partial class MainWindow : Window
{
    private readonly CliOptions _options;
    private readonly string _configPath;
    private readonly string _payloadPath;
    private SharedConfig _config;
    private readonly AppWindow _appWindow;
    private readonly DispatcherTimer _countdownTimer = new();
    private readonly DispatcherTimer _reloadDebounce = new();
    private readonly DispatcherTimer _autoHideTimer = new();
    private DateTimeOffset? _deadline;
    private PowerAction _scheduledAction = PowerAction.Sleep;
    private bool _repeatDaily;
    private bool _suppressConfigWatch;
    private bool _exitOnHide;
    private BlackoutWindow? _blackoutWindow;
    private FileSystemWatcher? _configWatcher;

    public MainWindow(CliOptions options, SharedConfig config, string configPath)
    {
        _options = options;
        _config = config;
        _configPath = configPath;
        _payloadPath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BlackoutTimer.exe");

        InitializeComponent();
        _appWindow = ConfigureWindow();
        InitializeUiFromConfig();

        _countdownTimer.Interval = TimeSpan.FromSeconds(1);
        _countdownTimer.Tick += CountdownTimer_Tick;

        _reloadDebounce.Interval = TimeSpan.FromMilliseconds(250);
        _reloadDebounce.Tick += ReloadDebounce_Tick;

        _autoHideTimer.Interval = TimeSpan.FromSeconds(3.5);
        _autoHideTimer.Tick += AutoHideTimer_Tick;

        ApplyMode();
    }

    private AppWindow ConfigureWindow()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Title = "黑屏与定时电源助手";
        appWindow.Resize(new SizeInt32(1080, 760));
        return appWindow;
    }

    private void InitializeUiFromConfig()
    {
        if (TimeSpan.TryParse(_config.Time, out var savedTime))
            TimePicker.Time = savedTime;
        else
            TimePicker.Time = new TimeSpan(22, 30, 0);

        SleepRadio.IsChecked = _config.Action == "sleep";
        HibernateRadio.IsChecked = _config.Action == "hibernate";
        ShutdownRadio.IsChecked = _config.Action == "shutdown";
        RepeatCheckBox.IsChecked = _config.RepeatDaily;
    }

    private void ApplyMode()
    {
        switch (_options.Mode)
        {
            case LaunchMode.Blackout:
                _appWindow.Hide();
                ShowBlackout(exitAfterClose: true);
                break;

            case LaunchMode.Schedule:
                SyncFromConfig();
                var scheduled = ReconcileNow();
                SetStatus($"已设置：{GetActionName(_scheduledAction)} · {TimePicker.Time:hh\\:mm}" +
                          (_repeatDaily ? " · 每天" : " · 仅一次"));
                SetTaskStatus(scheduled.Summary);
                StartConfigWatch();
                ShowBriefly(exitAfterHide: true);
                break;

            case LaunchMode.Cancel:
                SyncFromConfig();
                SetStatus("定时任务已取消。");
                SetTaskStatus("计划任务已删除，遗留任务已清理。");
                StartConfigWatch();
                break;

            case LaunchMode.Reconcile:
                SyncFromConfig();
                {
                    var result = TaskScheduler.Reconcile(_payloadPath, _configPath);
                    SetTaskStatus(result.Summary);
                    SetStatus(result.TaskRegistered
                        ? $"计划任务正常：{GetActionName(_scheduledAction)} · {_config.Time}"
                        : _config.ScheduleEnabled ? "计划任务异常，请查看下方说明。" : "当前没有定时任务。");
                }
                StartConfigWatch();
                break;

            default:
                SyncFromConfig();
                // 打开设置窗口时顺手校对一次，保证任务与配置一致。
                SetTaskStatus(TaskScheduler.Reconcile(_payloadPath, _configPath).Summary);
                StartConfigWatch();
                break;
        }
    }

    private void StartConfigWatch()
    {
        var dir = Path.GetDirectoryName(_configPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        _configWatcher = new FileSystemWatcher(dir, Path.GetFileName(_configPath))
        {
            // payload 用「写临时文件 + Move 覆盖」落盘，只会触发 Created/Renamed，
            // 只监听 Changed 会漏掉外部设置变更。
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size |
                           NotifyFilters.FileName | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };
        _configWatcher.Changed += ConfigWatcher_Event;
        _configWatcher.Created += ConfigWatcher_Event;
        _configWatcher.Renamed += ConfigWatcher_Event;
        _configWatcher.Deleted += ConfigWatcher_Event;
    }

    private void ConfigWatcher_Event(object sender, FileSystemEventArgs e)
    {
        // FileSystemWatcher 的事件在后台线程触发，必须切回 UI 线程再操作。
        DispatcherQueue.TryEnqueue(() =>
        {
            _reloadDebounce.Stop();
            _reloadDebounce.Start();
        });
    }

    private void ReloadDebounce_Tick(object? sender, object e)
    {
        _reloadDebounce.Stop();
        ReloadConfigFromDisk();
    }

    private void ReloadConfigFromDisk()
    {
        if (_suppressConfigWatch) return;

        try
        {
            _config = SharedConfig.Load(_configPath);
            InitializeUiFromConfig();
            SyncFromConfig();

            SetStatus(_config.ScheduleEnabled
                ? $"已设置：{GetActionName(_scheduledAction)} · {_config.Time}" +
                  (_repeatDaily ? " · 每天" : " · 仅一次")
                : "定时任务已取消。");
            SetTaskStatus(_config.ScheduleEnabled
                ? (TaskScheduler.IsRegistered() ? "计划任务：已注册。" : "计划任务：缺失，正在重建……")
                : "计划任务：已删除。");
            RefreshCountdownUi();
        }
        catch
        {
            // 配置文件写入过程中可能短暂不可读，忽略即可。
        }
    }

    /// <summary>从配置同步界面与倒计时状态，不做任何写盘。</summary>
    private void SyncFromConfig()
    {
        _scheduledAction = PowerActions.Parse(_config.Action);
        _repeatDaily = _config.RepeatDaily;

        if (_config.ScheduleEnabled && TimeSpan.TryParse(_config.Time, out var time))
        {
            _deadline = GetNextOccurrence(time);
            _countdownTimer.Start();
        }
        else
        {
            _deadline = null;
            _countdownTimer.Stop();
        }
        RefreshCountdownUi();
    }

    private ReconcileResult ReconcileNow()
    {
        var result = TaskScheduler.Reconcile(_payloadPath, _configPath);
        SetTaskStatus(result.Summary);
        LogStatus(result);
        return result;
    }

    private static void LogStatus(ReconcileResult result)
    {
        if (result.Error is not null)
            TaskScheduler.Log("reconcile 失败：" + result.Error);
    }

    // 命令行/计划任务设置成功后短暂显示主窗口，让用户确认动作与时间确实生效（不抢焦点）。
    private void ShowBriefly(bool exitAfterHide = false)
    {
        _exitOnHide = exitAfterHide;
        try
        {
            _appWindow.Show();
            _autoHideTimer.Stop();
            _autoHideTimer.Start();
        }
        catch
        {
            if (_exitOnHide) Application.Current.Exit();
        }
    }

    private void AutoHideTimer_Tick(object? sender, object e)
    {
        _autoHideTimer.Stop();
        try { _appWindow.Hide(); } catch { }
        if (_exitOnHide)
        {
            // 定时已交给计划任务，payload 无需常驻。
            _countdownTimer.Stop();
            Application.Current.Exit();
        }
    }

    private void PersistSchedule(bool scheduleEnabled)
    {
        _config.Action = ActionToString(_scheduledAction);
        _config.Time = TimePicker.Time.ToString(@"hh\:mm");
        _config.RepeatDaily = _repeatDaily;
        _config.ScheduleEnabled = scheduleEnabled;
        _config.UpdatedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        _suppressConfigWatch = true;
        try { _config.Save(_configPath); }
        finally { _suppressConfigWatch = false; }
    }

    private void BlackoutButton_Click(object sender, RoutedEventArgs e) => ShowBlackout();

    private void ShowBlackout(bool exitAfterClose = false)
    {
        _blackoutWindow?.Close();
        _blackoutWindow = new BlackoutWindow();
        _blackoutWindow.Closed += (_, _) =>
        {
            _blackoutWindow = null;
            if (exitAfterClose)
                Application.Current.Exit();
        };
        _blackoutWindow.Activate();
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        _scheduledAction = GetSelectedAction();
        _repeatDaily = RepeatCheckBox.IsChecked == true;

        PersistSchedule(scheduleEnabled: true);
        var result = TaskScheduler.Reconcile(_payloadPath, _configPath);

        _deadline = GetNextOccurrence(TimePicker.Time);
        _countdownTimer.Start();
        RefreshCountdownUi();

        SetStatus(result.TaskRegistered
            ? $"已设置：{GetActionName(_scheduledAction)} · {TimePicker.Time:hh\\:mm}" +
              (_repeatDaily ? " · 每天" : " · 仅一次")
            : "设置失败：" + (result.Error ?? "未知错误"));
        SetTaskStatus(result.Summary);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        PersistSchedule(scheduleEnabled: false);
        TaskScheduler.Remove(out _);
        TaskScheduler.CleanupStale();

        _countdownTimer.Stop();
        _deadline = null;
        SetStatus("定时任务已取消。");
        SetTaskStatus("计划任务已删除。");
        RefreshCountdownUi();
    }

    private void RepairButton_Click(object sender, RoutedEventArgs e)
    {
        var before = TaskScheduler.Reconcile(_payloadPath, _configPath);
        if (_config.ScheduleEnabled && !before.TaskRegistered)
        {
            // 签名一致但任务实际不可用（被外部禁用等），强制重建一次。
            TaskScheduler.Remove(out _);
            before = TaskScheduler.Reconcile(_payloadPath, _configPath);
        }

        SyncFromConfig();
        SetTaskStatus(before.Summary);
        SetStatus(before.Error is null ? "计划任务检查完成。" : "检查发现问题：" + before.Error);
    }

    private void HibernateButton_Click(object sender, RoutedEventArgs e)
    {
        if (Hibernation.IsAvailable())
        {
            SetStatus("系统休眠已启用，无需重复操作。");
            return;
        }

        if (!Hibernation.RequestEnable(out var error))
        {
            SetStatus("启用休眠失败（需要管理员授权）：" + error);
            return;
        }

        SetStatus(Hibernation.IsAvailable()
            ? "系统休眠已启用。"
            : "已执行 powercfg /hibernate on，但未检测到 hiberfil.sys，请重启后重试。");

        var result = TaskScheduler.Reconcile(_payloadPath, _configPath);
        SetTaskStatus(result.Summary);
    }

    private void CountdownTimer_Tick(object? sender, object e)
    {
        if (_deadline is null)
        {
            _countdownTimer.Stop();
            RefreshCountdownUi();
            return;
        }

        if (DateTimeOffset.Now >= _deadline.Value)
        {
            // 执行交给 Windows 计划任务，进程内只更新显示，避免与任务重复触发。
            SetStatus($"已到执行时间，由计划任务执行{GetActionName(_scheduledAction)}。");
            if (_repeatDaily && TimeSpan.TryParse(_config.Time, out var time))
                _deadline = GetNextOccurrence(time, DateTimeOffset.Now.AddSeconds(1));
            else
                _deadline = null;
        }

        RefreshCountdownUi();
    }

    private static DateTimeOffset GetNextOccurrence(TimeSpan time, DateTimeOffset? after = null)
    {
        var reference = after ?? DateTimeOffset.Now;
        var candidate = new DateTimeOffset(
            reference.Year,
            reference.Month,
            reference.Day,
            time.Hours,
            time.Minutes,
            time.Seconds,
            reference.Offset);

        return candidate <= reference ? candidate.AddDays(1) : candidate;
    }

    private PowerAction GetSelectedAction()
    {
        if (ShutdownRadio.IsChecked == true)
            return PowerAction.Shutdown;
        if (HibernateRadio.IsChecked == true)
            return PowerAction.Hibernate;
        return PowerAction.Sleep;
    }

    private static string GetActionName(PowerAction action) => action switch
    {
        PowerAction.Sleep => "睡眠",
        PowerAction.Hibernate => "休眠",
        PowerAction.Shutdown => "关机",
        PowerAction.Notify => "自检",
        _ => "未知操作"
    };

    private static string ActionToString(PowerAction action) => action switch
    {
        PowerAction.Sleep => "sleep",
        PowerAction.Hibernate => "hibernate",
        PowerAction.Shutdown => "shutdown",
        _ => "sleep"
    };

    private void SetStatus(string message) => StatusText.Text = message;

    private void SetTaskStatus(string message) => TaskStatusText.Text = "计划任务：" + message;

    private void RefreshCountdownUi()
    {
        CancelButton.IsEnabled = _deadline.HasValue;

        if (_deadline is null)
        {
            CountdownText.Text = "距离执行：--";
            NextRunText.Text = "下次执行：--";
            return;
        }

        var remaining = _deadline.Value - DateTimeOffset.Now;
        CountdownText.Text = remaining.TotalSeconds <= 0
            ? "距离执行：即将执行"
            : $"距离执行：{(int)remaining.TotalDays} 天 {remaining.Hours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";

        NextRunText.Text = $"下次执行：{_deadline.Value.LocalDateTime:yyyy-MM-dd HH:mm:ss} · " +
                           $"{GetActionName(_scheduledAction)}{(_repeatDaily ? " · 每天" : "")}";
    }
}
