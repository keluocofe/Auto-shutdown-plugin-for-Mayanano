#pragma once

#include <string>

namespace BlackoutPlugin {

bool PayloadExists(std::string* error = nullptr);
bool StartPayload(const std::string& args, bool keepHandle, std::string* error = nullptr);
bool StopPayload();
bool IsPayloadRunning();
bool LaunchPayloadSettings(std::string* error = nullptr);
std::string PayloadPathUtf8();
std::string BuildPayloadCommand(const std::string& args);
std::string BuildPayloadCmdCommand(const std::string& args);

}
