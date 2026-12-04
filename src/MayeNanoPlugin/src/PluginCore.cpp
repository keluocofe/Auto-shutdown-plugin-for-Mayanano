#include "PluginCore.h"
#include "ConfigStore.h"
#include "ProcessRunner.h"
#include "SearchCommands.h"

#include <mutex>

namespace BlackoutPlugin::PluginCore {

namespace {

std::mutex g_stateMu;
PluginConfig g_cfg;
bool g_loaded = false;

PluginConfig Snapshot() {
    std::lock_guard<std::mutex> lock(g_stateMu);
    return g_cfg;
}

}

void OnLoad() {
    PluginConfig cfg;
    LoadConfig(cfg);
    {
        std::lock_guard<std::mutex> lock(g_stateMu);
        g_cfg = cfg;
        g_loaded = true;
    }
    if (cfg.enabled) {
        // 定时执行已改为 Windows 计划任务：宿主启动时静默校对一次，
        // 缺任务就补建，配置已取消就删除，并清理历史遗留的电源任务。
        StartPayload("--reconcile", false);
    }
}

void OnEnable() {
    PluginConfig cfg = Snapshot();
    cfg.enabled = true;
    cfg.updatedAt = NowIsoLocal();
    SaveConfig(cfg);
    {
        std::lock_guard<std::mutex> lock(g_stateMu);
        g_cfg = cfg;
    }
    StartPayload("--reconcile", false);
}

void OnDisable() {
    PluginConfig cfg = Snapshot();
    cfg.enabled = false;
    cfg.scheduleEnabled = false;
    cfg.updatedAt = NowIsoLocal();
    SaveConfig(cfg);
    {
        std::lock_guard<std::mutex> lock(g_stateMu);
        g_cfg = cfg;
    }
    // 停用插件时同时摘掉计划任务，避免用户以为已经关掉却仍在执行。
    StartPayload("--cancel", false);
    StopPayload();
}

void OnDestroy() {
    StopPayload();
    SearchCommands::Free();
    std::lock_guard<std::mutex> lock(g_stateMu);
    g_loaded = false;
}

void OnOpenOption() {
    LaunchPayloadSettings();
}

void OnSearchInit(mn::_SEARCH_INFO* info) {
    SearchCommands::Register(info);
}

mn::SEARCH_RESULT_LIST OnSearch(const char* prefix, const char* key, const char* key_low) {
    return SearchCommands::Build(prefix, key, key_low, Snapshot());
}

void OnSearchFree() {
    SearchCommands::Free();
}

}
