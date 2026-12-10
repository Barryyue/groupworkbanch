using Avalonia.Controls;
using Workbench.Data;
using Workbench.Protocol;

namespace Workbench.Desktop;

public sealed partial class MainWindow
{
    private string? _notifiedHostVersion;
    private bool _pendingHostUpdate;

    /// <summary>Build metadata after '+' is irrelevant; only the actual version matters.</summary>
    internal static string? NormalizeVersion(string? version) =>
        version?.Split('+')[0].Trim() is { Length: > 0 } value ? value : null;

    /// <summary>Warns at most once per stale host version instead of on every refresh.</summary>
    internal static bool NeedsHostVersionNotice(string? hostVersion, string? appVersion, string? notifiedVersion) =>
        hostVersion is not null && appVersion is not null && hostVersion != appVersion && notifiedVersion != hostVersion;

    private async Task CheckHostVersionAsync()
    {
        try
        {
            var host = await _client.GetHostInfoAsync();
            var current = typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
            var hostVersion = NormalizeVersion(host.ProgramVersion);
            var appVersion = NormalizeVersion(current);
            if (!NeedsHostVersionNotice(hostVersion, appVersion, _notifiedHostVersion)) return;
            _notifiedHostVersion = hostVersion;
            var detail = $"后台 {hostVersion ?? "未知"}，界面 {appVersion ?? "未知"}";
            // The host outlives the UI on purpose (tray close keeps sessions), so an idle host left over
            // from a previous build is replaced automatically; running sessions defer it until they exit.
            if (_sessions.All(session => session.State != "running"))
            {
                Notice($"检测到上一个版本的后台（{detail}），正在切换后台并保留历史会话…");
                await RestartIdleHostAsync();
            }
            else
            {
                _pendingHostUpdate = true;
                Notice($"检测到上一个版本的后台（{detail}）。结束所有终端后会自动切换后台。");
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Host version check failed"); }
    }

    private async Task RestartIdleHostAsync()
    {
        if (_sessions.Any(s => s.State == "running")) { Notice("后台仍有运行中的终端，请先结束进程再重启后台。"); return; }
        await _refreshGate.WaitAsync();
        try
        {
            await _client.ShutdownAsync();
            await _client.EnsureHostAsync();
            _hostConnected = true;
            _notifiedHostVersion = null;
            _pendingHostUpdate = false;
            HideNotice();
        }
        finally { _refreshGate.Release(); }
        await RefreshAsync();
        await CheckHostVersionAsync();
    }

    private bool ShouldCloseExited(SessionInfo session) => session.State == "exited"
        && (session.RestoredFromState ? _settings.RestoreOnHostRestart == "never"
            : _settings.CloseOnExit == "always" || (_settings.CloseOnExit == "graceful" && session.ExitCode == 0));

    private async Task HandleRestoredSessionsAsync()
    {
        var restored = _sessions.Where(s => s.RestoredFromState && s.State == "exited" && _restorationHandled.Add(s.Id)).ToArray();
        if (restored.Length == 0) return;
        foreach (var session in restored) ReleaseTerminal(session.Id);
        _workspaceKey = "";
        if (_settings.RestoreOnHostRestart == "auto")
        {
            foreach (var session in restored)
            {
                try { await RestartSessionCoreAsync(session.Id); }
                catch (Exception ex) { ShowError(ex); }
            }
            _sessions = (await _client.ListAsync()).ToList();
        }
        else if (_settings.RestoreOnHostRestart == "ask")
            Notice($"检测到 {restored.Length} 个可恢复会话。在窗格内按 Enter，或侧栏工作区右键「全部重启此工作区」。");
    }

    private async Task RestartSessionCoreAsync(string id)
    {
        var restarted = await _client.RestartAsync(id);
        _restorationHandled.Remove(id);
        ReleaseTerminal(id);
        var index = _sessions.FindIndex(s => s.Id == id);
        if (index >= 0) _sessions[index] = restarted;
        _workspaceKey = "";
    }

    private async Task RestartSessionAsync(string id)
    {
        await _createLock.WaitAsync();
        await _refreshGate.WaitAsync();
        try
        {
            if (_sessions.Any(s => s.Id == id && s.State == "running")
                && !await ConfirmAsync("重启终端", "重启将结束当前进程，并按保存的启动配置重新运行。")) return;
            await RestartSessionCoreAsync(id);
            RenderNavigation(); await RenderWorkspaceAsync();
        }
        finally { _refreshGate.Release(); _createLock.Release(); }
    }

    private async Task RestartWorkspaceAsync(WorkspacePaneState workspace)
    {
        var ids = PaneLayout.SessionIds(workspace.Panes).ToArray();
        if (ids.Any(id => _sessions.Any(s => s.Id == id && s.State == "running"))
            && !await ConfirmAsync("全部重启此工作区", "此工作区内运行中的进程将结束，并按各自保存的启动配置重新运行。")) return;
        await _createLock.WaitAsync();
        await _refreshGate.WaitAsync();
        try
        {
            foreach (var id in ids) await RestartSessionCoreAsync(id);
            RenderNavigation(); await RenderWorkspaceAsync();
        }
        finally { _refreshGate.Release(); _createLock.Release(); }
    }

    private async Task<bool> ConfirmCloseSessionsAsync(IEnumerable<string> ids)
    {
        var selected = ids.ToHashSet();
        var count = _sessions.Count(s => selected.Contains(s.Id) && s.State == "running");
        if (!_settings.ConfirmCloseRunningSessions || count == 0) return true;
        var dialog = new FormDialog("关闭运行中的终端", 460);
        dialog.Note($"将结束 {count} 个运行中的终端进程。正在执行的任务也会结束。");
        var skip = dialog.Check("以后关闭运行中终端时不再提示", false);
        dialog.Actions(() =>
        {
            if (skip.IsChecked == true) { _settings.ConfirmCloseRunningSessions = false; _store.SaveSettings(_settings); }
            return Task.CompletedTask;
        }, "结束进程并关闭");
        return await dialog.ShowDialog<bool>(this);
    }
}
