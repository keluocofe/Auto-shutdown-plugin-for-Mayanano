using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BlackoutTimer;

/// <summary>检测/启用系统休眠。</summary>
internal static class Hibernation
{
    // powrprof 的官方判定：系统是否允许休眠（受硬件、固件、策略共同影响）。
    // 比看 hiberfil.sys 可靠——该文件是受保护的系统文件，普通权限下连存在性都查不到。
    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsPwrHibernateAllowed();

    public static string HiberFile()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var root = Path.GetPathRoot(windows) ?? "C:\\";
        return Path.Combine(root, "hiberfil.sys");
    }

    /// <summary>
    /// 先用系统 API 判断是否允许休眠；API 不可用时再退回检查 hiberfil.sys
    /// （读得到或拒绝访问都算存在，只有明确“找不到”才算不可用）。
    /// </summary>
    public static bool IsAvailable()
    {
        try
        {
            if (IsPwrHibernateAllowed())
                return true;
        }
        catch
        {
            // powrprof 调用失败时继续走文件探测。
        }

        try
        {
            using var stream = new FileStream(HiberFile(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>以管理员身份启用休眠（会弹 UAC）。</summary>
    public static bool RequestEnable(out string error)
    {
        error = "";
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/hibernate on")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var process = Process.Start(psi);
            process?.WaitForExit(20000);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
