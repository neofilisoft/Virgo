#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN

#include <windows.h>
#include <filesystem>
#include <sstream>
#include <string>
#include <vector>

namespace fs = std::filesystem;

namespace
{
    std::wstring QuoteArg(const std::wstring& arg)
    {
        if (arg.empty()) return L"\"\"";
        if (arg.find_first_of(L" \t\"") == std::wstring::npos) return arg;
        std::wstring out = L"\"";
        for (wchar_t ch : arg)
        {
            if (ch == L'"') out += L"\\\"";
            else out += ch;
        }
        out += L"\"";
        return out;
    }

    std::wstring GetSelfPath()
    {
        wchar_t buf[MAX_PATH]{};
        GetModuleFileNameW(nullptr, buf, MAX_PATH);
        return buf;
    }

    DWORD RunProcessAndWait(const std::wstring& exePath, const std::wstring& args, const std::wstring& workDir, bool showConsole)
    {
        std::wostringstream cmd;
        cmd << QuoteArg(exePath);
        if (!args.empty()) cmd << L" " << args;

        std::wstring cmdStr = cmd.str();
        std::vector<wchar_t> cmdBuf(cmdStr.begin(), cmdStr.end());
        cmdBuf.push_back(L'\0');

        STARTUPINFOW si{};
        si.cb = sizeof(si);
        PROCESS_INFORMATION pi{};
        DWORD creationFlags = showConsole ? 0 : CREATE_NO_WINDOW;

        if (!CreateProcessW(
                exePath.c_str(),
                cmdBuf.data(),
                nullptr,
                nullptr,
                FALSE,
                creationFlags,
                nullptr,
                workDir.empty() ? nullptr : workDir.c_str(),
                &si,
                &pi))
        {
            return 1;
        }

        WaitForSingleObject(pi.hProcess, INFINITE);
        DWORD exitCode = 0;
        GetExitCodeProcess(pi.hProcess, &exitCode);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return exitCode;
    }
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR lpCmdLine, int)
{
    fs::path selfPath = GetSelfPath();
    fs::path rootDir = selfPath.parent_path();
    std::wstring exeName = selfPath.filename().wstring();

    fs::path engineTarget = rootDir / L"Data" / L"Managed" / exeName;
    if (!fs::exists(engineTarget))
        engineTarget = rootDir / L"Engine" / exeName;
    if (!fs::exists(engineTarget))
    {
        MessageBoxW(nullptr, (L"Missing runtime binary: " + engineTarget.wstring()).c_str(), L"Launch Error", MB_ICONERROR | MB_OK);
        return 2;
    }

    std::wstring extraArgs = lpCmdLine ? std::wstring(lpCmdLine) : L"";
    bool showConsole = extraArgs.find(L"--debug") != std::wstring::npos ||
                       extraArgs.find(L"--console") != std::wstring::npos;
    fs::path crashReporter = rootDir / L"CrashReporter.exe";
    fs::path reporterUi = rootDir / L"Data" / L"Managed" / L"CrashReporterUI.exe";
    if (!fs::exists(reporterUi))
        reporterUi = rootDir / L"Engine" / L"CrashReporterUI.exe";
    fs::path crashDir = rootDir / L"Data" / L"Logs";
    fs::path configFile = rootDir / L"config.ini";

    if (fs::exists(crashReporter))
    {
        std::wostringstream monArgs;
        monArgs << L"--target " << QuoteArg(engineTarget.wstring());
        monArgs << L" --crash-dir " << QuoteArg(crashDir.wstring());
        if (fs::exists(reporterUi))
            monArgs << L" --reporter-ui " << QuoteArg(reporterUi.wstring());
        monArgs << L" --config " << QuoteArg(configFile.wstring());
        if (!extraArgs.empty())
            monArgs << L" --args " << QuoteArg(extraArgs);

        return static_cast<int>(RunProcessAndWait(crashReporter.wstring(), monArgs.str(), rootDir.wstring(), showConsole));
    }

    return static_cast<int>(RunProcessAndWait(engineTarget.wstring(), extraArgs, rootDir.wstring(), showConsole));
}
