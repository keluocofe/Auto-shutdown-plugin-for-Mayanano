using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace BlackoutTimer;

internal sealed class ReconcileResult
{
    public bool TaskRegistered { get; set; }
    public bool Created { get; set; }
    public bool Removed { get; set; }
    public string? NextRun { get; set; }
    public string Summary { get; set; } = "";
    public string? Error { get; set; }
    public List<string> StaleRemoved { get; } = new();
}

/// <summary>
/// 用 Windows 计划任务（schtasks）执行定时睡眠/休眠/关机。
/// 不依赖常驻进程，因此宿主结束 payload 后定时依然有效。
/// </summary>
internal static class TaskScheduler
{
    public const string TaskName = "MayeNano-BlackoutTimer";

    // 写进任务描述里的 ASCII 标记，用来识别“我们创建的任务”，包括历史遗留的旧任务。
    private const string Marker = "MayeNano.BlackoutTimer";

    public static string DataDir()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "MayeNano", "Plugins", "mn.cc.arae.BlackoutTimer");
    }

    public static string StatusPath() => Path.Combine(DataDir(), "task-status.txt");
    public static string LogPath() => Path.Combine(DataDir(), "task.log");
    public static string LastErrorPath() => Path.Combine(DataDir(), "last-error.txt");

    public static void WriteLastError(string? message)
    {
        try
        {
            var path = LastErrorPath();
            if (string.IsNullOrEmpty(message))
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            Directory.CreateDirectory(DataDir());
            File.WriteAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm}  {message}", new UTF8Encoding(false));
        }
        catch { }
    }

    public static string? ReadLastError()
    {
        try
        {
            var path = LastErrorPath();
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path, Encoding.UTF8).Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(DataDir());
            var path = LogPath();
            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
                File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}",
                new UTF8Encoding(false));
        }
        catch { }
    }

    /// <summary>把配置与计划任务对齐：启用则创建/更新，未启用则删除，并清理遗留任务。</summary>
    public static ReconcileResult Reconcile(string payloadExe, string configPath)
    {
        var result = new ReconcileResult();
        var cfg = SharedConfig.Load(configPath);

        // 先清理遗留任务，再按配置创建/校正当前任务，避免清理逻辑影响本次结果。
        try
        {
            result.StaleRemoved.AddRange(CleanupStale());
        }
        catch (Exception ex)
        {
            Log("清理遗留任务失败：" + ex.Message);
        }

        try
        {
            if (!cfg.ScheduleEnabled)
            {
                if (Remove(out var removeError))
                    result.Removed = true;
                else
                    result.Error = removeError;
                result.Summary = "未设置定时任务";
            }
            else if (Ensure(cfg, payloadExe, configPath, out var error, out var nextRun))
            {
                result.TaskRegistered = true;
                result.NextRun = nextRun;
                result.Summary = $"计划任务已就绪：{ActionLabel(cfg.Action)} · {nextRun}" +
                                 (cfg.RepeatDaily ? " · 每天" : " · 仅一次");

                if (cfg.Action == "hibernate" && !Hibernation.IsAvailable())
                    result.Summary += "。注意：本机未启用休眠（缺少 hiberfil.sys），到点会自动改为睡眠；需要真休眠请点“启用休眠”";
            }
            else
            {
                result.Error = error;
                result.Summary = $"计划任务设置失败：{error}";
            }
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
            result.Summary = $"计划任务设置异常：{ex.Message}";
        }

        if (result.StaleRemoved.Count > 0)
            result.Summary += $"（已清理 {result.StaleRemoved.Count} 个遗留任务）";

        var lastError = ReadLastError();
        if (lastError is not null)
            result.Summary += $"（上次执行失败：{lastError}）";

        WriteStatus(result);
        Log(result.Summary + (result.Error is null ? "" : " | " + result.Error));

        foreach (var name in result.StaleRemoved)
            Log("已删除遗留任务：" + name);

        return result;
    }

    /// <summary>创建或更新计划任务；签名一致时不重复写入。</summary>
    public static bool Ensure(SharedConfig cfg, string payloadExe, string configPath,
        out string error, out string nextRun)
    {
        error = "";
        nextRun = "";

        if (!File.Exists(payloadExe))
        {
            error = "找不到 payload：" + payloadExe;
            return false;
        }

        if (!TimeSpan.TryParse(cfg.Time, out var time))
            time = new TimeSpan(22, 30, 0);

        var start = NextStart(time, cfg.RepeatDaily);
        nextRun = start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        var signature = Signature(cfg, payloadExe, configPath);
        if (IsTaskUpToDate(signature, start, cfg.RepeatDaily))
            return true;

        var xmlPath = Path.Combine(Path.GetTempPath(), $"mayenano-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xmlPath, BuildTaskXml(cfg, payloadExe, configPath, start, signature),
                new UnicodeEncoding(false, true));

            var (code, _) = Run("schtasks.exe",
                $"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F");
            if (code != 0)
            {
                error = $"schtasks 返回 {code}";
                return false;
            }

            if (!IsTaskUpToDate(signature, start, cfg.RepeatDaily))
            {
                error = "任务创建后校验失败";
                return false;
            }

            Log($"已写入计划任务：{ActionLabel(cfg.Action)} · {start:yyyy-MM-dd HH:mm} · " +
                (cfg.RepeatDaily ? "每天" : "仅一次") + $" · sig={signature}");
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    public static bool Remove(out string error)
    {
        error = "";
        if (!IsRegistered()) return true;

        var (code, _) = Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F");
        if (code != 0 && IsRegistered())
        {
            error = $"删除计划任务失败（schtasks 返回 {code}）";
            return false;
        }
        return true;
    }

    public static bool IsRegistered()
    {
        var (code, _) = Run("schtasks.exe", $"/Query /TN \"{TaskName}\"");
        return code == 0;
    }

    /// <summary>
    /// 校验任务是否与期望一致：签名、启用状态、触发时间。
    /// 任务被外部禁用或时间被改掉时会返回 false，由调用方重建。
    /// </summary>
    private static bool IsTaskUpToDate(string signature, DateTime expectedStart, bool repeatDaily)
    {
        var (code, xml) = Run("schtasks.exe", $"/Query /TN \"{TaskName}\" /XML");
        if (code != 0 || string.IsNullOrWhiteSpace(xml)) return false;
        if (!xml.Contains(signature, StringComparison.Ordinal)) return false;
        if (xml.Contains("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase)) return false;

        var match = System.Text.RegularExpressions.Regex.Match(
            xml, "<StartBoundary>([^<]+)</StartBoundary>");
        if (!match.Success) return false;

        var actual = match.Groups[1].Value.Trim();
        return repeatDaily
            ? actual.Length >= 16 && actual.Substring(11, 5) == expectedStart.ToString("HH:mm")
            : actual == expectedStart.ToString("yyyy-MM-ddTHH:mm:ss");
    }

    /// <summary>扫描本机所有计划任务，删除由本插件创建但已不是当前任务名的旧任务。</summary>
    public static List<string> CleanupStale()
    {
        var removed = new List<string>();
        var (code, output) = Run("schtasks.exe", "/Query /FO CSV /NH");
        if (code != 0) return removed;

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            var name = FirstCsvField(line);
            if (string.IsNullOrEmpty(name)) continue;
            // schtasks 枚举出来的名字带前导反斜杠（\TaskName），比较前先归一化。
            var bare = name.TrimStart('\\');
            if (bare.Equals(TaskName, StringComparison.OrdinalIgnoreCase)) continue;

            var lower = bare.ToLowerInvariant();
            if (!lower.Contains("blackout") && !lower.Contains("mayenano") && !lower.Contains("电源"))
                continue;

            var (qCode, detail) = Run("schtasks.exe", $"/Query /TN \"{name}\" /FO LIST /V");
            if (qCode != 0) continue;

            // 只删确属本插件的任务：描述带标记，或动作里引用了我们的 payload。
            var ours = detail.Contains(Marker, StringComparison.OrdinalIgnoreCase) ||
                       detail.Contains("BlackoutTimer.exe", StringComparison.OrdinalIgnoreCase);
            if (!ours) continue;

            var (dCode, _) = Run("schtasks.exe", $"/Delete /TN \"{name}\" /F");
            if (dCode == 0) removed.Add(name);
        }
        return removed;
    }

    private static string FirstCsvField(string line)
    {
        if (line.StartsWith('"'))
        {
            var end = line.IndexOf('"', 1);
            return end > 1 ? line[1..end] : "";
        }
        var comma = line.IndexOf(',');
        return comma > 0 ? line[..comma] : line;
    }

    private static void WriteStatus(ReconcileResult result)
    {
        try
        {
            Directory.CreateDirectory(DataDir());
            var sb = new StringBuilder();
            sb.AppendLine("state=" + (result.Error is null ? (result.TaskRegistered ? "ok" : "idle") : "error"));
            sb.AppendLine("registered=" + (result.TaskRegistered ? "1" : "0"));
            sb.AppendLine("next=" + (result.NextRun ?? ""));
            sb.AppendLine("stale=" + result.StaleRemoved.Count);
            sb.AppendLine("summary=" + result.Summary.Replace("\r", " ").Replace("\n", " "));
            sb.AppendLine("checkedAt=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            var path = StatusPath();
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch { }
    }

    private static string BuildTaskXml(SharedConfig cfg, string payloadExe, string configPath,
        DateTime start, string signature)
    {
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var description = $"{Marker} sig={signature} action={cfg.Action} time={cfg.Time} daily={(cfg.RepeatDaily ? 1 : 0)}";
        var trigger = cfg.RepeatDaily
            ? $"""
                   <CalendarTrigger>
                     <StartBoundary>{start:yyyy-MM-ddTHH:mm:ss}</StartBoundary>
                     <Enabled>true</Enabled>
                     <ScheduleByDay>
                       <DaysInterval>1</DaysInterval>
                     </ScheduleByDay>
                   </CalendarTrigger>
               """
            : $"""
                   <TimeTrigger>
                     <StartBoundary>{start:yyyy-MM-ddTHH:mm:ss}</StartBoundary>
                     <Enabled>true</Enabled>
                   </TimeTrigger>
               """;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>MayeNano</Author>
                <Description>{XmlEscape(description)}</Description>
              </RegistrationInfo>
              <Triggers>
            {trigger}
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{XmlEscape(user)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{XmlEscape(payloadExe)}</Command>
                  <Arguments>{XmlEscape($"--run-task {cfg.Action} --config \"{configPath}\"")}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static string XmlEscape(string value) => value
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;")
        .Replace("'", "&apos;");

    private static DateTime NextStart(TimeSpan time, bool repeatDaily)
    {
        var now = DateTime.Now;
        var candidate = now.Date.Add(time);
        // 一次性任务若时间已过，顺延到明天，避免创建一个永不触发的任务。
        if (candidate <= now.AddSeconds(20))
            candidate = candidate.AddDays(1);
        return candidate;
    }

    private static string Signature(SharedConfig cfg, string payloadExe, string configPath)
    {
        var text = string.Join("|", cfg.Action, cfg.Time, cfg.RepeatDaily ? "1" : "0",
            payloadExe.ToLowerInvariant(), configPath.ToLowerInvariant());
        return Fnv1a(text).ToString("X8");
    }

    private static uint Fnv1a(string text)
    {
        uint hash = 2166136261;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 16777619;
        }
        return hash;
    }

    public static string ActionLabel(string action) => action switch
    {
        "shutdown" => "关机",
        "hibernate" => "休眠",
        "sleep" => "睡眠",
        "notify" => "自检",
        _ => "未知"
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

        // 不能预先指定 UTF8：schtasks /XML 输出的是带 BOM 的 UTF-16，
        // 按 UTF8 解码会得到夹着 \0 的乱码，导致签名比对永远失败、任务被反复重建。
        using var outBuf = new MemoryStream();
        using var errBuf = new MemoryStream();
        var errTask = Task.Run(() => process.StandardError.BaseStream.CopyTo(errBuf));
        process.StandardOutput.BaseStream.CopyTo(outBuf);
        errTask.Wait(5000);
        process.WaitForExit(15000);

        var text = Decode(outBuf.ToArray()) + Decode(errBuf.ToArray());
        return (process.HasExited ? process.ExitCode : -1, text);
    }

    /// <summary>按 BOM 推断真实编码；无 BOM 时用 NUL 字节比例区分 UTF-16 与 UTF-8。</summary>
    private static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        var zeros = 0;
        foreach (var b in bytes)
            if (b == 0) zeros++;
        if (zeros > bytes.Length / 4)
            return Encoding.Unicode.GetString(bytes);

        return Encoding.UTF8.GetString(bytes);
    }
}
