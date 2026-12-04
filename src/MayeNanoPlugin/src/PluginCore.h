#pragma once

#include "../../../SDK/SDK_MN.hpp"

namespace BlackoutPlugin::PluginCore {

void OnLoad();
void OnEnable();
void OnDisable();
void OnDestroy();
void OnOpenOption();
void OnSearchInit(mn::_SEARCH_INFO* info);
mn::SEARCH_RESULT_LIST OnSearch(const char* prefix, const char* key, const char* key_low);
void OnSearchFree();

}
