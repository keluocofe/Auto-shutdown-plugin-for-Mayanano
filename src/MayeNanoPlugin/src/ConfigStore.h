#pragma once

#include <string>

namespace BlackoutPlugin {

struct PluginConfig {
    int schema = 2;
    std::string pluginVersion = "1.0.0.1";
    std::string payloadVersion = "1.0.0.1";
    bool enabled = false;
    bool scheduleEnabled = false;
    bool hideCursor = true;
    std::string action = "sleep";
    std::string time = "22:30";
    bool repeatDaily = true;
    std::string lastFiredDate;
    std::string updatedAt;
};

bool LoadConfig(PluginConfig& out);
bool SaveConfig(const PluginConfig& cfg);
void NormalizeConfig(PluginConfig& cfg);
std::string LocalConfigPath();
std::string NowIsoLocal();

}
