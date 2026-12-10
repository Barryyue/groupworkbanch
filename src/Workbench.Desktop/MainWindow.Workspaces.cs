using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Workbench.Data;

namespace Workbench.Desktop;

public sealed partial class MainWindow
{
    private void BeginWorkspace(string projectId, string sessionId, string name)
    {
        SaveWorkspaceSnapshot();
        var workspace = new WorkspacePaneState { ProjectId = projectId, Name = name,
            Panes = PaneLayout.Single(sessionId), SelectedSessionId = sessionId };
        _layout.WorkspaceTabs.Add(workspace);
        WorkspaceLayout.Select(_layout, workspace, projectId);
    }

    private void RestoreRunningWorkspaces()
    {
        WorkspaceLayout.Migrate(_layout);
        foreach (var workspace in _layout.WorkspaceTabs)
        {
            var valid = _sessions.Where(s => s.ProjectId == workspace.ProjectId && s.State == "running").Select(s => s.Id).ToHashSet();
            workspace.Panes = PaneLayout.Normalize(workspace.Panes, valid);
            var ids = PaneLayout.SessionIds(workspace.Panes).ToArray();
            if (!ids.Contains(workspace.SelectedSessionId)) workspace.SelectedSessionId = ids.FirstOrDefault();
            workspace.SecondarySessionId = ids.FirstOrDefault(id => id != workspace.SelectedSessionId);
        }
        var owned = _layout.WorkspaceTabs.SelectMany(w => PaneLayout.SessionIds(w.Panes)).ToHashSet();
        foreach (var session in _sessions.Where(s => s.State == "running" && !owned.Contains(s.Id) && _projects.Any(p => p.Id == s.ProjectId)))
            _layout.WorkspaceTabs.Add(new WorkspacePaneState { ProjectId = session.ProjectId!, Name = session.Name,
                Panes = PaneLayout.Single(session.Id), SelectedSessionId = session.Id });
    }

    private async Task SelectWorkspaceAsync(WorkspacePaneState workspace)
    {
        SaveWorkspaceSnapshot();
        WorkspaceLayout.Select(_layout, workspace, workspace.ProjectId);
        SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync(); FocusActiveTerminal();
        await RefreshGitStatusAsync(force: true);
    }

    private void RenderWorkspaceTabs(StackPanel tabs)
    {
        foreach (var workspace in _layout.WorkspaceTabs.Where(w => w.ProjectId == _layout.SelectedProjectId))
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var select = new Button { Content = $"●  {workspace.Name}", Classes = { "tab-select" }, FontSize = 12 };
            select.Click += async (_, _) => await Guard(() => SelectWorkspaceAsync(workspace));
            var close = new Button { Content = "×", Classes = { "tab-close" }, FontSize = 13 };
            ToolTip.SetTip(close, $"关闭工作区「{workspace.Name}」并结束其中所有终端进程");
            close.Click += async (_, _) => await Guard(() => CloseWorkspaceAsync(workspace));
            Grid.SetColumn(close, 1); content.Children.Add(select); content.Children.Add(close);
            var tab = new Border { Classes = { "session-tab" }, CornerRadius = new CornerRadius(6, 6, 0, 0),
                BorderThickness = new Thickness(1, 1, 1, 0), Margin = new Thickness(0, 0, 3, 0), Child = content };
            if (workspace.Id == _layout.SelectedWorkspaceId) tab.Classes.Add("active");
            tabs.Children.Add(tab);
        }
    }

    private async Task CloseWorkspaceAsync(WorkspacePaneState workspace)
    {
        await _createLock.WaitAsync();
        await _refreshGate.WaitAsync();
        try
        {
            SaveWorkspaceSnapshot();
            foreach (var id in PaneLayout.SessionIds(workspace.Panes).ToArray())
            {
                if (_sessions.Any(s => s.Id == id && s.State == "running")) await _client.StopAsync(id);
                await _client.DeleteAsync(id); ReleaseTerminal(id);
                _sessions.RemoveAll(s => s.Id == id); _pendingExitedPanes.Remove(id);
            }
            _layout.WorkspaceTabs.Remove(workspace);
            if (_layout.ActiveWorkspaceIds.GetValueOrDefault(workspace.ProjectId) == workspace.Id)
                _layout.ActiveWorkspaceIds.Remove(workspace.ProjectId);
            if (_layout.SelectedWorkspaceId == workspace.Id) RestoreWorkspaceSnapshot(workspace.ProjectId);
            _workspaceKey = ""; SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync();
        }
        finally { _refreshGate.Release(); _createLock.Release(); }
    }

    private ContextMenu CreateProjectContextMenu(ProjectProfile project)
    {
        var open = new MenuItem { Header = "打开目录" };
        open.Click += (_, _) => OpenProjectDirectory(project.Directory);
        var create = new MenuItem { Header = "新建工作区" };
        create.Click += async (_, _) => await Guard(async () => { SaveWorkspaceSnapshot(); RestoreWorkspaceSnapshot(project.Id); await CreateShellAsync(); });
        var remove = new MenuItem { Header = "从列表移除目录（保留磁盘文件）" };
        remove.Click += async (_, _) => await Guard(() => RemoveProjectFromListAsync(project));
        return new ContextMenu { ItemsSource = new object[] { open, create, new Separator(), remove } };
    }

    private static void OpenProjectDirectory(string path)
    {
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
        start.ArgumentList.Add(path); Process.Start(start);
    }

    private async Task RemoveProjectFromListAsync(ProjectProfile project)
    {
        if (!await ConfirmAsync("从列表移除目录", $"将从列表移除「{project.Name}」，并结束该目录所有工作区的终端进程。磁盘目录和文件将保留，不会删除。")) return;
        foreach (var workspace in _layout.WorkspaceTabs.Where(w => w.ProjectId == project.Id).ToArray()) await CloseWorkspaceAsync(workspace);
        _store.DeleteProject(project.Id); _projects.RemoveAll(p => p.Id == project.Id);
        WorkspaceLayout.RemoveProject(_layout, project.Id);
        if (_layout.SelectedProjectId is null && _projects.FirstOrDefault() is { } next) RestoreWorkspaceSnapshot(next.Id);
        SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync(); await RefreshGitStatusAsync(force: true);
    }
}
