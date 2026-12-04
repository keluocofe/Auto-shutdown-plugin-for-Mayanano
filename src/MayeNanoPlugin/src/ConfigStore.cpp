#include "ConfigStore.h"

#include "../../../SDK/SDK_MN.hpp"

#include <windows.h>
#include <shlobj.h>

#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <ctime>
#include <fstream>
#include <sstream>

namespace BlackoutPlugin {

namespace {

constexpr int kSupportedSchema = 2;
const char* const kHostCfgJson = "mn.plugin.blackouttimer.cfg.v2";
const char* const kHostCfgSchema = "mn.plugin.blackouttimer.schema";
const char* const kHostCfgEnabled = "mn.plugin.blackouttimer.enabled";
const char* const kHostCfgVersion = "mn.plugin.blackouttimer.version";
const wchar_t* const kPluginRelDir = L"\\MayeNano\\Plugins\\mn.cc.arae.BlackoutTimer";
const wchar_t* const kConfigFileName = L"settings.v2.json";

std::wstring Utf8ToWide(const std::string& s) {
    if (s.empty()) return L"";
    int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), nullptr, 0);
    std::wstring out(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), out.data(), n);
    return out;
}

std::string WideToUtf8(const std::wstring& s) {
    if (s.empty()) return "";
    int n = WideCharToMultiByte(CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), nullptr, 0, nullptr, nullptr);
    std::string out(static_cast<size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, s.c_str(), static_cast<int>(s.size()), out.data(), n, nullptr, nullptr);
    return out;
}

std::wstring GetEnvW(const wchar_t* name) {
    DWORD n = GetEnvironmentVariableW(name, nullptr, 0);
    if (n == 0) return L"";
    std::wstring buf(static_cast<size_t>(n), L'\0');
    GetEnvironmentVariableW(name, buf.data(), n);
    buf.resize(static_cast<size_t>(n - 1));
    return buf;
}

std::wstring LocalConfigDirWide() {
    std::wstring base = GetEnvW(L"LOCALAPPDATA");
    if (base.empty()) {
        wchar_t path[MAX_PATH] = {};
        if (SUCCEEDED(SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, 0, path))) base = path;
    }
    return base + kPluginRelDir;
}

std::wstring LocalConfigPathWide() {
    return LocalConfigDirWide() + L"\\" + kConfigFileName;
}

std::string EscapeJson(const std::string& s) {
    std::ostringstream o;
    for (unsigned char c : s) {
        switch (c) {
        case '\\': o << "\\\\"; break;
        case '"': o << "\\\""; break;
        case '\n': o << "\\n"; break;
        case '\r': o << "\\r"; break;
        case '\t': o << "\\t"; break;
        default:
            if (c < 0x20) {
                char buf[8];
                std::snprintf(buf, sizeof(buf), "\\u%04x", c);
                o << buf;
            } else {
                o << static_cast<char>(c);
            }
        }
    }
    return o.str();
}

size_t SkipWs(const std::string& s, size_t p) {
    while (p < s.size() && std::isspace(static_cast<unsigned char>(s[p]))) ++p;
    return p;
}

bool ParseStringAt(const std::string& s, size_t& p, std::string& out) {
    p = SkipWs(s, p);
    if (p >= s.size() || s[p] != '"') return false;
    ++p;
    out.clear();
    while (p < s.size()) {
        char c = s[p++];
        if (c == '"') return true;
        if (c == '\\' && p < s.size()) {
            char e = s[p++];
            switch (e) {
            case 'n': out.push_back('\n'); break;
            case 'r': out.push_back('\r'); break;
            case 't': out.push_back('\t'); break;
            case '"': out.push_back('"'); break;
            case '\\': out.push_back('\\'); break;
            case 'u': {
                if (p + 4 <= s.size()) {
                    unsigned code = 0;
                    for (int i = 0; i < 4; ++i) {
                        char h = s[p + i];
                        code <<= 4;
                        if (h >= '0' && h <= '9') code += static_cast<unsigned>(h - '0');
                        else if (h >= 'a' && h <= 'f') code += static_cast<unsigned>(h - 'a' + 10);
                        else if (h >= 'A' && h <= 'F') code += static_cast<unsigned>(h - 'A' + 10);
                    }
                    p += 4;
                    if (code < 0x80) {
                        out.push_back(static_cast<char>(code));
                    } else if (code < 0x800) {
                        out.push_back(static_cast<char>(0xC0 | (code >> 6)));
                        out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                    } else {
                        out.push_back(static_cast<char>(0xE0 | (code >> 12)));
                        out.push_back(static_cast<char>(0x80 | ((code >> 6) & 0x3F)));
                        out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                    }
                }
                break;
            }
            default: out.push_back(e); break;
            }
        } else {
            out.push_back(c);
        }
    }
    return false;
}

