#include "ProcessRunner.h"
#include "ConfigStore.h"
#include "../../../SDK/SDK_MN.hpp"

#include <windows.h>
#include <tlhelp32.h>

#include <algorithm>
#include <cwchar>
#include <mutex>
#include <vector>

namespace BlackoutPlugin {

namespace {

std::mutex g_procMu;
HANDLE g_hProcess = nullptr;
HANDLE g_hThread = nullptr;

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

std::wstring SelfDirWide() {
    std::string dir = mn::Api::GetSelfDir();
    std::replace(dir.begin(), dir.end(), '/', '\\');
    std::wstring wide = Utf8ToWide(dir);
    wchar_t full[MAX_PATH] = {};
    if (GetFullPathNameW(wide.c_str(), MAX_PATH, full, nullptr) == 0) return wide;
    return full;
}

std::wstring QuoteWide(const std::wstring& s) {
    if (s.find(L' ') == std::wstring::npos && s.find(L'\t') == std::wstring::npos) return s;
    return L"\"" + s + L"\"";
}

std::string QuoteUtf8(const std::string& s) {
    return WideToUtf8(QuoteWide(Utf8ToWide(s)));
}

BOOL CALLBACK CloseWindowProc(HWND hwnd, LPARAM lParam) {
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    if (pid == static_cast<DWORD>(lParam)) {
        PostMessageW(hwnd, WM_CLOSE, 0, 0);
    }
    return TRUE;
}

bool IsOurPayloadPath(const std::wstring& imagePath) {
    std::wstring payload = SelfDirWide() + L"\\payload\\BlackoutTimer.exe";
    return _wcsicmp(imagePath.c_str(), payload.c_str()) == 0;
}

void StopAllPayloadProcessesUnlocked() {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return;

    PROCESSENTRY32W pe = {};
    pe.dwSize = sizeof(pe);
    if (Process32FirstW(snap, &pe)) {
        do {
            if (pe.th32ProcessID == 0 || pe.th32ProcessID == GetCurrentProcessId()) continue;
            HANDLE h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE, FALSE, pe.th32ProcessID);
            if (!h) continue;

            wchar_t image[MAX_PATH] = {};
            DWORD size = MAX_PATH;
            bool matched = false;
            if (QueryFullProcessImageNameW(h, 0, image, &size)) {
                matched = IsOurPayloadPath(image);
            }
            if (matched) {
                EnumWindows(CloseWindowProc, static_cast<LPARAM>(pe.th32ProcessID));
                if (WaitForSingleObject(h, 1000) == WAIT_TIMEOUT) {
                    TerminateProcess(h, 0);
                }
            }
            CloseHandle(h);
        } while (Process32NextW(snap, &pe));
    }
    CloseHandle(snap);
}

void CloseHandles() {
    if (g_hThread) { CloseHandle(g_hThread); g_hThread = nullptr; }
    if (g_hProcess) { CloseHandle(g_hProcess); g_hProcess = nullptr; }
}

}

std::string PayloadPathUtf8() {
    return WideToUtf8(SelfDirWide() + L"\\payload\\BlackoutTimer.exe");
}

std::string BuildPayloadCommand(const std::string& args) {
    std::wstring exe = SelfDirWide() + L"\\payload\\BlackoutTimer.exe";
    std::wstring cfg = Utf8ToWide(LocalConfigPath());
    std::wstring cmd = L"\"" + exe + L"\" " + Utf8ToWide(args) + L" --config " + QuoteWide(cfg);
    return WideToUtf8(cmd);
}

std::string BuildPayloadCmdCommand(const std::string& args) {
    std::wstring exe = SelfDirWide() + L"\\payload\\BlackoutTimer.exe";
    std::wstring cfg = Utf8ToWide(LocalConfigPath());

    // 宿主执行 Cmd 动作时会自带一个控制台（表现为 cmd 窗口残留），因此这里：
    //   1) 不再用 /min，避免设置窗口被最小化；
    //   2) 末尾追加 & exit，保证外层控制台在命令结束后立即关闭；
    //   3) 保留 cmd.exe 前缀，若宿主不带控制台也能独立执行。
    std::wstring cmd = L"cmd.exe /d /c start \"\" \"" + exe + L"\" " +
                       Utf8ToWide(args) + L" --config \"" + cfg + L"\" & exit";
    return WideToUtf8(cmd);
}

bool PayloadExists(std::string* error) {
    std::wstring path = SelfDirWide() + L"\\payload\\BlackoutTimer.exe";
    if (GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES) {
        if (error) *error = "payload/BlackoutTimer.exe not found";
        return false;
    }
    return true;
}

bool IsPayloadRunningUnlocked() {
    if (!g_hProcess) return false;
    return WaitForSingleObject(g_hProcess, 0) == WAIT_TIMEOUT;
}

bool IsPayloadRunning() {
    std::lock_guard<std::mutex> lock(g_procMu);
    return IsPayloadRunningUnlocked();
}

bool StartPayload(const std::string& args, bool keepHandle, std::string* error) {
    std::lock_guard<std::mutex> lock(g_procMu);

    if (!PayloadExists(error)) return false;

    std::wstring exe = SelfDirWide() + L"\\payload\\BlackoutTimer.exe";
    std::wstring cfg = Utf8ToWide(LocalConfigPath());
    std::wstring cmd = L"\"" + exe + L"\" " + Utf8ToWide(args) + L" --config " + QuoteWide(cfg);

    STARTUPINFOW si = {};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi = {};
    DWORD flags = keepHandle ? CREATE_NO_WINDOW : 0;
    std::vector<wchar_t> mutableCmd(cmd.begin(), cmd.end());
    mutableCmd.push_back(L'\0');

    BOOL ok = CreateProcessW(
        exe.c_str(),
        mutableCmd.data(),
        nullptr,
        nullptr,
        FALSE,
        flags,
        nullptr,
        SelfDirWide().c_str(),
        &si,
        &pi);

    if (!ok) {
        if (error) *error = "CreateProcessW failed: " + std::to_string(GetLastError());
        return false;
    }

    if (keepHandle) {
        g_hProcess = pi.hProcess;
        g_hThread = pi.hThread;
    } else {
        CloseHandle(pi.hProcess);
        CloseHandle(pi.hThread);
    }
    return true;
}

bool StopPayload() {
    std::lock_guard<std::mutex> lock(g_procMu);
    StopAllPayloadProcessesUnlocked();

    if (!g_hProcess) return true;

    DWORD pid = GetProcessId(g_hProcess);
    if (pid) EnumWindows(CloseWindowProc, static_cast<LPARAM>(pid));
    if (WaitForSingleObject(g_hProcess, 2000) == WAIT_TIMEOUT) {
        TerminateProcess(g_hProcess, 0);
        WaitForSingleObject(g_hProcess, 1000);
    }
    CloseHandles();
    return true;
}

bool LaunchPayloadSettings(std::string* error) {
    return StartPayload("--settings", false, error);
}

}
