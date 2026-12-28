#include <cerrno>
#include <cstring>
#include <filesystem>
#include <iostream>
#include <string>
#include <vector>

#include <unistd.h>
#include <sys/wait.h>
#include <limits.h>

namespace fs = std::filesystem;

namespace
{
    fs::path GetSelfPath()
    {
        std::error_code ec;
        fs::path self = fs::read_symlink("/proc/self/exe", ec);
        if (!ec && !self.empty()) return self;
        return fs::current_path();
    }

    bool IsExecutable(const fs::path& path)
    {
        std::error_code ec;
        if (!fs::exists(path, ec) || fs::is_directory(path, ec)) return false;
        return access(path.c_str(), X_OK) == 0;
    }

    int RunProcessAndWait(const std::vector<std::string>& argv, const fs::path& workDir, bool inheritStdio)
    {
        if (argv.empty()) return 1;

        std::vector<char*> raw;
        raw.reserve(argv.size() + 1);
        for (const auto& item : argv) raw.push_back(const_cast<char*>(item.c_str()));
        raw.push_back(nullptr);

        pid_t pid = fork();
        if (pid < 0)
        {
            std::cerr << "VirgoLauncher: fork failed: " << std::strerror(errno) << std::endl;
            return 1;
        }

        if (pid == 0)
        {
            if (!workDir.empty()) chdir(workDir.c_str());
            if (inheritStdio) execv(raw[0], raw.data());
            else
            {
                freopen("/dev/null", "w", stdout);
                freopen("/dev/null", "w", stderr);
                execv(raw[0], raw.data());
            }
            _exit(127);
        }

        int status = 0;
        if (waitpid(pid, &status, 0) < 0) return 1;
        if (WIFEXITED(status)) return WEXITSTATUS(status);
        if (WIFSIGNALED(status)) return 128 + WTERMSIG(status);
        return 1;
    }

    std::string QuoteArg(const std::string& arg)
    {
        if (arg.empty()) return "\"\"";
        if (arg.find_first_of(" \t\"") == std::string::npos) return arg;
        std::string out = "\"";
        for (char ch : arg)
        {
            if (ch == '"') out += "\\\"";
            else out += ch;
        }
        out += "\"";
        return out;
    }
}

int main(int argc, char** argv)
{
    const fs::path selfPath = GetSelfPath();
    const fs::path rootDir = selfPath.parent_path();
    const std::string exeName = selfPath.filename().string();

    const fs::path managedDir = rootDir / "Data" / "Managed";
    fs::path engineTarget = managedDir / exeName;
    if (!IsExecutable(engineTarget)) engineTarget = managedDir / (exeName + ".dll");
    if (!fs::exists(engineTarget))
    {
        fs::path byExtension = managedDir / fs::path(exeName).replace_extension(".dll");
        if (fs::exists(byExtension)) engineTarget = byExtension;
    }
    if (!fs::exists(engineTarget))
    {
        std::cerr << "VirgoLauncher: missing runtime binary under " << managedDir.string() << std::endl;
        return 2;
    }

    std::string extraArgs;
    bool showConsole = false;
    for (int i = 1; i < argc; ++i)
    {
        std::string current = argv[i];
        if (current == "--debug" || current == "--console") showConsole = true;
        if (!extraArgs.empty()) extraArgs += " ";
        extraArgs += QuoteArg(current);
    }

    std::vector<std::string> engineCmd;
    if (IsExecutable(engineTarget)) engineCmd.push_back(engineTarget.string());
    else
    {
        engineCmd.push_back("dotnet");
        engineCmd.push_back(engineTarget.string());
    }
    for (int i = 1; i < argc; ++i) engineCmd.push_back(argv[i]);

    const fs::path crashReporter = rootDir / "CrashReporter";
    const fs::path reporterUi = managedDir / "CrashReporterUI";
    const fs::path crashDir = rootDir / "Data" / "Logs";
    const fs::path configFile = rootDir / "config.ini";

    if (IsExecutable(crashReporter))
    {
        std::vector<std::string> monitorCmd { crashReporter.string(), "--target", engineTarget.string() };
        monitorCmd.push_back("--crash-dir");
        monitorCmd.push_back(crashDir.string());
        if (fs::exists(reporterUi))
        {
            monitorCmd.push_back("--reporter-ui");
            monitorCmd.push_back(reporterUi.string());
        }
        monitorCmd.push_back("--config");
        monitorCmd.push_back(configFile.string());
        if (!extraArgs.empty())
        {
            monitorCmd.push_back("--args");
            monitorCmd.push_back(extraArgs);
        }
        return RunProcessAndWait(monitorCmd, rootDir, showConsole);
    }

    return RunProcessAndWait(engineCmd, rootDir, showConsole);
}
