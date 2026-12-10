using Avalonia.Controls;
using Avalonia.Interactivity;
using Workbench.Data;

namespace Workbench.Desktop;

public sealed partial class MainWindow
{
    private readonly GitService _git = new();
    private readonly SemaphoreSlim _gitRefreshGate = new(1, 1);
    private string? _gitStatusDirectory;
    private DateTimeOffset _gitLastRefresh;
    private GitStatusResult? _gitStatus;
    private string? _gitStatusError;

    private async Task RefreshGitStatusAsync(bool force = false)
    {
        if (_quitting) return;
        string? requestedProjectId = null;
        string? requestedDirectory = null;
        await _gitRefreshGate.WaitAsync();
        try
        {
            if (_quitting) return;
            var project = Project;
            var directory = ResolveGitStatusDirectory();
            requestedProjectId = project?.Id;
            requestedDirectory = directory;
            if (project is null || directory is null)
            {
                _gitStatusDirectory = null;
                _gitStatus = null;
                _gitStatusError = null;
                RenderGitStatus();
                return;
            }
            if (!force && PathEquals(directory, _gitStatusDirectory) && DateTimeOffset.UtcNow - _gitLastRefresh < TimeSpan.FromSeconds(15)) return;
            if (!PathEquals(directory, _gitStatusDirectory))
            {
                _gitStatusDirectory = directory;
                _gitStatus = null;
                _gitStatusError = null;
                RenderGitStatus();
            }

            var result = await _git.GetStatusAsync(directory);
            if (Project?.Id != project.Id || !PathEquals(directory, ResolveGitStatusDirectory())) return;
            _gitStatusDirectory = directory;
            _gitLastRefresh = DateTimeOffset.UtcNow;
            _gitStatus = result;
            _gitStatusError = result.Error;
            RenderGitStatus();
        }
        catch (Exception ex)
        {
            var currentDirectory = ResolveGitStatusDirectory();
            if (requestedProjectId is not null && Project?.Id == requestedProjectId && requestedDirectory is not null &&
                currentDirectory is not null && PathEquals(currentDirectory, requestedDirectory))
            {
                _gitStatusDirectory = requestedDirectory;
                _gitLastRefresh = DateTimeOffset.UtcNow;
                _gitStatus = null;
                _gitStatusError = ex.Message;
                RenderGitStatus();
            }
        }
        finally { _gitRefreshGate.Release(); }
    }

    private string? ResolveGitStatusDirectory()
    {
        var project = Project;
        if (project is null) return null;
        var session = Session;
        var activePaneIds = PaneLayout.SessionIds(_layout.Panes);
        return session is not null && session.ProjectId == project.Id && activePaneIds.Contains(session.Id, StringComparer.Ordinal)
            ? session.WorkingDirectory
            : project.Directory;
    }

    private static bool PathEquals(string left, string? right)
    {
        if (right is null) return false;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
    }

    private void RenderGitStatus()
    {
        if (this.FindControl<Button>("GitStatusButton") is not { } button ||
            this.FindControl<TextBlock>("GitStatusLabel") is not { } label) return;

        if (Project is null)
        {
            label.Text = "⑂ 选择项目";
            ToolTip.SetTip(button, "选择项目后显示 Git 分支和工作区状态。");
            C<TextBlock>("GitText").Text = "请先选择一个项目。";
            return;
        }
        if (_gitStatus is not { Succeeded: true } status)
        {
            label.Text = _gitStatusError is null ? "⑂ 正在读取 Git…" : "⑂ Git 不可用";
            var directory = _gitStatusDirectory ?? ResolveGitStatusDirectory();
            ToolTip.SetTip(button, _gitStatusError is null
                ? $"正在读取当前终端目录的 Git 状态：{directory}"
                : $"Git 状态读取失败：{_gitStatusError}\n目录：{directory}\n点击重试并查看详情。");
            C<TextBlock>("GitText").Text = _gitStatusError is null
                ? $"正在读取 Git 状态…\n目录：{directory}"
                : $"{_gitStatusError}\n目录：{directory}";
            return;
        }

        var branch = status.IsDetached ? "detached HEAD" : status.Branch ?? "未知分支";
        var changes = status.Entries.Count == 0 ? "✓ 干净" : $"{status.Entries.Count} 项变更";
        var tracking = status.Ahead > 0 || status.Behind > 0
            ? $"  ↑{status.Ahead} ↓{status.Behind}"
            : "";
        label.Text = $"⑂ {branch}  ·  {changes}{tracking}";
        var detail = $"分支：{branch}\n工作区：{changes}\n目录：{_gitStatusDirectory}" +
            (status.Ahead > 0 || status.Behind > 0 ? $"\n远端：领先 {status.Ahead} · 落后 {status.Behind}" : "") +
            (status.Entries.Count == 0 ? "" : "\n" + string.Join('\n', status.Entries.Take(80).Select(entry =>
                $"{entry.IndexStatus}{entry.WorkTreeStatus} {entry.Path}" + (entry.OriginalPath is null ? "" : $" ← {entry.OriginalPath}")))) +
            (status.Truncated ? "\n状态输出已截断。" : "");
        ToolTip.SetTip(button, detail + "\n点击打开 Git 工作区详情并刷新。");
        C<TextBlock>("GitText").Text = detail;
    }

    private async void GitStatusClick(object? sender, RoutedEventArgs e)
    {
        C<Border>("Inspector").IsVisible = true;
        await RefreshGitStatusAsync(force: true);
    }
}
