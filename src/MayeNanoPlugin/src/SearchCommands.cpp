#include "SearchCommands.h"
#include "ProcessRunner.h"
#include "ConfigStore.h"

#include <windows.h>

#include <algorithm>
#include <cctype>
#include <deque>
#include <string>
#include <vector>

namespace BlackoutPlugin::SearchCommands {

namespace {

std::deque<std::string> g_pool;
std::vector<mn::SEARCH_RESULT_ITEM> g_results;

const char* ssp(const std::string& s) {
    g_pool.push_back(s);
    return g_pool.back().c_str();
}

std::string LowerAscii(std::string s) {
    std::transform(s.begin(), s.end(), s.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
    return s;
}

bool Contains(const std::string& s, const char* needle) {
    return s.find(needle) != std::string::npos;
}

std::string ExtractTime(const std::string& s) {
    for (size_t i = 0; i + 4 < s.size(); ++i) {
        if (std::isdigit(static_cast<unsigned char>(s[i])) &&
            std::isdigit(static_cast<unsigned char>(s[i + 1])) &&
            s[i + 2] == ':' &&
            std::isdigit(static_cast<unsigned char>(s[i + 3])) &&
            std::isdigit(static_cast<unsigned char>(s[i + 4]))) {
            return s.substr(i, 5);
        }
    }
    return "";
}

bool IsDaily(const std::string& s) {
    return Contains(s, "daily") || Contains(s, "repeat") || Contains(s, "每天") || Contains(s, "每日");
}

std::wstring Utf8ToWide(const std::string& s) {
    if (s.empty()) return L"";
    int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), nullptr, 0);
    std::wstring out(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), out.data(), n);
    return out;
}

// 读取 payload 写下的 task-status.txt（key=value 行），取出 summary 一行用于列表展示。
std::string ReadTaskStatusLine(const char* key) {
    std::string cfg = LocalConfigPath();
    auto slash = cfg.find_last_of("\\/");
    if (slash == std::string::npos) return "";
    std::string path = cfg.substr(0, slash + 1) + "task-status.txt";

    HANDLE h = CreateFileW(Utf8ToWide(path).c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                           nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (h == INVALID_HANDLE_VALUE) return "";

    std::string content;
    char buf[1024];
    DWORD read = 0;
    while (ReadFile(h, buf, sizeof(buf), &read, nullptr) && read > 0) {
        content.append(buf, read);
        if (content.size() > 8192) break;
    }
    CloseHandle(h);

    std::string prefix = std::string(key) + "=";
    size_t pos = content.find(prefix);
    if (pos == std::string::npos) return "";
    pos += prefix.size();
    size_t end = content.find_first_of("\r\n", pos);
    return content.substr(pos, end == std::string::npos ? std::string::npos : end - pos);
}

enum class CommandKind { None, Blackout, Schedule, Cancel, Settings, Repair };

struct ParsedCommand {
    CommandKind kind = CommandKind::None;
    std::string action = "sleep";
    std::string time;
    bool daily = false;
};

ParsedCommand ParseCommand(const std::string& raw) {
    std::string all = LowerAscii(raw) + " " + LowerAscii(raw);
    ParsedCommand cmd;

    if (Contains(all, "blackout") || Contains(raw, "黑屏")) {
        cmd.kind = CommandKind::Blackout;
        return cmd;
    }
    if (Contains(all, "cancel") || Contains(raw, "取消")) {
        cmd.kind = CommandKind::Cancel;
        return cmd;
    }
    if (Contains(all, "repair") || Contains(all, "check") || Contains(all, "fix") ||
        Contains(raw, "修复") || Contains(raw, "检查") || Contains(raw, "自检")) {
        cmd.kind = CommandKind::Repair;
        return cmd;
    }

    if (Contains(all, "shutdown") || Contains(all, "poweroff") || Contains(raw, "关机")) {
        cmd.kind = CommandKind::Schedule;
        cmd.action = "shutdown";
    } else if (Contains(all, "hibernate") || Contains(raw, "休眠")) {
        cmd.kind = CommandKind::Schedule;
        cmd.action = "hibernate";
    } else if (Contains(all, "sleep") || Contains(raw, "睡眠")) {
        cmd.kind = CommandKind::Schedule;
        cmd.action = "sleep";
    }

    if (cmd.kind == CommandKind::Schedule) {
        cmd.time = ExtractTime(raw);
        cmd.daily = IsDaily(all);
        return cmd;
    }

    if (Contains(all, "settings") || Contains(all, "option") || Contains(raw, "设置")) {
        cmd.kind = CommandKind::Settings;
    }
    return cmd;
}

std::string ScheduleArgs(const std::string& action, const std::string& time, bool daily) {
    std::string args = "--schedule " + action + " " + time;
    if (daily) args += " --daily";
    return args;
}

std::string ActionLabel(const std::string& action) {
    if (action == "shutdown") return "关机";
    if (action == "hibernate") return "休眠";
    return "睡眠";
}

void AddItem(const std::string& name, const std::string& sub, const std::string& args, unsigned int boost) {
    mn::SEARCH_RESULT_ITEM item = {};
    item.boost = boost;
    item.name = ssp(name);
    item.nameSub = ssp(sub);
    item.action = mn::code::searchItemAction::Cmd;
    item.param_0 = ssp(BuildPayloadCmdCommand(args));
    g_results.push_back(item);
}

// 只展示、不执行的状态项，让用户确认当前定时任务与计划任务是否真的生效。
void AddStatusItem(const PluginConfig& cfg) {
    std::string pending = "当前定时：" + cfg.time + " " + ActionLabel(cfg.action) +
                          (cfg.repeatDaily ? "（每天）" : "（仅一次）");
    std::string summary = ReadTaskStatusLine("summary");

    mn::SEARCH_RESULT_ITEM item = {};
    item.boost = 110;
    item.name = ssp(pending);
    item.nameSub = ssp(summary.empty() ? "计划任务状态未知 · st repair 检查修复"
                                       : summary + " · st repair 检查");
    item.action = mn::code::searchItemAction::Nil;
    g_results.push_back(item);
}

}