bool ParseBoolAt(const std::string& s, size_t& p, bool& out) {
    p = SkipWs(s, p);
    if (s.compare(p, 4, "true") == 0) { out = true; p += 4; return true; }
    if (s.compare(p, 5, "false") == 0) { out = false; p += 5; return true; }
    return false;
}

bool ParseIntAt(const std::string& s, size_t& p, int& out) {
    p = SkipWs(s, p);
    size_t start = p;
    if (p < s.size() && (s[p] == '-' || s[p] == '+')) ++p;
    while (p < s.size() && std::isdigit(static_cast<unsigned char>(s[p]))) ++p;
    if (p == start) return false;
    out = std::atoi(s.substr(start, p - start).c_str());
    return true;
}

bool FindValuePos(const std::string& s, const char* key, size_t& valuePos) {
    std::string needle = "\"";
    needle += key;
    needle += "\"";
    size_t k = s.find(needle);
    if (k == std::string::npos) return false;
    size_t p = SkipWs(s, k + needle.size());
    if (p >= s.size() || s[p] != ':') return false;
    valuePos = SkipWs(s, p + 1);
    return true;
}

bool GetJsonString(const std::string& s, const char* key, std::string& out) {
    size_t p = 0;
    if (!FindValuePos(s, key, p)) return false;
    return ParseStringAt(s, p, out);
}

bool GetJsonBool(const std::string& s, const char* key, bool& out) {
    size_t p = 0;
    if (!FindValuePos(s, key, p)) return false;
    return ParseBoolAt(s, p, out);
}

bool GetJsonInt(const std::string& s, const char* key, int& out) {
    size_t p = 0;
    if (!FindValuePos(s, key, p)) return false;
    return ParseIntAt(s, p, out);
}

bool ReadTextFile(const std::wstring& path, std::string& out) {
    std::ifstream f(path.c_str(), std::ios::binary);
    if (!f) return false;
    out.assign(std::istreambuf_iterator<char>(f), std::istreambuf_iterator<char>());
    return true;
}

bool WriteTextFileAtomic(const std::wstring& path, const std::string& content) {
    std::wstring dir = path.substr(0, path.find_last_of(L'\\'));
    SHCreateDirectoryExW(nullptr, dir.c_str(), nullptr);

    std::wstring bak = path + L".bak";
    if (GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES) {
        CopyFileW(path.c_str(), bak.c_str(), FALSE);
    }

    std::wstring tmp = path + L".tmp";
    {
        std::ofstream f(tmp.c_str(), std::ios::binary | std::ios::trunc);
        if (!f) return false;
        f.write(content.data(), static_cast<std::streamsize>(content.size()));
        if (!f) return false;
    }
    return MoveFileExW(tmp.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH) != FALSE;
}

bool ParseJson(const std::string& json, PluginConfig& cfg) {
    if (json.empty()) return false;
    PluginConfig c;
    std::string tmp;
    if (GetJsonInt(json, "schema", c.schema)) {
        if (c.schema > kSupportedSchema) {
            cfg = c;
            cfg.updatedAt.clear();
            return false;
        }
    }
    if (GetJsonString(json, "pluginVersion", tmp)) c.pluginVersion = tmp;
    if (GetJsonString(json, "payloadVersion", tmp)) c.payloadVersion = tmp;
    if (GetJsonBool(json, "enabled", c.enabled)) {}
    else {
        int enabledInt = 0;
        if (GetJsonInt(json, "enabled", enabledInt)) c.enabled = enabledInt != 0;
    }
    if (GetJsonBool(json, "scheduleEnabled", c.scheduleEnabled)) {}
    if (GetJsonBool(json, "hideCursor", c.hideCursor)) {}
    if (GetJsonString(json, "action", c.action)) {}
    if (GetJsonString(json, "time", c.time)) {}
    if (GetJsonBool(json, "repeatDaily", c.repeatDaily)) {}
    if (GetJsonString(json, "lastFiredDate", c.lastFiredDate)) {}
    if (GetJsonString(json, "updatedAt", c.updatedAt)) {}
    cfg = c;
    NormalizeConfig(cfg);
    return true;
}

