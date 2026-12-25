#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN

#include <windows.h>
#include <psapi.h>

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <sstream>
#include <string>
#include <vector>

namespace fs = std::filesystem;

namespace
{
    struct MonitorOptions
    {
        std::wstring targetExe;
        std::wstring targetArgs;
        std::wstring crashDir;
        std::wstring reporterUiExe;
        std::wstring logsPath;
        std::wstring configPath;
        bool headlessUi = false;
    };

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

    std::wstring GetExecutableDir()
    {
        wchar_t buf[MAX_PATH]{};
        GetModuleFileNameW(nullptr, buf, MAX_PATH);
        return fs::path(buf).parent_path().wstring();
    }

    std::string WideToUtf8(const std::wstring& w)
    {
        if (w.empty()) return {};
        int len = WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
        std::string out(len, '\0');
        WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), out.data(), len, nullptr, nullptr);
        return out;
    }

    std::string JsonEscape(const std::string& input)
    {
        std::string out;
        out.reserve(input.size() + 8);
        for (char c : input)
        {
            if (c == '"') out += "\\\"";
            else if (c == '\\') out += "\\\\";
            else if (c == '\n') out += "\\n";
            else if (c == '\r') out += "\\r";
            else out += c;
        }
        return out;
    }

    bool ParseArgs(int argc, wchar_t* argv[], MonitorOptions& opts)
    {
        for (int i = 1; i < argc; ++i)
        {
            std::wstring arg = argv[i];
            auto next = [&]() -> std::wstring {
                return (i + 1 < argc) ? std::wstring(argv[++i]) : std::wstring();
            };

            if (arg == L"--target") opts.targetExe = next();
            else if (arg == L"--args") opts.targetArgs = next();
            else if (arg == L"--crash-dir") opts.crashDir = next();
            else if (arg == L"--reporter-ui") opts.reporterUiExe = next();
            else if (arg == L"--logs") opts.logsPath = next();
            else if (arg == L"--config") opts.configPath = next();
            else if (arg == L"--headless-ui") opts.headlessUi = true;
        }

        if (opts.targetExe.empty())
            return false;

        if (opts.crashDir.empty())
            opts.crashDir = (fs::current_path() / L"CrashReports").wstring();

        if (opts.reporterUiExe.empty())
        {
            fs::path localUi = fs::path(GetExecutableDir()) / L"CrashReporterUI.exe";
            if (fs::exists(localUi))
                opts.reporterUiExe = localUi.wstring();
        }
        return true;
    }

    // Check if Windows Error Reporting (WER LocalDumps) produced an OS dump without calling MiniDumpWriteDump directly.
    std::wstring CollectWerLocalDump(const std::wstring& targetExe, DWORD processId, const std::wstring& crashDir)
    {
        wchar_t localAppData[MAX_PATH]{};
        DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", localAppData, MAX_PATH);
        if (len == 0 || len >= MAX_PATH)
            return L"";

        std::wstring exeName = fs::path(targetExe).filename().wstring();
        fs::path werDump = fs::path(localAppData) / L"CrashDumps" / (exeName + L"." + std::to_wstring(processId) + L".dmp");
        if (!fs::exists(werDump))
            return L"";

        std::error_code ec;
        fs::path dest = fs::path(crashDir) / werDump.filename();
        if (fs::copy_file(werDump, dest, fs::copy_options::overwrite_existing, ec))
            return dest.wstring();
        return L"";
    }

    std::wstring WriteMonitorDiagnostics(
        HANDLE processHandle,
        DWORD processId,
        const std::wstring& targetExe,
        const std::wstring& crashDir,
        const std::string& signalSource,
        DWORD exitCode)
    {
        std::error_code ec;
        fs::create_directories(crashDir, ec);

        PROCESS_MEMORY_COUNTERS pmc{};
        pmc.cb = sizeof(pmc);
        GetProcessMemoryInfo(processHandle, &pmc, sizeof(pmc));

        auto nowMs = std::chrono::duration_cast<std::chrono::milliseconds>(
            std::chrono::system_clock::now().time_since_epoch()).count();

        fs::path diagPath = fs::path(crashDir) / (L"crash_monitor_" + std::to_wstring(processId) + L".json");
        std::ofstream out(diagPath, std::ios::binary);
        if (!out)
            return L"";

        out << "{\n"
            << "  \"processId\": " << processId << ",\n"
            << "  \"target\": \"" << JsonEscape(WideToUtf8(targetExe)) << "\",\n"
            << "  \"signalSource\": \"" << JsonEscape(signalSource) << "\",\n"
            << "  \"exitCode\": " << static_cast<int32_t>(exitCode) << ",\n"
            << "  \"timestampUnixMs\": " << nowMs << ",\n"
            << "  \"workingSetBytes\": " << pmc.WorkingSetSize << ",\n"
            << "  \"peakWorkingSetBytes\": " << pmc.PeakWorkingSetSize << "\n"
            << "}\n";
        return diagPath.wstring();
    }

    void LaunchReporterUi(
        const MonitorOptions& opts,
        const std::wstring& dumpPath,
        const std::wstring& contextPath,
        DWORD exitCode)
    {
        if (opts.reporterUiExe.empty() || !fs::exists(opts.reporterUiExe))
            return;

        std::wostringstream cmd;
        cmd << QuoteArg(opts.reporterUiExe);
        cmd << L" --crash-dir " << QuoteArg(opts.crashDir);
        cmd << L" --target " << QuoteArg(opts.targetExe);
        cmd << L" --exit-code " << exitCode;

        if (!dumpPath.empty())
            cmd << L" --dump " << QuoteArg(dumpPath);
        if (!contextPath.empty())
            cmd << L" --context " << QuoteArg(contextPath);
        if (!opts.logsPath.empty())
            cmd << L" --logs " << QuoteArg(opts.logsPath);
        if (!opts.configPath.empty())
            cmd << L" --config " << QuoteArg(opts.configPath);
        if (opts.headlessUi)
            cmd << L" --headless-test";

        std::wstring cmdStr = cmd.str();
        std::vector<wchar_t> cmdBuf(cmdStr.begin(), cmdStr.end());
        cmdBuf.push_back(L'\0');

        STARTUPINFOW si{};
        si.cb = sizeof(si);
        PROCESS_INFORMATION pi{};

        if (CreateProcessW(
                opts.reporterUiExe.c_str(),
                cmdBuf.data(),
                nullptr,
                nullptr,
                FALSE,
                0,
                nullptr,
                nullptr,
                &si,
                &pi))
        {
            WaitForSingleObject(pi.hProcess, INFINITE);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
    }
}

