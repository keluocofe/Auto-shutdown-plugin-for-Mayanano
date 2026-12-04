#pragma once

#include <algorithm>
#include <cstddef>
#include <string>

#ifndef MN_SDK_VERSION
#define MN_SDK_VERSION 2
#endif

#ifndef Null
#define Null 0
#endif

#ifndef False
#define False 0
#endif

#ifndef True
#define True 1
#endif

#define __MN_PLUGIN_IN__ extern "C" __declspec(dllexport)

namespace mn {

namespace code {

namespace type {
enum : unsigned int {
    Search = 100
};
}

namespace notify {
enum : unsigned int {
    Load = 1000,
    Destroy = 9999,
    Enable = 2010,
    Disable = 2020,
    Open_Option = 3000,
    Search_Init = 5000
};
}

namespace searchItemAction {
enum : unsigned int {
    Nil = 0,
    Copy = 101,
    NewKey = 102,
    Cmd = 103,
    Run = 104
};
}

}

using _MN_RESULT = long long;
using PFN_API_FN = void* (*)(void* ctx, unsigned int op, void* p1, void* p2, void* p3, void* p4, void* p5);
using PFN_Notify = _MN_RESULT (*)(unsigned int msg, void* param1, void* param2);

struct _PLUGIN_INFO {
    unsigned int sdk_version = Null;
    const char* name = Null;
    const char* description = Null;
    const char* version = Null;
    const char* author = Null;
    const char* email = Null;
    const char* homepage = Null;
    unsigned int type = Null;
    PFN_Notify fnNotify = Null;
};

struct SEARCH_RESULT_ITEM {
    unsigned int boost = 0;
    bool isWordWrap = false;
    const char* name = Null;
    const char* nameSub = Null;
    const char* icon = Null;
    const unsigned char* iconBuf = Null;
    int iconBufLen = Null;
    unsigned int action = Null;
    const char* param_0 = Null;
    void* param_1 = Null;
};

struct SEARCH_RESULT_LIST {
    SEARCH_RESULT_ITEM* items = Null;
    unsigned int count = Null;
};

using PFN_SEARCH_CALLBACK = SEARCH_RESULT_LIST (*)(const char* prefix, const char* key, const char* key_low);
using PFN_SEARCH_FREE_CALLBACK = void (*)();

struct _SEARCH_INFO {
    const char* name = Null;
    const char* desc = Null;
    const char* icon = Null;
    unsigned int boost = Null;
    const char* keys = Null;
    const char* regex = Null;
    bool isRegexMatch = false;
    bool isGlobalResults = false;
    PFN_SEARCH_CALLBACK fn = Null;
    PFN_SEARCH_FREE_CALLBACK fn_free = Null;
};

inline PFN_API_FN _MN_API_FN = Null;
inline void* _MN_CTX = Null;

namespace Api {

enum class APIOPCODE : unsigned int {
    GetVersion = 50,
    GetSelfId = 100,
    GetSelfDir = 110,
    SetCfgItem = 210,
    GetCfgItem = 211
};

inline void* Call(unsigned int op, void* p1 = Null, void* p2 = Null, void* p3 = Null, void* p4 = Null, void* p5 = Null) {
    if (!_MN_API_FN || !_MN_CTX) return Null;
    return _MN_API_FN(_MN_CTX, op, p1, p2, p3, p4, p5);
}

inline void* Call(APIOPCODE op, void* p1 = Null, void* p2 = Null, void* p3 = Null, void* p4 = Null, void* p5 = Null) {
    return Call(static_cast<unsigned int>(op), p1, p2, p3, p4, p5);
}

inline std::string GetApiString(APIOPCODE op, size_t bufSize = 256) {
    std::string buf(bufSize, '\0');
    size_t ws = reinterpret_cast<size_t>(Call(op, buf.data(), reinterpret_cast<void*>(buf.size())));
    buf.resize((std::min)(ws, buf.size()));
    return buf;
}

inline std::string GetVersion() {
    return GetApiString(APIOPCODE::GetVersion, 50);
}

inline std::string GetSelfId() {
    return GetApiString(APIOPCODE::GetSelfId, 512);
}

inline std::string GetSelfDir() {
    return GetApiString(APIOPCODE::GetSelfDir, 2048);
}

inline bool SetCfgItem(const char* key, const char* val) {
    return Call(APIOPCODE::SetCfgItem, const_cast<char*>(key), const_cast<char*>(val)) != Null;
}

inline std::string GetCfgItem(const char* key, const char* defVal = Null, size_t bufSize = 200) {
    std::string buf(bufSize, '\0');
    size_t ws = reinterpret_cast<size_t>(Call(
        APIOPCODE::GetCfgItem,
        reinterpret_cast<void*>(const_cast<char*>(key)),
        reinterpret_cast<void*>(const_cast<char*>(defVal)),
        buf.data(),
        reinterpret_cast<void*>(buf.size())));
    buf.resize((std::min)(ws, buf.size()));
    return buf;
}

}

}