std::string ToJson(const PluginConfig& cfg) {
    std::ostringstream o;
    o << "{\n";
    o << "  \"schema\": " << cfg.schema << ",\n";
    o << "  \"pluginVersion\": \"" << EscapeJson(cfg.pluginVersion) << "\",\n";
    o << "  \"payloadVersion\": \"" << EscapeJson(cfg.payloadVersion) << "\",\n";
    o << "  \"enabled\": " << (cfg.enabled ? "true" : "false") << ",\n";
    o << "  \"scheduleEnabled\": " << (cfg.scheduleEnabled ? "true" : "false") << ",\n";
    o << "  \"hideCursor\": " << (cfg.hideCursor ? "true" : "false") << ",\n";
    o << "  \"action\": \"" << EscapeJson(cfg.action) << "\",\n";
    o << "  \"time\": \"" << EscapeJson(cfg.time) << "\",\n";
    o << "  \"repeatDaily\": " << (cfg.repeatDaily ? "true" : "false") << ",\n";
    o << "  \"lastFiredDate\": \"" << EscapeJson(cfg.lastFiredDate) << "\",\n";
    o << "  \"updatedAt\": \"" << EscapeJson(cfg.updatedAt) << "\"\n";
    o << "}\n";
    return o.str();
}

bool ReadLegacyConfig(PluginConfig& cfg) {
    const wchar_t* paths[] = {
        L"\\BlackoutTimer\\settings.json",
        L"\\BlackoutTimer\\config.json"
    };
    std::wstring roots[] = { GetEnvW(L"APPDATA"), GetEnvW(L"LOCALAPPDATA") };
    for (const auto& root : roots) {
        if (root.empty()) continue;
        for (auto rel : paths) {
            std::string json;
            if (!ReadTextFile(root + rel, json)) continue;
            if (!ParseJson(json, cfg)) continue;
            if (cfg.schema < 1) cfg.schema = 1;
            cfg.enabled = true;
            cfg.scheduleEnabled = true;
            cfg.updatedAt.clear();
            return true;
        }
    }
    return false;
}

}

std::string NowIsoLocal() {
    std::time_t t = std::time(nullptr);
    std::tm tm = {};
    localtime_s(&tm, &t);
    char buf[32] = {};
    std::strftime(buf, sizeof(buf), "%Y-%m-%dT%H:%M:%S", &tm);
    return buf;
}

void NormalizeConfig(PluginConfig& cfg) {
    if (cfg.schema < 1 || cfg.schema > kSupportedSchema) cfg.schema = kSupportedSchema;
    if (cfg.pluginVersion.empty()) cfg.pluginVersion = "1.0.0.1";
    if (cfg.payloadVersion.empty()) cfg.payloadVersion = "1.0.0.1";
    if (cfg.action != "sleep" && cfg.action != "hibernate" && cfg.action != "shutdown") cfg.action = "sleep";
    if (cfg.time.size() != 5 || cfg.time[2] != ':') cfg.time = "22:30";
    int h = std::atoi(cfg.time.substr(0, 2).c_str());
    int m = std::atoi(cfg.time.substr(3, 2).c_str());
    if (h < 0 || h > 23 || m < 0 || m > 59) cfg.time = "22:30";
}

std::string LocalConfigPath() {
    return WideToUtf8(LocalConfigPathWide());
}

bool LoadConfig(PluginConfig& out) {
    PluginConfig fromHost, fromLocal, fromLegacy;
    bool okHost = ParseJson(mn::Api::GetCfgItem(kHostCfgJson, "", 8192), fromHost);
    bool okLocal = ParseJson([&] {
        std::string json;
        return ReadTextFile(LocalConfigPathWide(), json) ? json : std::string();
    }(), fromLocal);
    bool okLegacy = false;

    if (okHost && okLocal) {
        out = (fromHost.updatedAt >= fromLocal.updatedAt) ? fromHost : fromLocal;
    } else if (okHost) {
        out = fromHost;
    } else if (okLocal) {
        out = fromLocal;
    } else {
        okLegacy = ReadLegacyConfig(fromLegacy);
        out = okLegacy ? fromLegacy : PluginConfig();
    }

    NormalizeConfig(out);
    if (okLegacy) out.updatedAt = NowIsoLocal();
    return okHost || okLocal || okLegacy;
}

bool SaveConfig(const PluginConfig& cfg) {
    PluginConfig c = cfg;
    NormalizeConfig(c);
    if (c.updatedAt.empty()) c.updatedAt = NowIsoLocal();

    std::string json = ToJson(c);
    bool okHost = mn::Api::SetCfgItem(kHostCfgJson, json.c_str()) != Null;
    mn::Api::SetCfgItem(kHostCfgSchema, std::to_string(c.schema).c_str());
    mn::Api::SetCfgItem(kHostCfgEnabled, c.enabled ? "1" : "0");
    mn::Api::SetCfgItem(kHostCfgVersion, c.pluginVersion.c_str());

    bool okLocal = WriteTextFileAtomic(LocalConfigPathWide(), json);
    return okHost || okLocal;
}

}