int wmain(int argc, wchar_t* argv[])
{
    MonitorOptions opts;
    if (!ParseArgs(argc, argv, opts))
    {
        std::wcerr << L"Usage: CrashMonitor.exe --target <exe> [--args \"...\"] [--crash-dir <dir>] [--reporter-ui <exe>] [--logs <path>] [--config <path>] [--headless-ui]\n";
        return 2;
    }

    std::error_code ec;
    fs::create_directories(opts.crashDir, ec);

    DWORD monitorPid = GetCurrentProcessId();
    std::wstring eventName = L"VirgoCrashEvent_" + std::to_wstring(monitorPid);
    HANDLE crashEvent = CreateEventW(nullptr, TRUE, FALSE, eventName.c_str());
    if (!crashEvent)
    {
        std::wcerr << L"Failed to create crash event.\n";
        return 3;
    }

    SetEnvironmentVariableW(L"VIRGO_CRASH_EVENT", eventName.c_str());
    SetEnvironmentVariableW(L"VIRGO_CRASH_DIR", opts.crashDir.c_str());
    if (!opts.logsPath.empty()) SetEnvironmentVariableW(L"VIRGO_CRASH_LOGS", opts.logsPath.c_str());
    if (!opts.configPath.empty()) SetEnvironmentVariableW(L"VIRGO_CRASH_CONFIG", opts.configPath.c_str());

    std::wostringstream cmd;
    cmd << QuoteArg(opts.targetExe);
    if (!opts.targetArgs.empty())
        cmd << L" " << opts.targetArgs;

    std::wstring cmdStr = cmd.str();
    std::vector<wchar_t> cmdBuf(cmdStr.begin(), cmdStr.end());
    cmdBuf.push_back(L'\0');

    STARTUPINFOW si{};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};

    std::wstring workDir = fs::path(opts.targetExe).parent_path().wstring();
    BOOL started = CreateProcessW(
        opts.targetExe.c_str(),
        cmdBuf.data(),
        nullptr,
        nullptr,
        FALSE,
        0,
        nullptr,
        workDir.empty() ? nullptr : workDir.c_str(),
        &si,
        &pi);

    if (!started)
    {
        CloseHandle(crashEvent);
        std::wcerr << L"Failed to launch target process: " << opts.targetExe << L"\n";
        return 4;
    }

    HANDLE waitHandles[2] = { pi.hProcess, crashEvent };
    DWORD waitResult = WaitForMultipleObjects(2, waitHandles, FALSE, INFINITE);

    std::string signalSource = "NormalExit";
    DWORD childExitCode = 0;

    if (waitResult == WAIT_OBJECT_0 + 1)
    {
        signalSource = "ManagedCrashEvent";
        if (WaitForSingleObject(pi.hProcess, 3000) == WAIT_TIMEOUT)
            TerminateProcess(pi.hProcess, 1);
        GetExitCodeProcess(pi.hProcess, &childExitCode);
        if (childExitCode == 0) childExitCode = 1;
    }
    else
    {
        GetExitCodeProcess(pi.hProcess, &childExitCode);
        if (childExitCode != 0)
            signalSource = "AbnormalExit";
    }

    std::wstring dumpPath;
    std::wstring contextPath;
    bool isCrash = (childExitCode != 0) || (waitResult == WAIT_OBJECT_0 + 1);
    if (isCrash)
    {
        WriteMonitorDiagnostics(pi.hProcess, pi.dwProcessId, opts.targetExe, opts.crashDir, signalSource, childExitCode);
        dumpPath = CollectWerLocalDump(opts.targetExe, pi.dwProcessId, opts.crashDir);

        fs::path contextCandidate = fs::path(opts.crashDir) / (L"crash_context_" + std::to_wstring(pi.dwProcessId) + L".json");
        if (fs::exists(contextCandidate))
            contextPath = contextCandidate.wstring();
    }

    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    CloseHandle(crashEvent);

    if (isCrash)
    {
        LaunchReporterUi(opts, dumpPath, contextPath, childExitCode);
    }

    return static_cast<int>(childExitCode);
}
