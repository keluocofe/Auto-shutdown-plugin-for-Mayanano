namespace BlackoutTimer;

public enum LaunchMode
{
    Normal,
    Settings,
    Blackout,
    Schedule,
    Cancel,
    /// <summary>由计划任务调用：执行一次电源动作后退出，不创建窗口。</summary>
    RunTask,
    /// <summary>重新校对计划任务（创建/更新/删除/清理遗留），可选显示窗口。</summary>
    Reconcile
}

public sealed class CliOptions
{
    public LaunchMode Mode { get; private set; } = LaunchMode.Normal;
    public string Action { get; private set; } = "sleep";
    public string Time { get; private set; } = "22:30";
    public bool RepeatDaily { get; private set; }
    public bool ShowWindow { get; private set; }
    public string? ConfigPath { get; private set; }

    public static CliOptions Parse(string[] args)
    {
        var options = new CliOptions();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--blackout":
                    options.Mode = LaunchMode.Blackout;
                    break;
                case "--settings":
                    options.Mode = LaunchMode.Settings;
                    break;
                case "--cancel":
                    options.Mode = LaunchMode.Cancel;
                    break;
                case "--reconcile":
                    options.Mode = LaunchMode.Reconcile;
                    break;
                case "--show":
                    options.ShowWindow = true;
                    break;
                case "--run-task":
                    options.Mode = LaunchMode.RunTask;
                    if (i + 1 < args.Length && !IsSwitch(args[i + 1]))
                        options.Action = NormalizeTaskAction(args[++i]);
                    break;
                case "--daily":
                    options.RepeatDaily = true;
                    break;
                case "--schedule":
                    options.Mode = LaunchMode.Schedule;
                    // 只有下一个参数不是开关时才消费，避免把 --config 当成动作/时间。
                    if (i + 1 < args.Length && !IsSwitch(args[i + 1]))
                        options.Action = NormalizeAction(args[++i]);
                    if (i + 1 < args.Length && !IsSwitch(args[i + 1]))
                        options.Time = NormalizeTime(args[++i]);
                    break;
                case "--config":
                    if (i + 1 < args.Length && !IsSwitch(args[i + 1]))
                        options.ConfigPath = args[++i];
                    break;
            }
        }
        return options;
    }

    private static bool IsSwitch(string value) =>
        value.StartsWith("--", StringComparison.Ordinal);

    private static string NormalizeAction(string value) => value.ToLowerInvariant() switch
    {
        "shutdown" or "关机" => "shutdown",
        "hibernate" or "休眠" => "hibernate",
        "sleep" or "睡眠" => "sleep",
        _ => "sleep"
    };

    /// <summary>计划任务里传的动作原样保留（含内部自检用的 notify）。</summary>
    private static string NormalizeTaskAction(string value) => value.ToLowerInvariant() switch
    {
        "shutdown" => "shutdown",
        "hibernate" => "hibernate",
        "notify" => "notify",
        _ => "sleep"
    };

    private static string NormalizeTime(string value)
    {
        if (TimeSpan.TryParse(value, out var time) && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1))
            return new TimeSpan(time.Hours, time.Minutes, 0).ToString(@"hh\:mm");
        return "22:30";
    }
}
