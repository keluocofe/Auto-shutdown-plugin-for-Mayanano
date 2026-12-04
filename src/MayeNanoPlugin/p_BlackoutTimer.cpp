#include "../../SDK/SDK_MN.hpp"
#include "src/PluginCore.h"

namespace {

const char* const kName = "黑屏与定时电源";
const char* const kDesc = "命令：st sleep/shutdown/hibernate HH:MM [daily]、st cancel、st repair、st settings；定时由 Windows 计划任务执行，关闭宿主也生效；点击或 Esc 解除黑屏";
const char* const kVersion = "1.0.0.1";
const char* const kAuthor = "WorkBuddy";
const char* const kEmail = "";
const char* const kHomepage = "https://github.com/25H/MayeNano";

mn::_MN_RESULT Notify(unsigned int msg, void* param1, void*) {
    switch (msg) {
    case mn::code::notify::Load:
        BlackoutPlugin::PluginCore::OnLoad();
        return Null;
    case mn::code::notify::Enable:
        BlackoutPlugin::PluginCore::OnEnable();
        return Null;
    case mn::code::notify::Disable:
        BlackoutPlugin::PluginCore::OnDisable();
        return Null;
    case mn::code::notify::Destroy:
        BlackoutPlugin::PluginCore::OnDestroy();
        return Null;
    case mn::code::notify::Open_Option:
        BlackoutPlugin::PluginCore::OnOpenOption();
        return Null;
    case mn::code::notify::Search_Init:
        BlackoutPlugin::PluginCore::OnSearchInit(reinterpret_cast<mn::_SEARCH_INFO*>(param1));
        return True;
    default:
        return Null;
    }
}

}

__MN_PLUGIN_IN__ mn::_PLUGIN_INFO _MN_Info(void* fn, void* ctx) {
    mn::_MN_API_FN = reinterpret_cast<mn::PFN_API_FN>(fn);
    mn::_MN_CTX = ctx;

    return {
        MN_SDK_VERSION,
        kName,
        kDesc,
        kVersion,
        kAuthor,
        kEmail,
        kHomepage,
        mn::code::type::Search,
        Notify
    };
}
