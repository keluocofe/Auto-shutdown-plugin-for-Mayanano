using System.Linq;
using Microsoft.UI.Xaml;

namespace BlackoutTimer;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var options = CliOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray());
        var configPath = string.IsNullOrWhiteSpace(options.ConfigPath)
            ? SharedConfig.DefaultPath()
            : options.ConfigPath!;
        var config = SharedConfig.Load(configPath);

        // payload 能被启动就说明插件已经启用，避免把 enabled 写成 false
        // 让插件下次加载时误判为“已禁用”。
        config.Enabled = true;

        switch (options.Mode)
        {
            // 由计划任务调用：执行一次动作，写回状态后立刻退出，不建窗口。
            case LaunchMode.RunTask:
                RunScheduledAction(options, config, configPath);
                Exit();
                return;

            case LaunchMode.Cancel:
                config.ScheduleEnabled = false;
                config.Save(configPath);
                TaskScheduler.Reconcile(Environment.ProcessPath ?? "", configPath);
                if (!options.ShowWindow) { Exit(); return; }
                break;

            // 每次插件加载 / 命令执行都会走到这里：按配置重建任务并清理遗留任务。
            case LaunchMode.Reconcile:
                TaskScheduler.Reconcile(Environment.ProcessPath ?? "", configPath);
                if (!options.ShowWindow) { Exit(); return; }
                break;

            case LaunchMode.Schedule:
                config.Action = options.Action;
                config.Time = options.Time;
                config.RepeatDaily = options.RepeatDaily;
                config.ScheduleEnabled = true;
                config.Save(configPath);
                TaskScheduler.Reconcile(Environment.ProcessPath ?? "", configPath);
                break;
        }

        _window = new MainWindow(options, config, configPath);

        if (options.Mode is LaunchMode.Normal or LaunchMode.Settings or LaunchMode.Schedule
            or LaunchMode.Cancel or LaunchMode.Reconcile)
            _window.Activate();
    }

    /// <summary>计划任务触发时执行一次电源动作，并更新触发记录。</summary>
    private static void RunScheduledAction(CliOptions options, SharedConfig config, string configPath)
    {
        var action = PowerActions.Parse(options.Action);

        // 先落盘再执行：休眠/关机一旦生效，进程会被挂起或结束，
        // 之后再写配置就来不及了，会导致界面上仍显示“未执行”。
        try
        {
            config.LastFiredDate = DateTime.Now.ToString("yyyy-MM-dd");
            if (!config.RepeatDaily)
                config.ScheduleEnabled = false;
            config.Save(configPath);
        }
        catch (Exception ex)
        {
            TaskScheduler.Log("写回配置失败：" + ex.Message);
        }

        TaskScheduler.Log($"run-task 开始：{options.Action}");
        try
        {
            PowerActions.Execute(action);
            TaskScheduler.WriteLastError(null);
            TaskScheduler.Log($"run-task 完成：{options.Action}");
        }
        catch (Exception ex)
        {
            TaskScheduler.WriteLastError(ex.Message);
            TaskScheduler.Log($"run-task 失败：{options.Action} · {ex.Message}");
        }
    }
}
