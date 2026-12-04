using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BlackoutTimer;

internal enum PowerAction
{
    Sleep,
    Hibernate,
    Shutdown,
    Notify
}

internal static class PowerActions
{
    /// <summary>
    /// 执行电源动作。休眠/关机统一走 shutdown.exe（在 S0 现代待机机型上比
    /// SetSuspendState 可靠），睡眠走 powrprof 并带 rundll32 兜底。
    /// </summary>
    public static void Execute(PowerAction action)
    {
        switch (action)
        {
            case PowerAction.Notify:
                TaskScheduler.Log("run-task notify：自检触发正常");
                break;

            case PowerAction.Sleep:
                ExecuteSleep(false);
                break;

            case PowerAction.Hibernate:
            {
                // 没有 hiberfil.sys 时 shutdown /h 只会返回 0x80070490 之类的错误，
                // 到点什么都不做。这种情况直接降级为睡眠，并写清日志。
                if (!Hibernation.IsAvailable())
                {
                    TaskScheduler.Log("本机未启用休眠（缺少 hiberfil.sys），本次降级为睡眠");
                    ExecuteSleep(true);
                    break;
                }

                // shutdown /h 在休眠已启用时最可靠，失败再退回 API。
                var (code, output) = Run("shutdown.exe", "/h");
                if (code == 0)
                {
                    TaskScheduler.Log("已执行休眠（shutdown /h）");
                    break;
                }

                TaskScheduler.Log($"shutdown /h 返回 {code}：{output.Trim()}，尝试 SetSuspendState(true)");
                if (NativeMethods.SetSuspendState(true, true, false))
                {
                    TaskScheduler.Log("已执行休眠（SetSuspendState）");
                    break;
                }

                var err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException(
                    $"休眠失败（shutdown /h 返回 {code}，SetSuspendState 错误码 {err}）。" +
                    "请以管理员身份执行 powercfg /hibernate on 后再试。");
            }

            case PowerAction.Shutdown:
            {
                // 留 20 秒缓冲，用户可以 shutdown /a 撤销。
                var (code, output) = Run("shutdown.exe", "/s /t 20 /f /c \"MayeNano 定时关机\"");
                if (code != 0)
                    throw new InvalidOperationException($"关机失败（shutdown.exe 返回 {code}：{output.Trim()}）");
                TaskScheduler.Log("已发起关机（20 秒后执行）");
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }

    /// <summary>执行睡眠；<paramref name="fallback"/> 为 true 表示这是休眠的降级执行。</summary>
    private static void ExecuteSleep(bool fallback)
    {
        if (NativeMethods.SetSuspendState(false, true, false))
        {
            TaskScheduler.Log(fallback ? "已降级执行睡眠（休眠不可用）" : "已执行睡眠");
            return;
        }

        var err = Marshal.GetLastWin32Error();
        TaskScheduler.Log($"SetSuspendState(sleep) 失败：{err}，尝试 rundll32 兜底");
        RunDetached("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0");
        throw new InvalidOperationException(
            $"睡眠请求已发出（SetSuspendState 返回错误码 {err}）" + (fallback ? "；本机休眠不可用，已改用睡眠" : "") + "。");
    }

    public static PowerAction Parse(string action) => action switch
    {        "shutdown" => PowerAction.Shutdown,
        "hibernate" => PowerAction.Hibernate,
        "notify" => PowerAction.Notify,
        _ => PowerAction.Sleep
    };

    private static (int Code, string Output) Run(string fileName, string arguments)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(psi);
        if (process is null) return (-1, "");
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return (process.HasExited ? process.ExitCode : -1, output);
    }

    private static void RunDetached(string fileName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            TaskScheduler.Log("兜底命令启动失败：" + ex.Message);
        }
    }
}

internal static class NativeMethods
{
    [DllImport("user32.dll")]
    internal static extern int ShowCursor(bool show);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.Bool)] bool hibernate,
        [MarshalAs(UnmanagedType.Bool)] bool forceCritical,
        [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    internal static readonly IntPtr HWND_TOPMOST = new(-1);
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_SHOWWINDOW = 0x0040;
}
