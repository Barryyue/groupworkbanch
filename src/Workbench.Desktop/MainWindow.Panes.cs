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
    private readonly Dictionary<string, TextBox> _paneTitleEditors = [];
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
        if (session.ProjectId is not { } projectId) return;
        var owner = _layout.WorkspaceTabs.FirstOrDefault(w => w.ProjectId == projectId && PaneLayout.SessionIds(w.Panes).Contains(session.Id));
        if (owner is null) BeginWorkspace(projectId, session.Id, session.Name);
        else if (owner.Id != _layout.SelectedWorkspaceId)
        {
            SaveWorkspaceSnapshot(); WorkspaceLayout.Select(_layout, owner, projectId);
        }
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
        // Classes keep the border brush on DynamicResource, so switching themes cannot leave stale colors.
        foreach (var (id, border) in _paneBorders)
        {
            if (id == _layout.SelectedSessionId) border.Classes.Add("active");
            else border.Classes.Remove("active");
        }
    }

    private void CloseExitedPane(string id)
    {
        WorkspaceLayout.RemoveSession(_layout, id);
        ReleaseTerminal(id);
        _workspaceKey = ""; SaveLayout();
        _ = RefreshGitStatusAsync(force: true);
    }
    /// <summary>Inline rename: the pane title becomes an editor instead of opening a dialog.</summary>
    internal void BeginPaneTitleEdit(string? sessionId)
    {
        if (sessionId is null || !_paneTitles.TryGetValue(sessionId, out var title) || !_paneTitleEditors.TryGetValue(sessionId, out var editor)) return;
        editor.Text = title.Text; title.IsVisible = false; editor.IsVisible = true;
        editor.Focus(); editor.SelectAll();
    }
    private void CancelPaneTitleEdit(string sessionId)
    {
        if (!_paneTitleEditors.TryGetValue(sessionId, out var editor)) return;
        editor.IsVisible = false;
        if (_paneTitles.TryGetValue(sessionId, out var title)) title.IsVisible = true;
    }
    internal async Task CommitPaneTitleAsync(string sessionId, TextBox editor)
    {
        if (!editor.IsVisible) return;
        editor.IsVisible = false;
        if (_paneTitles.TryGetValue(sessionId, out var title)) title.IsVisible = true;
        var name = editor.Text?.Trim();
        var session = _sessions.FirstOrDefault(s => s.Id == sessionId);
        if (string.IsNullOrWhiteSpace(name) || session is null || name == session.Name) return;
        await Guard(async () => { await _client.RenameAsync(sessionId, name); await RefreshAsync(); });
    }    private void FocusActiveTerminal()
    {
        if (_layout.SelectedSessionId is not {} id) return;
        if (_terminals.TryGetValue(id, out var terminal)) terminal.Focus();
        else if (_paneBorders.TryGetValue(id, out var border)) border.Focus();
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
            .Select(id => { var s = _sessions.First(s => s.Id == id); return $"{id}:{s.Pid}:{s.Name}:{s.State}:{s.ExitCode}:{s.RestoredFromState}"; }));
        if (_workspaceKey == key) { UpdatePaneHighlights(); return; }
        _workspaceKey = key;
        var area = C<Grid>("TerminalArea");
        var visibleIds = PaneLayout.SessionIds(_layout.Panes).ToHashSet();
        foreach (var id in _terminals.Keys.Where(id => !visibleIds.Contains(id)).ToList()) ReleaseTerminal(id);
        _paneBorders.Clear();
        _paneTitles.Clear();
        _paneTitleEditors.Clear();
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
            var pane = new Grid { RowDefinitions = new RowDefinitions("32,*,Auto") };
            var border = new Border { Child = pane, BorderThickness = new Thickness(1), Classes = { "pane-frame" } };
            if (id == _layout.SelectedSessionId) border.Classes.Add("active");
            _paneBorders[id] = border;
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(8, 1, 4, 1) };
            var title = new TextBlock { Text = session.Name, FontSize = 11, Classes = { "pane-caption" },
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            _paneTitles[id] = title;
            var editor = new TextBox { IsVisible = false, Classes = { "pane-title" }, MaxWidth = 340 };
            _paneTitleEditors[id] = editor;
            // A transparent Border is a reliable hit target; a Button template's transparent
            // content area was not, which is why clicks on the title used to do nothing.
            var titleButton = new Border
            {
                Child = title, Classes = { "pane-title-hit" }, Background = Avalonia.Media.Brushes.Transparent,
                Padding = new Thickness(2, 0), VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            ToolTip.SetTip(titleButton, "点击标题或按 F2 重命名此终端");
            titleButton.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.ClickCount != 1) return;
                e.Handled = true; BeginPaneTitleEdit(id);
            }, RoutingStrategies.Tunnel);
            editor.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; await CommitPaneTitleAsync(id, editor); }
                else if (e.Key == Key.Escape) { e.Handled = true; CancelPaneTitleEdit(id); }
            };
            editor.LostFocus += async (_, _) => await CommitPaneTitleAsync(id, editor);
            // Button and editor share the same header cell; only one is visible, so pointer
            // hit-testing always lands on the interactive control instead of an overlay Grid.
            var tool = _tools.FirstOrDefault(t => string.Equals(Path.GetFileNameWithoutExtension(t.Executable), Path.GetFileNameWithoutExtension(session.Executable), StringComparison.OrdinalIgnoreCase));
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.Background = Color.TryParse(tool?.Color ?? "#7C8CFF", out var color) ? new SolidColorBrush(color) : ResourceBrush("Accent");
            header.Children.Add(dot);
            Grid.SetColumn(titleButton, 1); header.Children.Add(titleButton);
            Grid.SetColumn(editor, 1); header.Children.Add(editor);
            var menuButton = new Button { Content = new Avalonia.Controls.Shapes.Path { Data = Avalonia.Media.Geometry.Parse("M2,6.5 H2.01 M6.5,6.5 H6.51 M11,6.5 H11.01"), Width = 13, Height = 13, Stretch = Avalonia.Media.Stretch.None, StrokeThickness = 2, StrokeLineCap = Avalonia.Media.PenLineCap.Round }, Classes = { "status-icon" } };
            ToolTip.SetTip(menuButton, "终端操作：重命名、分屏、重启、关闭");
            Grid.SetColumn(menuButton, 2); header.Children.Add(menuButton);
            pane.Children.Add(header);
            Control content = session.Pid == 0
                ? new TextBlock { Text = "历史会话\n\n后台已重启，原进程已结束。\n按 Enter 或命令面板「重启当前终端」按保存的配置重新运行。",
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ResourceBrush("Muted"), LineHeight = 26 }
                : await GetTerminalAsync(session);
            // Keep the terminal control and PTY attachment alive across layout redraws.
            if (_terminalHosts.TryGetValue(id, out var previousHost)) previousHost.Children.Remove(content);
            Grid.SetRow(content, 1); pane.Children.Add(content);
            if (content is TerminalControl) _terminalHosts[id] = pane;
            if (session.State == "exited")
            {
                var footer = new TextBlock { Text = $"[进程已退出，退出码 {session.ExitCode?.ToString() ?? "未知"}]  Enter 重启 · Esc 关闭",
                    Foreground = session.ExitCode is 0 or null ? ResourceBrush("Muted") : Brushes.IndianRed,
                    Margin = new Thickness(8, 5), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(footer, 2); pane.Children.Add(footer);
                border.Focusable = true;
                border.AddHandler(KeyDownEvent, async (_, e) =>
                {
                    if (e.KeyModifiers != KeyModifiers.None) return;
                    // The inline title editor owns Enter/Escape while it is open. Tunneling reaches this
                    // pane handler first, so without the guard Enter restarts the exited session (and
                    // Escape closes it) instead of committing or cancelling the rename.
                    if (_paneTitleEditors.TryGetValue(id, out var inlineEditor) && inlineEditor.IsVisible) return;
                    if (e.Key == Key.Enter) { e.Handled = true; await Guard(() => RestartSessionAsync(id)); }
                    else if (e.Key == Key.Escape) { e.Handled = true; await Guard(() => CloseSessionAsync(id)); }
                }, RoutingStrategies.Tunnel);
            }
            // Right-click covers the everyday pane actions, so they no longer require the palette.
            var menu = new ContextMenu();
            var renameItem = new MenuItem { Header = "重命名终端" };
            renameItem.Click += (_, _) => BeginPaneTitleEdit(id);
            var splitRight = new MenuItem { Header = "向右分屏" };
            splitRight.Click += async (_, _) => { ActivatePane(id); await Guard(() => CreateShellAsync("vertical")); };
            var splitDown = new MenuItem { Header = "向下分屏" };
            splitDown.Click += async (_, _) => { ActivatePane(id); await Guard(() => CreateShellAsync("horizontal")); };
            var restartItem = new MenuItem { Header = "重启终端" };
            restartItem.Click += async (_, _) => await Guard(() => RestartSessionAsync(id));
            var closeItem = new MenuItem { Header = "关闭终端" };
            closeItem.Click += async (_, _) => await Guard(() => CloseSessionAsync(id));
            menu.ItemsSource = new object[] { renameItem, splitRight, splitDown, new Separator(), restartItem, closeItem };
            border.ContextMenu = menu;
            menuButton.Click += (_, _) => { ActivatePane(id); menu.Open(border); };
            border.AddHandler(PointerPressedEvent, (_, _) => ActivatePane(id), RoutingStrategies.Tunnel);
            border.AddHandler(GotFocusEvent, (_, _) => ActivatePane(id), RoutingStrategies.Bubble);
            return border;
        }
        var vertical = node.Orientation == "vertical";
        var grid = new Grid();
        var firstLength = new GridLength(node.Ratio, GridUnitType.Star);
        var secondLength = new GridLength(1 - node.Ratio, GridUnitType.Star);
        if (vertical)
            grid.ColumnDefinitions = new ColumnDefinitions { new(firstLength), new(new GridLength(6)), new(secondLength) };
        else
            grid.RowDefinitions = new RowDefinitions { new(firstLength), new(new GridLength(6)), new(secondLength) };

        var first = await BuildPaneAsync(node.First!);
        var second = await BuildPaneAsync(node.Second!);
        if (vertical) Grid.SetColumn(second, 2); else Grid.SetRow(second, 2);
        grid.Children.Add(first); grid.Children.Add(second);
        var splitter = new GridSplitter { Classes = { "split-handle" },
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

    private void AdjustActiveSplit(Key direction)
    {
        if (_layout.Panes is null || _layout.SelectedSessionId is not { } active) return;
        var orientation = direction is Key.Left or Key.Right ? "vertical" : "horizontal";
        PaneNode? Find(PaneNode? node)
        {
            if (node is null || node.SessionId is not null || !PaneLayout.SessionIds(node).Contains(active)) return null;
            return Find(node.First) ?? Find(node.Second) ?? (node.Orientation == orientation ? node : null);
        }
        var split = Find(_layout.Panes);
        if (split is null) return;
        split.Ratio = Math.Clamp(split.Ratio + (direction is Key.Right or Key.Down ? 0.05 : -0.05), 0.1, 0.9);
        _workspaceKey = ""; SaveLayout(); _ = RenderWorkspaceAsync();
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
