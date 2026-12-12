using System.Diagnostics;
using TermFold.Data;

namespace TermFold.Desktop;

/// <summary>
/// Executes an <see cref="UpdateInstallPlan"/> from the throwaway copy of the app in the update
/// directory. The real installation is only touched after the running app has exited.
/// </summary>
internal static class UpdateRunner
{
    private const int HealthCheckSeconds = 8;

    internal static async Task<bool> ApplyAsync(UpdateInstallPlan plan, IProgress<(string Step, double Value)>? progress,
        CancellationToken cancellationToken = default) => (await ApplyDetailedAsync(plan, progress, cancellationToken)).Success;

    internal static async Task<(bool Success, string? Error)> ApplyDetailedAsync(UpdateInstallPlan plan,
        IProgress<(string Step, double Value)>? progress, CancellationToken cancellationToken = default)
    {
        plan.Validate();
        void Report(string step, double value) => progress?.Report((step, value));

        Report("正在关闭当前工作台…", 0.05);
        if (plan.ParentProcessId > 0 && !await WaitForExitAsync(plan.ParentProcessId, TimeSpan.FromSeconds(90), cancellationToken))
        {
            Serilog.Log.Warning("[update] The previous instance did not exit, aborting");
            return (false, "Previous instance did not exit in time.");
        }

        var swapped = false;
        try
        {
            if (plan.Kind == "zip")
            {
                Report("正在解压更新包…", 0.15);
                PrepareStaging(plan);
                UpdateInstaller.ExtractZip(plan.PayloadPath!, plan.StagingDirectory,
                    fraction => Report("正在解压更新包…", 0.15 + fraction * 0.45), cancellationToken);
                Report("正在替换文件…", 0.65);
                await ReleaseInstallDirectoryLocksAsync(plan.InstallDirectory, cancellationToken);
                UpdateInstaller.Swap(plan.InstallDirectory, plan.StagingDirectory, plan.BackupDirectory);
                swapped = true;
            }
            else
            {
                Report("正在运行安装程序…", 0.2);
                if (!await RunInstallerAsync(plan, cancellationToken)) { Report("安装程序未完成", 0.9); return (false, "Installer exited with a non-zero code."); }
                swapped = true;
            }

            Report("正在启动新版本…", 0.8);
            if (!plan.Relaunch) { CleanupBackup(plan); return (true, null); }

            using var launched = Start(Path.Combine(plan.InstallDirectory, plan.ExecutableName), plan.InstallDirectory);
            if (launched is null) { Report("新版本启动失败", 0.9); Rollback(plan); return (false, "Failed to launch the updated executable."); }

            Report("正在确认新版本可以运行…", 0.9);
            if (await SurvivesAsync(launched, TimeSpan.FromSeconds(HealthCheckSeconds)))
            {
                Report("安装完成", 1);
                CleanupBackup(plan);
                return (true, null);
            }
            Serilog.Log.Warning("[update] The new build exited during the health check, rolling back");
            Rollback(plan);
            return (false, "Updated executable exited during startup health check.");
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "[update] Applying the update failed");
            if (swapped) Rollback(plan);
            return (false, ex.Message);
        }
    }

    private static async Task ReleaseInstallDirectoryLocksAsync(string installDirectory, CancellationToken cancellationToken)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory)) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(4))
        {
            if (!FindLockedHostProcesses(root, comparison).Any()) return;
            await Task.Delay(200, cancellationToken);
        }
        foreach (var process in FindLockedHostProcesses(root, comparison))
        {
            try { process.Kill(entireProcessTree: true); }
            catch { /* Ignore races with already exiting processes. */ }
            finally { process.Dispose(); }
        }
    }

    private static List<Process> FindLockedHostProcesses(string installPrefix, StringComparison comparison)
    {
        var matches = new List<Process>();
        foreach (var name in new[] { "TermFold.SessionHost", "Workbench.SessionHost", "termfold" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    if (process.Id != Environment.ProcessId && process.MainModule?.FileName is { } exe
                        && Path.GetFullPath(exe).StartsWith(installPrefix, comparison))
                    {
                        matches.Add(process);
                        continue;
                    }
                }
                catch { /* Access denied or exited while inspecting. */ }
                process.Dispose();
            }
        }
        return matches;
    }

    private static void PrepareStaging(UpdateInstallPlan plan)
    {
        if (Directory.Exists(plan.StagingDirectory)) Directory.Delete(plan.StagingDirectory, true);
        Directory.CreateDirectory(plan.StagingDirectory);
    }

    private static async Task<bool> WaitForExitAsync(int processId, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsRunning(processId)) return true;
            await Task.Delay(150, cancellationToken);
        }
        return !IsRunning(processId);
    }

    private static bool IsRunning(int processId)
    {
        try { using var process = Process.GetProcessById(processId); return !process.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    private static async Task<bool> RunInstallerAsync(UpdateInstallPlan plan, CancellationToken cancellationToken)
    {
        // Only Windows ships a silent installer. Linux and macOS packages (.deb, .dmg) are handed to
        // the desktop's package handler, which installs them with the user's own privileges.
        if (!OperatingSystem.IsWindows())
        {
            using var opened = Process.Start(new ProcessStartInfo(plan.InstallerPath!) { UseShellExecute = true });
            return opened is not null;
        }
        // Silent install keeps the flow inside our own window; the app is relaunched by the runner.
        var arguments = string.IsNullOrWhiteSpace(plan.InstallerArguments)
            ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CLOSEAPPLICATIONS"
            : plan.InstallerArguments;
        var start = new ProcessStartInfo(plan.InstallerPath!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)) start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
        if (process is null) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { return false; }
        return process.ExitCode == 0;
    }

    private static Process? Start(string executable, string workingDirectory)
    {
        if (!File.Exists(executable)) return null;
        return Process.Start(new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory, UseShellExecute = true
        });
    }

    private static async Task<bool> SurvivesAsync(Process process, TimeSpan window)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < window)
        {
            await Task.Delay(250);
            try { if (process.HasExited) return false; }
            catch (InvalidOperationException) { return false; }
        }
        return true;
    }

    /// <summary>Puts the previous build back and starts it, so the user is never left without a UI.</summary>
    private static void Rollback(UpdateInstallPlan plan)
    {
        try
        {
            UpdateInstaller.Rollback(plan.InstallDirectory, plan.BackupDirectory);
            Start(Path.Combine(plan.InstallDirectory, plan.ExecutableName), plan.InstallDirectory);
        }
        catch (Exception ex) { Serilog.Log.Error(ex, "[update] Rolling back failed"); }
    }

    private static void CleanupBackup(UpdateInstallPlan plan)
    {
        try { if (Directory.Exists(plan.BackupDirectory)) Directory.Delete(plan.BackupDirectory, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "[update] Deleting the backup build failed; it is cleaned on the next start");
        }
    }
}
