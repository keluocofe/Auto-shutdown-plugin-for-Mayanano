#pragma once

#include "../../../SDK/SDK_MN.hpp"
#include "ConfigStore.h"

namespace BlackoutPlugin::SearchCommands {

void Register(mn::_SEARCH_INFO* info);
mn::SEARCH_RESULT_LIST Build(const char* prefix, const char* key, const char* key_low, const PluginConfig& cfg);
void Free();

}
