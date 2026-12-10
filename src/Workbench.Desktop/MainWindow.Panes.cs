using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Iciclecreek.Terminal;
using Workbench.Data;
using Workbench.Protocol;

namespace Workbench.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, Border> _paneBorders = [];
    private readonly Dictionary<string, Grid> _terminalHosts = [];
    private readonly Dictionary<string, TextBlock> _paneTitles = [];
    private readonly SemaphoreSlim _createLock = new(1, 1);
    private string _workspaceKey = "";
    private readonly SemaphoreSlim _renderLock = new(1, 1);

    private void NormalizePanes()
    {
        var valid = _sessions.Where(s => s.ProjectId == _layout.SelectedProjectId).Select(s => s.Id).ToHashSet();
        // Older layouts stored a primary and an optional secondary terminal.
        if (_layout.Panes is null && _layout.SelectedSessionId is {} selected && valid.Contains(selected))
        {
            _layout.Panes = PaneLayout.Single(selected);
            if (_layout.SecondarySessionId is {} secondary && secondary != selected && valid.Contains(secondary))
                _layout.Panes = PaneLayout.Split(_layout.Panes, selected, secondary, _layout.SplitOrientation);
        }
        _layout.Panes = PaneLayout.Normalize(_layout.Panes, valid);
        var visible = PaneLayout.SessionIds(_layout.Panes).ToList();
        if (!visible.Contains(_layout.SelectedSessionId!)) _layout.SelectedSessionId = visible.FirstOrDefault();
        _layout.SecondarySessionId = visible.FirstOrDefault(id => id != _layout.SelectedSessionId);
    }

    private async Task SelectSessionAsync(SessionInfo session)
    {
        if (session.ProjectId != _layout.SelectedProjectId || !PaneLayout.SessionIds(_layout.Panes).Contains(session.Id))
        {
            _layout.Panes = PaneLayout.Single(session.Id);
            _layout.SecondarySessionId = null;
        }
        _layout.SelectedProjectId = session.ProjectId;
        _layout.SelectedSessionId = session.Id;
        SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync(); FocusActiveTerminal();
        await RefreshGitStatusAsync(force: true);
    }

    private void ActivatePane(string id)
    {
        if (_layout.SelectedSessionId == id) return;
        _layout.SelectedSessionId = id;
        SaveLayout(); RenderNavigation(); UpdatePaneHighlights();
        _ = RefreshGitStatusAsync(force: true);
    }

    private void UpdatePaneHighlights()
    {
        foreach (var (id, border) in _paneBorders)
            border.BorderBrush = ResourceBrush(id == _layout.SelectedSessionId ? "Accent" : "Line");
    }

    private void CloseExitedPane(string id)
    {
        var existing = PaneLayout.SessionIds(_layout.Panes).ToHashSet(StringComparer.Ordinal);
        if (!existing.Contains(id) && _layout.SelectedSessionId != id) return;
        var selectedWasClosed = _layout.SelectedSessionId == id;
        existing.Remove(id);
        _layout.Panes = PaneLayout.Normalize(_layout.Panes, existing);
        var visible = PaneLayout.SessionIds(_layout.Panes).ToList();
        if (selectedWasClosed || _layout.SelectedSessionId is not { } selected || !visible.Contains(selected))
            _layout.SelectedSessionId = visible.FirstOrDefault();
        if (visible.Count == 0 && selectedWasClosed)
        {
            var next = _sessions.FirstOrDefault(s => s.ProjectId == _layout.SelectedProjectId && s.State == "running" && s.Id != id);
            if (next is not null)
            {
                _layout.Panes = PaneLayout.Single(next.Id);
                _layout.SelectedSessionId = next.Id;
                visible.Add(next.Id);
            }
        }
        _layout.SecondarySessionId = visible.FirstOrDefault(sessionId => sessionId != _layout.SelectedSessionId);
        _workspaceKey = "";
        SaveLayout();
        _ = RefreshGitStatusAsync(force: true);
    }

    private void FocusActiveTerminal()
    {
        if (_layout.SelectedSessionId is {} id && _terminals.TryGetValue(id, out var terminal)) terminal.Focus();
    }

    private async Task RenderWorkspaceAsync()
    {
        await _renderLock.WaitAsync();
        try { await RenderWorkspaceCoreAsync(); }
        catch { _workspaceKey = ""; throw; }
        finally { _renderLock.Release(); }
    }

    private async Task RenderWorkspaceCoreAsync()
    {
        NormalizePanes();
        C<StackPanel>("Welcome").IsVisible = _layout.Panes is null;
        var key = JsonSerializer.Serialize(_layout.Panes, DesktopJsonContext.Instance.PaneNode) + "|" + string.Join('|', PaneLayout.SessionIds(_layout.Panes)
            .Select(id => $"{id}:{_sessions.First(s => s.Id == id).Pid}"));
        if (_workspaceKey == key) { UpdatePaneHighlights(); return; }
        _workspaceKey = key;
        var area = C<Grid>("TerminalArea");
        var visibleIds = PaneLayout.SessionIds(_layout.Panes).ToHashSet();
        foreach (var id in _terminals.Keys.Where(id => !visibleIds.Contains(id)).ToList()) ReleaseTerminal(id);
        _paneBorders.Clear();
        _paneTitles.Clear();
        area.Children.Clear(); area.ColumnDefinitions = new ColumnDefinitions("*"); area.RowDefinitions = new RowDefinitions("*");
        if (_layout.Panes is null) return;
        area.Children.Add(await BuildPaneAsync(_layout.Panes));
        UpdatePaneHighlights();
        Dispatcher.UIThread.Post(FocusActiveTerminal, DispatcherPriority.Loaded);
    }

    private async Task<Control> BuildPaneAsync(PaneNode node)
    {
        if (node.SessionId is {} id)
        {
            var session = _sessions.First(s => s.Id == id);
            var pane = new Grid { RowDefinitions = new RowDefinitions("32,*") };
            var border = new Border { Child = pane, BorderThickness = new Thickness(1) };
            _paneBorders[id] = border;
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 1, 5, 1) };
            var title = new TextBlock { Text = session.Name, FontSize = 11, Foreground = ResourceBrush("Muted"),
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            _paneTitles[id] = title;
            var rename = new AtomUI.Desktop.Controls.Button { Content = "✎", Padding = new Thickness(7, 2), FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(rename, "设置此终端标题");
            rename.Click += async (_, _) => await Guard(() => RenameSessionAsync(id));
            header.Children.Add(title); Grid.SetColumn(rename, 1); header.Children.Add(rename);
            pane.Children.Add(header);
            Control content = session.Pid == 0
                ? new TextBlock { Text = "历史会话\n\n后台已重启，原进程已结束。\n点击上方「重启」按保存的启动配置运行。",
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ResourceBrush("Muted"), LineHeight = 26 }
                : await GetTerminalAsync(session);
            // Keep the terminal control and PTY attachment alive across layout redraws.
            if (_terminalHosts.TryGetValue(id, out var previousHost)) previousHost.Children.Remove(content);
            Grid.SetRow(content, 1); pane.Children.Add(content);
            if (content is TerminalControl) _terminalHosts[id] = pane;
            border.AddHandler(PointerPressedEvent, (_, _) => ActivatePane(id), RoutingStrategies.Tunnel);
            content.AddHandler(PointerPressedEvent, (_, _) => ActivatePane(id), RoutingStrategies.Tunnel);
            border.AddHandler(GotFocusEvent, (_, _) => ActivatePane(id), RoutingStrategies.Bubble);
            return border;
        }
        var vertical = node.Orientation == "vertical";
        var grid = new Grid();
        var firstLength = new GridLength(node.Ratio, GridUnitType.Star);
        var secondLength = new GridLength(1 - node.Ratio, GridUnitType.Star);
        if (vertical)
            grid.ColumnDefinitions = new ColumnDefinitions { new(firstLength), new(new GridLength(5)), new(secondLength) };
        else
            grid.RowDefinitions = new RowDefinitions { new(firstLength), new(new GridLength(5)), new(secondLength) };
        var first = await BuildPaneAsync(node.First!);
        var second = await BuildPaneAsync(node.Second!);
        if (vertical) Grid.SetColumn(second, 2); else Grid.SetRow(second, 2);
        grid.Children.Add(first); grid.Children.Add(second);
        var splitter = new GridSplitter { Background = ResourceBrush("Line"),
            ResizeDirection = vertical ? GridResizeDirection.Columns : GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        if (vertical) Grid.SetColumn(splitter, 1); else Grid.SetRow(splitter, 1);
        // GridSplitter handles pointer events itself; observe release after its drag handler.
        splitter.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            var a = vertical ? grid.ColumnDefinitions[0].ActualWidth : grid.RowDefinitions[0].ActualHeight;
            var b = vertical ? grid.ColumnDefinitions[2].ActualWidth : grid.RowDefinitions[2].ActualHeight;
            if (a + b > 0) { node.Ratio = Math.Clamp(a / (a + b), 0.1, 0.9); SaveLayout(); }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        grid.Children.Add(splitter);
        return grid;
    }

    private async Task SinglePaneAsync()
    {
        _layout.Panes = Session is {} session ? PaneLayout.Single(session.Id) : null;
        _layout.SecondarySessionId = null;
        SaveLayout(); await RenderWorkspaceAsync();
    }

    private void MovePaneFocus(Key direction)
    {
        if (_layout.SelectedSessionId is not {} id || !_paneBorders.TryGetValue(id, out var current)) return;
        Point Center(Border b) => b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), this) ?? default;
        var origin = Center(current);
        var target = _paneBorders.Where(p => p.Key != id).Select(p => (p.Key, Center: Center(p.Value)))
            .Where(p => direction switch
            {
                Key.Left => p.Center.X < origin.X - 1, Key.Right => p.Center.X > origin.X + 1,
                Key.Up => p.Center.Y < origin.Y - 1, _ => p.Center.Y > origin.Y + 1
            })
            .OrderBy(p => Math.Pow(p.Center.X - origin.X, 2) + Math.Pow(p.Center.Y - origin.Y, 2)).FirstOrDefault();
        if (target.Key is not null) { ActivatePane(target.Key); FocusActiveTerminal(); }
    }
}
