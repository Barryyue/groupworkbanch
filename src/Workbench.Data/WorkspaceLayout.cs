namespace Workbench.Data;

/// <summary>Workspace ownership and migration, independent of the desktop and PTY lifetime.</summary>
public static class WorkspaceLayout
{
    public static void Migrate(SavedLayout layout)
    {
        foreach (var (projectId, state) in layout.Workspaces)
        {
            if (layout.WorkspaceTabs.Any(w => w.ProjectId == projectId)) continue;
            state.ProjectId = projectId;
            layout.WorkspaceTabs.Add(state);
        }
        if (layout.SelectedProjectId is { } project && !layout.WorkspaceTabs.Any(w => w.ProjectId == project)
            && (layout.Panes is not null || layout.SelectedSessionId is not null))
            layout.WorkspaceTabs.Add(new WorkspacePaneState { ProjectId = project, Panes = layout.Panes,
                SelectedSessionId = layout.SelectedSessionId, SecondarySessionId = layout.SecondarySessionId, SplitOrientation = layout.SplitOrientation });
        foreach (var workspace in layout.WorkspaceTabs)
        {
            if (workspace.Panes is null && workspace.SelectedSessionId is { } selected)
            {
                workspace.Panes = PaneLayout.Single(selected);
                if (workspace.SecondarySessionId is { } secondary && secondary != selected)
                    workspace.Panes = PaneLayout.Split(workspace.Panes, selected, secondary, workspace.SplitOrientation);
            }
            layout.ActiveWorkspaceIds.TryAdd(workspace.ProjectId, workspace.Id);
        }
        layout.SelectedWorkspaceId ??= layout.SelectedProjectId is { } id && layout.ActiveWorkspaceIds.TryGetValue(id, out var active) ? active : null;
        // Legacy snapshots are read once; retaining them could resurrect a closed workspace.
        layout.Workspaces.Clear();
    }

    public static WorkspacePaneState? Current(SavedLayout layout) => layout.WorkspaceTabs.FirstOrDefault(w => w.Id == layout.SelectedWorkspaceId && w.ProjectId == layout.SelectedProjectId);

    public static void Capture(SavedLayout layout)
    {
        if (Current(layout) is not { } workspace) return;
        workspace.Panes = layout.Panes; workspace.SelectedSessionId = layout.SelectedSessionId;
        workspace.SecondarySessionId = layout.SecondarySessionId; workspace.SplitOrientation = layout.SplitOrientation;
        layout.ActiveWorkspaceIds[workspace.ProjectId] = workspace.Id;
    }

    public static void Select(SavedLayout layout, WorkspacePaneState? workspace, string projectId)
    {
        layout.SelectedProjectId = projectId; layout.SelectedWorkspaceId = workspace?.Id;
        layout.Panes = workspace?.Panes; layout.SelectedSessionId = workspace?.SelectedSessionId;
        layout.SecondarySessionId = workspace?.SecondarySessionId; layout.SplitOrientation = workspace?.SplitOrientation ?? "vertical";
        if (workspace is not null) layout.ActiveWorkspaceIds[projectId] = workspace.Id;
    }

    public static void RemoveSession(SavedLayout layout, string id)
    {
        Capture(layout);
        foreach (var workspace in layout.WorkspaceTabs)
        {
            var ids = PaneLayout.SessionIds(workspace.Panes).Where(s => s != id).ToHashSet(StringComparer.Ordinal);
            workspace.Panes = PaneLayout.Normalize(workspace.Panes, ids);
            if (workspace.SelectedSessionId == id) workspace.SelectedSessionId = ids.FirstOrDefault();
            workspace.SecondarySessionId = PaneLayout.SessionIds(workspace.Panes).FirstOrDefault(s => s != workspace.SelectedSessionId);
        }
        var projectId = layout.SelectedProjectId;
        var current = Current(layout);
        layout.WorkspaceTabs.RemoveAll(w => w.Panes is null && w.SelectedSessionId is null);
        if (current is not null && !layout.WorkspaceTabs.Contains(current)) current = layout.WorkspaceTabs.FirstOrDefault(w => w.ProjectId == projectId);
        foreach (var key in layout.ActiveWorkspaceIds.Keys.ToArray())
            if (!layout.WorkspaceTabs.Any(w => w.Id == layout.ActiveWorkspaceIds[key])) layout.ActiveWorkspaceIds.Remove(key);
        Select(layout, current, projectId ?? "");
    }

    public static void RemoveProject(SavedLayout layout, string projectId)
    {
        layout.WorkspaceTabs.RemoveAll(w => w.ProjectId == projectId);
        layout.Workspaces.Remove(projectId); layout.ActiveWorkspaceIds.Remove(projectId);
        if (layout.SelectedProjectId == projectId) { Select(layout, null, projectId); layout.SelectedProjectId = null; }
    }
}