void Register(mn::_SEARCH_INFO* info) {
    if (!info) return;
    info->name = "黑屏与定时电源";
    info->desc = "命令：st sleep/shutdown/hibernate HH:MM [daily]、st cancel、st repair、st settings；定时由 Windows 计划任务执行";
    info->icon = "icon.png";
    info->boost = 200;
    info->keys = "st\0bt\0黑屏\0定时\0电源\0关机\0休眠\0睡眠\0取消\0修复\0检查\0\0";
    info->regex = nullptr;
    info->fn = [](const char* prefix, const char* key, const char* key_low) -> mn::SEARCH_RESULT_LIST {
        PluginConfig cfg;
        LoadConfig(cfg);
        return Build(prefix, key, key_low, cfg);
    };
    info->fn_free = Free;
}

mn::SEARCH_RESULT_LIST Build(const char*, const char* key, const char* key_low, const PluginConfig& cfg) {
    Free();

    std::string raw = key ? key : "";
    if (raw.empty() && key_low) raw = key_low;
    ParsedCommand cmd = ParseCommand(raw);
    std::string time = cmd.time.empty() ? cfg.time : cmd.time;

    if (cmd.kind == CommandKind::Blackout) {
        AddItem("一键黑屏", "st blackout · 点击或 Esc 解除", "--blackout", 600);
    } else if (cmd.kind == CommandKind::Schedule) {
        std::string label = "设置 " + time + " " + ActionLabel(cmd.action) + (cmd.daily ? "（每天）" : "");
        std::string sub = "st " + cmd.action + " " + time + (cmd.daily ? " daily" : "") + " · 写入计划任务";
        AddItem(label, sub, ScheduleArgs(cmd.action, time, cmd.daily), 600);
    } else if (cmd.kind == CommandKind::Cancel) {
        AddItem("取消定时", "st cancel · 删除计划任务并清理遗留任务", "--cancel --show", 600);
    } else if (cmd.kind == CommandKind::Repair) {
        AddItem("检查 / 修复计划任务", "st repair · 校准任务并清理历史遗留电源任务", "--reconcile --show", 600);
    } else if (cmd.kind == CommandKind::Settings) {
        AddItem("打开设置", "st settings · 调整动作、时间与重复方式", "--settings", 600);
    } else {
        // 默认列表把“打开设置”放第一项，避免用户只输入 st 就回车时误触全屏黑屏。
        AddItem("打开设置", "st settings · 调整动作、时间与重复方式", "--settings", 320);
        AddItem("设置睡眠", "st sleep HH:MM [daily]", ScheduleArgs("sleep", time, cfg.repeatDaily), 310);
        AddItem("设置关机", "st shutdown HH:MM [daily]", ScheduleArgs("shutdown", time, cfg.repeatDaily), 300);
        AddItem("设置休眠", "st hibernate HH:MM [daily]", ScheduleArgs("hibernate", time, cfg.repeatDaily), 290);
        AddItem("取消定时", "st cancel · 删除计划任务并清理遗留任务", "--cancel --show", 280);
        AddItem("检查 / 修复计划任务", "st repair · 校准任务并清理历史遗留电源任务", "--reconcile --show", 270);
        if (cfg.scheduleEnabled) AddStatusItem(cfg);
        AddItem("一键黑屏", "st blackout · 全屏黑屏，点击或 Esc 退出", "--blackout", 100);
    }

    return { g_results.data(), static_cast<unsigned int>(g_results.size()) };
}

void Free() {
    g_results.clear();
    g_pool.clear();
}

}
