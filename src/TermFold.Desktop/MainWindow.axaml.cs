using System.Diagnostics;
using Avalonia;
using AtomUI;
using AtomUI.Theme;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Iciclecreek.Terminal;
using Serilog;
using TermFold.Data;
using TermFold.Protocol;
using TermFold.Sessions;
using AButton = AtomUI.Desktop.Controls.Button;

namespace TermFold.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly TermFoldStore _store = new(Program.DataDirectory);
    private readonly SessionClient _client = new(Program.CreateSessionClientOptions());
    private List<ProjectProfile> _projects = [];
    private List<ToolProfile> _tools = [];
    private List<SessionInfo> _sessions = [];
    private AppSettings _settings = new();
    private SavedLayout _layout = new();
    private readonly Dictionary<string, TerminalControl> _terminals = [];
    private readonly Dictionary<string, Porta.Pty.IPtyConnection> _connections = [];
    private readonly HashSet<string> _attachedTerminals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reportedConnectionErrors = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _gitTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly HashSet<string> _pendingExitedPanes = [];
    private readonly HashSet<string> _collapsedProjectIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedWorkspaceIds = new(StringComparer.Ordinal);
    private CancellationTokenSource? _noticeDismissal;
    private string _backdropSignature = "";
    private AppThemePalette? _palette;
    private readonly DispatcherTimer _settingsSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _atomUiThemeTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private (bool Dark, AppThemePalette Palette)? _pendingAtomUiTheme;
    private bool _settingsSavePending;
    /// <summary>Most recently used panes, newest first, for Windows Terminal's ctrl+alt+left.</summary>
    private readonly List<string> _paneMru = [];
    private bool _opacityApplyScheduled;
    private string _surfaceHintMaterial = "";
    private Dictionary<string, (Key Key, KeyModifiers Modifiers)> _shortcuts = ShortcutMap.Resolve(null);
    private bool _quitting, _hostConnected;
    private DateTimeOffset _lastHostRetry;
    private readonly HashSet<string> _restorationHandled = [];
    private TrayIcon? _tray;
    private ProjectProfile? Project => _projects.FirstOrDefault(p => p.Id == _layout.SelectedProjectId);
    private SessionInfo? Session => _sessions.FirstOrDefault(s => s.Id == _layout.SelectedSessionId);
    private T C<T>(string name) where T : Control => this.FindControl<T>(name)!;

    public MainWindow()
    {

        // Request transparency before the native window exists, led by the material the user picked.
        // Program starts the WinUI compositor on Windows, so AcrylicBlur/Mica are available.
        TransparencyLevelHint = TransparencyHintFor(Program.StartupBackdropMaterial);
        TransparencyBackgroundFallback = Brushes.Black;
        Background = Brushes.Transparent;
        AvaloniaXamlLoader.Load(this);

        Opened += async (_, _) =>
        {
            Log.Information("Boot: window shown at {Ms}ms", Program.BootWatch.ElapsedMilliseconds);
            await InitializeAsync();
        };
        Closing += OnClosing;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        // Windows Terminal parity: Ctrl+Shift+wheel steps the background opacity, Ctrl+wheel zooms.
        AddHandler(PointerWheelChangedEvent, OnPointerWheel, RoutingStrategies.Tunnel);
        // DWM can drop the accent policy after a state change, and Avalonia publishes the material it
        // actually managed to create asynchronously. Both paths re-evaluate the backdrop, so the Win32
        // accent never stays layered on top of a material the compositor already drew itself.
        PropertyChanged += (_, args) =>
        {
            if (args.Property == WindowStateProperty || args.Property == ActualTransparencyLevelProperty)
                Avalonia.Threading.Dispatcher.UIThread.Post(ApplyWindowsBackdrop, Avalonia.Threading.DispatcherPriority.Background);
        };
        _settingsSaveTimer.Tick += (_, _) => FlushPendingSettings();
        _atomUiThemeTimer.Tick += (_, _) =>
        {
            _atomUiThemeTimer.Stop();
            if (_pendingAtomUiTheme is not { } pending) return;
            _pendingAtomUiTheme = null;
            _ = ApplyAtomUiThemeAsync(pending.Dark, pending.Palette);
        };
        _timer.Tick += async (_, _) => { try { await RefreshAsync(); } catch (Exception ex) { Log.Error(ex, "refresh tick failed"); } };
        _gitTimer.Tick += async (_, _) => { try { await RefreshGitStatusAsync(); } catch (Exception ex) { Log.Error(ex, "git tick failed"); } };
        InitializeUpdates();
    }
    private async Task InitializeAsync()
    {
        try
        {
            // The host handshake is I/O bound: start it before the theme work so the ~300 ms spawn overlaps
            // with settings, palette and the first frame instead of sitting behind them.
            var hostHandshake = _client.EnsureHostAsync();
            _projects = _store.LoadProjects().ToList(); _tools = _store.LoadTools().ToList();
            _settings = _store.LoadSettings(); _layout = _store.LoadLayout(); RefreshShortcuts(); ApplySidebarState();
            await ApplyThemeAsync(deferAtomUiTheme: true);

            if (_projects.Count == 0)
            {
                var project = new ProjectProfile { Id = Guid.NewGuid().ToString("N"), Name = Path.GetFileName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), Directory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
                _store.SaveProject(project); _projects.Add(project); _layout.SelectedProjectId = project.Id;
            }
            if (Project is null) { _layout.SelectedProjectId = _projects[0].Id; }
            SetupTray();
            _timer.Start();
            _gitTimer.Start();
            _ = RefreshGitStatusAsync(force: true);
            await hostHandshake;
            _hostConnected = true;

            if (!Program.VerifyMode)
            {
                _sessions = (await _client.ListAsync()).ToList();
                RestoreRunningWorkspaces();
                RestoreWorkspaceSnapshot(_layout.SelectedProjectId!);
                if (WorkspaceLayout.Current(_layout) is null) await CreateShellAsync();
            }
            await RefreshAsync(skipGit: true);
            Log.Information("Boot: ready (host + first refresh) at {Ms}ms", Program.BootWatch.ElapsedMilliseconds);
            // Git status spawns processes; it decorates the status bar and must not delay the first frame.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RefreshGitStatusAsync(force: true), Avalonia.Threading.DispatcherPriority.Background);
            if(Program.VerifyMode) { await RunVerificationAsync(); }
            else await CheckHostVersionAsync();
            await CheckForUpdatesAsync();
        }
        catch(Exception ex)
        {
            C<TextBlock>("HostStatus").Text = "● 后台连接中断";
            ShowError(ex); RenderNavigation();
        }
    }
    private async Task RefreshAsync(bool skipGit = false)
    {
        if (_quitting) { return; }
        var updateHostWhenIdle = false;
        await _refreshGate.WaitAsync();
        try
        {
            if (_quitting) { return; }
            if (!_hostConnected)
            {
                if (DateTimeOffset.UtcNow - _lastHostRetry < TimeSpan.FromSeconds(10)) return;
                _lastHostRetry = DateTimeOffset.UtcNow;
                await _client.EnsureHostAsync();
            }
            var previous = _sessions.ToDictionary(s => s.Id);
            _sessions = (await _client.ListAsync()).ToList();
            _hostConnected = true;
            await HandleRestoredSessionsAsync();
            updateHostWhenIdle = _pendingHostUpdate && _sessions.All(session => session.State != "running");
            var current = _sessions.ToDictionary(s => s.Id);
            var exitedIds = current.Values.Where(ShouldCloseExited).Select(s => s.Id).ToArray();
            foreach (var id in exitedIds)
            {
                CloseExitedPane(id);
                // One failed delete (for example a session that restarted concurrently) must not
                // abort the whole refresh and be reported as a host disconnection.
                try
                {
                    await _client.DeleteAsync(id);
                    _sessions.RemoveAll(session => session.Id == id);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "delete exited session {SessionId} failed", id);
                    _pendingExitedPanes.Add(id);
                }
            }
            _pendingExitedPanes.Clear();
            var changed = previous.Count != _sessions.Count || _sessions.Any(s => !previous.TryGetValue(s.Id, out var old)
                || old.Name != s.Name || old.State != s.State || old.Pid != s.Pid || old.ExitCode != s.ExitCode
                || old.WorkingDirectory != s.WorkingDirectory || old.RestoredFromState != s.RestoredFromState);
            if (changed || _workspaceKey.Length == 0)
            {
                RestoreRunningWorkspaces();
                RenderNavigation();
                await RenderWorkspaceAsync();
            }
            foreach (var (id, connection) in _connections)
            {
                if (connection is TermFold.Sessions.PipePtyConnection { ConnectionError: { } error }
                    && _reportedConnectionErrors.Add(id))
                    Notice($"终端输出连接已中断：{error.Message}。可关闭后重新打开窗格以读取现有回放，或重启会话。", true);
            }
            if (!skipGit) await RefreshGitStatusAsync();
            C<TextBlock>("HostStatus").Text = $"● LOCAL HOST · {_sessions.Count(s => s.State == "running")} 个运行中";
        }
        catch(Exception ex)
        {
            _hostConnected = false;
            C<TextBlock>("HostStatus").Text = "● 后台连接中断 · 正在重试";
            Log.Warning(ex, "Refresh failed");
        }
        finally { _refreshGate.Release(); }
        if (updateHostWhenIdle)
        {
            try { await RestartIdleHostAsync(); }
            catch (Exception ex) { Log.Warning(ex, "deferred host update failed"); Notice("后台切换失败：" + ex.Message, true); }
        }
    }
    private void RenderNavigation()
    {
        UpdateTitleDisplay();
        var list = C<StackPanel>("ProjectList"); list.Children.Clear();
        var filter = (C<TextBox>("ProjectFilter").Text ?? "").Trim();
        var visibleProjectCount = 0;
        foreach (var p in _projects.OrderByDescending(p => p.IsFavorite))
        {
            var children = _sessions.Where(s => s.ProjectId == p.Id).ToList();
            var childrenById = children.ToDictionary(c => c.Id, StringComparer.Ordinal);
            var projectMatches = p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
            var matchingSessions = children.Where(s => s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!projectMatches && matchingSessions.Count == 0) continue;
            visibleProjectCount++;

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*"), Margin = new Thickness(0, 0, 0, 2) };
            var collapsed = _collapsedProjectIds.Contains(p.Id);
            var toggle = new Avalonia.Controls.Button { Content = collapsed ? "▸" : "▾", Classes = { "nav" }, Padding = new Thickness(4, 7), HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(toggle, collapsed ? "展开项目" : "折叠项目");
            toggle.Click += (_, _) => ToggleProjectCollapsed(p.Id);
            var row = new Avalonia.Controls.Button { Content = $"{(p.IsFavorite ? "★  " : "")}{p.Name}", Classes = { "nav" } };
            Grid.SetColumn(row, 1);
            if (p.Id == _layout.SelectedProjectId) row.Classes.Add("active");
            ToolTip.SetTip(row, p.Directory);
            row.Click += async (_, _) =>
            {
                SaveWorkspaceSnapshot();
                _layout.SelectedProjectId = p.Id;
                _collapsedProjectIds.Remove(p.Id);
                RestoreWorkspaceSnapshot(p.Id);
                SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync();
                await RefreshGitStatusAsync();
            };
            row.ContextMenu = CreateProjectContextMenu(p);
            header.Children.Add(toggle); header.Children.Add(row); list.Children.Add(header);

            IEnumerable<SessionInfo> visibleChildren = string.IsNullOrEmpty(filter) && collapsed
                ? Enumerable.Empty<SessionInfo>()
                : projectMatches ? children : matchingSessions;
            if (!string.IsNullOrEmpty(filter) || !collapsed)
            {
                var ownedIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var workspace in _layout.WorkspaceTabs.Where(w => w.ProjectId == p.Id))
                {
                    var paneIds = PaneLayout.SessionIds(workspace.Panes).Where(id => children.Any(c => c.Id == id)).ToList();
                    foreach (var id in paneIds) ownedIds.Add(id);
                    var matchingIds = projectMatches ? paneIds
                        : paneIds.Where(id => childrenById[id].Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
                    var workspaceMatches = projectMatches || workspace.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
                    if (!workspaceMatches && matchingIds.Count == 0) continue;

                    var workspaceLabel = new TextBlock
                    {
                        Text = $"▣  {workspace.Name}", TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    var paneCount = new TextBlock
                    {
                        Text = paneIds.Count == 1 ? "终端" : $"{paneIds.Count} 终端", Classes = { "muted" },
                        FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0)
                    };
                    var workspaceRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                    workspaceRow.Children.Add(workspaceLabel); Grid.SetColumn(paneCount, 1); workspaceRow.Children.Add(paneCount);
                    var workspaceButton = new Avalonia.Controls.Button
                    {
                        Content = workspaceRow, Classes = { "nav" }, FontSize = 12.5, Padding = new Thickness(6, 6)
                    };
                    if (workspace.Id == _layout.SelectedWorkspaceId) workspaceButton.Classes.Add("active");
                    var collapsedWorkspace = _collapsedWorkspaceIds.Contains(workspace.Id);
                    ToolTip.SetTip(workspaceButton, $"{p.Name} · 工作区「{workspace.Name}」\n右键可重命名、全部重启或关闭此工作区");
                    // The collapse chevron only appears with terminal rows, and sits at the trailing edge so
                    // the workspace name keeps the same left alignment as every other row.
                    var workspaceLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(14, 0, 0, 0) };
                    workspaceLine.Children.Add(workspaceButton);
                    if (_settings.ShowSidebarTerminals)
                    {
                        var expander = new Avalonia.Controls.Button
                        {
                            Content = collapsedWorkspace ? "▸" : "▾", Classes = { "nav", "workspace-toggle" }, Width = 22, Height = 28,
                            Padding = new Thickness(0), FontSize = 9, Background = Avalonia.Media.Brushes.Transparent,
                            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                        };
                        ToolTip.SetTip(expander, collapsedWorkspace ? "展开此工作区的终端" : "收起此工作区的终端");
                        expander.Click += (_, _) =>
                        {
                            if (!_collapsedWorkspaceIds.Add(workspace.Id)) _collapsedWorkspaceIds.Remove(workspace.Id);
                            RenderNavigation();
                        };
                        Grid.SetColumn(expander, 1); workspaceLine.Children.Add(expander);
                    }
                    workspaceButton.Click += async (_, _) => await SelectWorkspaceAsync(workspace);
                    var restart = new MenuItem { Header = "全部重启此工作区" };
                    restart.Click += async (_, _) => await Guard(() => RestartWorkspaceAsync(workspace));
                    var renameWorkspace = new MenuItem { Header = "重命名此工作区…" };
                    renameWorkspace.Click += async (_, _) => await Guard(() => RenameWorkspaceAsync(workspace));
                    var moveUp = new MenuItem { Header = "上移工作区" };
                    moveUp.Click += (_, _) => MoveWorkspace(workspace, -1);
                    var moveDown = new MenuItem { Header = "下移工作区" };
                    moveDown.Click += (_, _) => MoveWorkspace(workspace, 1);
                    var closeWorkspace = new MenuItem { Header = "关闭此工作区" };
                    closeWorkspace.Click += async (_, _) => await Guard(() => CloseWorkspaceAsync(workspace));
                    workspaceButton.ContextMenu = new ContextMenu { ItemsSource = new object[] { renameWorkspace, moveUp, moveDown, new Separator(), restart, closeWorkspace } };
                    list.Children.Add(workspaceLine);

                    foreach (var id in _settings.ShowSidebarTerminals && !collapsedWorkspace ? matchingIds : [])
                    {
                        var session = childrenById[id];
                        var sessionText = new TextBlock { Text = $"{(session.State == "running" ? "●" : "○")}  {session.Name}", TextTrimming = TextTrimming.CharacterEllipsis };
                        var sessionButton = new Avalonia.Controls.Button { Content = sessionText, Margin = new Thickness(44, 0, 0, 0), Classes = { "nav" }, FontSize = 11.5, Padding = new Thickness(6, 5) };
                        if (session.Id == _layout.SelectedSessionId) sessionButton.Classes.Add("active");
                        ToolTip.SetTip(sessionButton, $"{session.Executable}\n{session.WorkingDirectory}\n{session.State}");
                        sessionButton.Click += async (_, _) => await SelectSessionAsync(session);
                        sessionButton.AddHandler(PointerPressedEvent, (_, e) =>
                        {
                            if (e.ClickCount != 2) return;
                            e.Handled = true; ActivatePane(session.Id); BeginPaneTitleEdit(session.Id);
                        }, RoutingStrategies.Tunnel);
                        list.Children.Add(sessionButton);
                    }
                }
                foreach (var session in visibleChildren.Where(s => !ownedIds.Contains(s.Id)))
                {
                    var text = new TextBlock { Text = $"{(session.State == "running" ? "●" : "○")}  {session.Name}", TextTrimming = TextTrimming.CharacterEllipsis };
                    var button = new Avalonia.Controls.Button { Content = text, Margin = new Thickness(17,0,0,0), Classes = { "nav" }, FontSize = 12 };
                    if (session.Id == _layout.SelectedSessionId) button.Classes.Add("active");
                    ToolTip.SetTip(button, $"{session.Executable}\n{session.WorkingDirectory}\n{session.State}");
                    button.Click += async (_, _) => await SelectSessionAsync(session);
                    list.Children.Add(button);
                }
            }
        }
        C<StackPanel>("ProjectEmptyState").IsVisible = visibleProjectCount == 0;
        C<TextBlock>("ProjectEmptyText").Text = filter.Length == 0 ? "还没有项目，添加一个目录开始工作。" : "没有匹配的项目或会话。";
        C<Button>("ClearProjectFilterButton").IsVisible = filter.Length > 0;
        C<Button>("AddFirstProjectButton").IsVisible = filter.Length == 0;


        var statusText = C<TextBlock>("StatusText");
        var oscSuffix = Session is { OscTitle: { Length: > 0 } reported } && reported != Session?.Name ? $"  ·  {reported}" : "";
        statusText.Text = Session is {} active ? $"{active.WorkingDirectory}  ·  {active.Name}{oscSuffix}  ·  {(active.State == "running" ? $"PID {active.Pid}" : $"退出码 {active.ExitCode}")}" : Project?.Directory ?? "添加项目以开始";
        ToolTip.SetTip(statusText, statusText.Text);
        C<TextBlock>("SessionDetails").Text = Session is {} info ? $"名称  {info.Name}\n程序  {info.Executable}\n参数  {System.Text.Json.JsonSerializer.Serialize(info.Arguments, DesktopJsonContext.Instance.IReadOnlyListString)}\n目录  {info.WorkingDirectory}\n进程  {info.Pid}\n状态  {info.State}\n尺寸  {info.Columns} × {info.Rows}\n创建  {info.CreatedAt.LocalDateTime:g}" : "选择一个会话，查看实际进程与启动信息。";
    }
    private void ToggleProjectCollapsed(string projectId)
    {
        if (!_collapsedProjectIds.Add(projectId)) _collapsedProjectIds.Remove(projectId);
        RenderNavigation();
    }
    private async Task<TerminalControl> GetTerminalAsync(SessionInfo session)
    {
        if (_terminals.TryGetValue(session.Id, out var existing)) { return existing; }
        var term = new TerminalControl { FontFamily = new FontFamily(_settings.FontFamily), FontSize = _settings.FontSize,
            Background = TerminalBackgroundBrush(), Foreground = ResourceBrush("Ink"), ShortcutMode = Iciclecreek.Terminal.ShortcutMode.Terminal,
            CursorBlink = _settings.CursorBlink,
            Margin = new Thickness(5), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };

        term.ProcessExited += (_, _) =>
        {

            Dispatcher.UIThread.Post(async () =>
            {
                _pendingExitedPanes.Add(session.Id);
                await RefreshAsync();
            });
        };
        term.UrlClicked += (_, e) => { /* Links stay explicit through terminal context interactions. */ };
        _terminals[session.Id] = term;
        try
        {
            var connection = await _client.AttachAsync(session.Id);
            _connections[session.Id] = connection;
            // Terminal controls are reused across re-renders; attach the pipe exactly once.
            if (_attachedTerminals.Add(session.Id)) term.AttachedToVisualTree += (_, _) => term.AttachConnection(connection);
        }
        catch { _terminals.Remove(session.Id); throw; }
        return term;
    }
    private IBrush ResourceBrush(string key) => (IBrush)Application.Current!.Resources[key]!;
    /// <summary>
    /// The single opacity that drives every surface: title bar, sidebar, status bar, splitters, panes and
    /// the terminals. It used to reach the terminal only, which left one translucent rectangle in the
    /// middle of an opaque window.
    /// </summary>
    private double SurfaceOpacity => double.IsFinite(_settings.TerminalBackgroundOpacity)
        ? Math.Clamp(_settings.TerminalBackgroundOpacity, 0, 100) / 100d : 1d;
    /// <summary>"off" keeps the opaque look, so a stale opacity value cannot leave half-transparent panels.</summary>
    private bool MaterialActive => _settings.BackdropMaterial != "off";
    private double SurfaceAlpha => MaterialActive ? SurfaceOpacity : 1d;
    /// <summary>True when the desktop has to be visible through the window.</summary>
    private bool Translucent => MaterialActive && SurfaceAlpha < 0.995;
    private AppThemePalette Palette => _palette ??= AppThemeCatalog.Resolve(_settings.ColorTheme, _settings.Theme != "light");
    private static SolidColorBrush Tinted(string hex, double alpha)
    {
        var color = Color.Parse(hex);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B));
    }
    private IBrush TerminalBackgroundBrush()
    {
        var value = _settings.TerminalBackground;
        // "theme" used to return the opaque Canvas brush, so the opacity slider did nothing in the default mode.
        var color = string.IsNullOrWhiteSpace(value) || value.Equals("theme", StringComparison.OrdinalIgnoreCase)
            || !System.Text.RegularExpressions.Regex.IsMatch(value, @"^#[0-9A-Fa-f]{6}$")
                ? Color.Parse(Palette.Canvas)
                : Color.Parse(value);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(SurfaceAlpha * 255), color.R, color.G, color.B));
    }
    private void SaveWorkspaceSnapshot() => WorkspaceLayout.Capture(_layout);
    private void RestoreWorkspaceSnapshot(string projectId)
    {
        var active = _layout.ActiveWorkspaceIds.GetValueOrDefault(projectId);
        var workspace = _layout.WorkspaceTabs.FirstOrDefault(w => w.ProjectId == projectId && w.Id == active)
            ?? _layout.WorkspaceTabs.FirstOrDefault(w => w.ProjectId == projectId);
        WorkspaceLayout.Select(_layout, workspace, projectId);
    }
    private void SaveLayout() { SaveWorkspaceSnapshot(); _store.SaveLayout(_layout); }
    private void Notice(string message, bool error = false)
    {
        C<TextBlock>("NoticeText").Text = message; C<TextBlock>("NoticeText").Foreground = error ? Brushes.IndianRed : ResourceBrush("Ink");
        C<Avalonia.Controls.Button>("NoticeActionButton").IsVisible = false;
        C<Border>("NoticeBorder").IsVisible = true;
        // Success messages clear themselves; errors stay until dismissed.
        _noticeDismissal?.Cancel();
        if (error) return;
        var cancellation = new CancellationTokenSource();
        _noticeDismissal = cancellation;
        _ = Task.Delay(TimeSpan.FromSeconds(6), cancellation.Token).ContinueWith(task =>
        {
            if (task.IsCanceled) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!cancellation.IsCancellationRequested) C<Border>("NoticeBorder").IsVisible = false;
            });
        }, TaskScheduler.Default);
    }
    /// <summary>Notice with one optional action button, e.g. restarting a stale idle host.</summary>
    private void Notice(string message, string actionLabel, Func<Task> action, bool error = false)
    {
        Notice(message, error);
        var button = C<Avalonia.Controls.Button>("NoticeActionButton");
        button.Content = actionLabel; button.IsVisible = true;
        button.Click -= NoticeActionClick;
        button.Tag = action;
        button.Click += NoticeActionClick;
    }
    private async void NoticeActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Avalonia.Controls.Button { Tag: Func<Task> action }) return;
        await Guard(async () => { C<Border>("NoticeBorder").IsVisible = false; await action(); });
    }
    internal void HideNotice()
    {
        _noticeDismissal?.Cancel();
        C<Border>("NoticeBorder").IsVisible = false;
    }
    private void BeginWorkspaceTitleEdit()
    {
        if (WorkspaceLayout.Current(_layout) is not { } workspace) return;
        var editor = C<TextBox>("WorkspaceTitleEdit");
        editor.Text = workspace.Name;
        editor.Focus(); editor.SelectAll();
    }
    private async void WorkspaceTitleEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await CommitWorkspaceTitleEditAsync(); }
        else if (e.Key == Key.Escape) { e.Handled = true; CancelWorkspaceTitleEdit(); }
    }
    private async void WorkspaceTitleEditLostFocus(object? sender, RoutedEventArgs e) => await CommitWorkspaceTitleEditAsync();
    private void CancelWorkspaceTitleEdit()
    {
        if (WorkspaceLayout.Current(_layout) is { } workspace) C<TextBox>("WorkspaceTitleEdit").Text = workspace.Name;
        FocusActiveTerminal();
    }
    private async Task CommitWorkspaceTitleEditAsync()
    {
        var editor = C<TextBox>("WorkspaceTitleEdit");
        var name = editor.Text?.Trim();
        if (WorkspaceLayout.Current(_layout) is not { } workspace) return;
        if (string.IsNullOrWhiteSpace(name) || name == workspace.Name)
        {
            editor.Text = workspace.Name;
            return;
        }
        await Guard(() => ApplyWorkspaceRenameAsync(workspace, name));
    }    private void UpdateTitleDisplay()
    {
        var workspaceName = WorkspaceLayout.Current(_layout)?.Name;
        // The title identifies the folder on disk, not the editable project profile name.
        var folderName = Project is { } project ? FolderName(project) : null;
        if (this.FindControl<TextBlock>("ProjectTitle") is { } projectTitle) projectTitle.Text = folderName ?? "项目工作台";
        if (this.FindControl<TextBox>("WorkspaceTitleEdit") is { } workspaceEditor && !workspaceEditor.IsFocused)
            workspaceEditor.Text = workspaceName ?? "工作区";
        Title = folderName is not null && workspaceName is not null ? $"{folderName} / {workspaceName} — TermFold"
            : folderName is not null ? $"{folderName} — TermFold" : "TermFold";
    }
    private static string FolderName(ProjectProfile project)
    {
        var trimmed = project.Directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? project.Name : name;
    }
    internal static string MaximizeGlyph(bool maximized) => maximized
        ? "M4,0.5 H9.5 V6 H4 Z M0.5,4 H6 V9.5 H0.5 Z"
        : "M0.5,0.5 H9.5 V9.5 H0.5 Z";
    private void TitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        for (var control = e.Source as Control; control is not null && control != sender; control = control.Parent as Control)
            if (control is Button or TextBox) return;
        if (e.ClickCount == 2) ToggleMaximizeWindow(); else BeginMoveDrag(e);
    }
    private void MinimizeWindowClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void ToggleMaximizeWindowClick(object? sender, RoutedEventArgs e) => ToggleMaximizeWindow();
    private void ToggleMaximizeWindow() { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; UpdateTitleDisplay(); }
    private void CloseWindowClick(object? sender, RoutedEventArgs e) => Close();
    private void ShowError(Exception ex) { Log.Error(ex,"Operation failed"); Notice(ex.Message,true); }
    private async Task Guard(Func<Task> action) { try { await action(); } catch(Exception ex) { ShowError(ex); } }
    private void FilterChanged(object? sender, TextChangedEventArgs e) => RenderNavigation();
    private void ClearProjectFilterClick(object? sender, RoutedEventArgs e)
    {
        C<TextBox>("ProjectFilter").Text = "";
        C<TextBox>("ProjectFilter").Focus();
    }
    private async void AddProjectClick(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择项目目录", AllowMultiple = false });
        if (folders.Count == 0) { return; }
        var path = folders[0].TryGetLocalPath() ?? throw new InvalidOperationException("请选择本地目录。");
        var existing = _projects.FirstOrDefault(p => string.Equals(p.Directory,path,StringComparison.OrdinalIgnoreCase));
        var project = existing ?? new ProjectProfile { Id = Guid.NewGuid().ToString("N"), Name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)), Directory = path };
        if(existing is null) { _store.SaveProject(project); _projects.Add(project); }
        SaveWorkspaceSnapshot(); RestoreWorkspaceSnapshot(project.Id); SaveLayout();
        RenderNavigation(); await RenderWorkspaceAsync();
        await RefreshGitStatusAsync();
    });

    private async Task NewSessionAsync() => await CreateShellAsync();
    private async Task NewWorkspaceAsync() => await CreateShellAsync(newWorkspace: true);
    private async void NewWorkspaceClick(object? sender, RoutedEventArgs e) => await Guard(() => CreateShellAsync(newWorkspace: true));
    /// <summary>
    /// Creates a terminal. Inside an existing workspace the terminal becomes another pane of that
    /// workspace unless <paramref name="newWorkspace"/> is set, so a new terminal never silently
    /// adds a second workspace node for the same directory.
    /// </summary>
    private async Task CreateShellAsync(string? splitOrientation = null, bool newWorkspace = false)
    {
        await _createLock.WaitAsync();
        try
        {
            if(Project is not {} project) { Notice("请先添加或选择项目。"); return; }
            NormalizePanes();
            var activeId = _layout.SelectedSessionId;
            var panes = _layout.Panes;
            SaveWorkspaceSnapshot();
            var owningWorkspace = WorkspaceLayout.Current(_layout);
            var orientation = splitOrientation ?? (newWorkspace || owningWorkspace?.Panes is null ? null : "vertical");
            // Validate before starting a process so a rejected split leaves no orphan session.
            if(orientation is not null && activeId is not null)
                PaneLayout.Split(System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize(panes, DesktopJsonContext.Instance.PaneNode), DesktopJsonContext.Instance.PaneNode), activeId, "new-pane", orientation);
            var windows = OperatingSystem.IsWindows();
            var shellName = windows ? (_settings.DefaultShell == "cmd" ? "cmd" : "powershell") : (_settings.DefaultShell == "sh" ? "sh" : "bash");
            var preset = _tools.FirstOrDefault(t => t.Id == shellName) ?? new ToolProfile {
                Id = shellName, Name = shellName, Executable = shellName == "powershell" ? "pwsh.exe" : shellName,
                Arguments = shellName == "powershell" ? ["-NoLogo"] : [] };
            var launch = EnvironmentResolver.ResolveLaunch(_settings, preset, project);
            var executable = new DiagnosticsService().ResolveExecutable(launch.Executable, launch.WorkingDirectory, launch.Environment).FullPath ?? launch.Executable;
            if (shellName == "powershell" && !File.Exists(executable))
                executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            var arguments = launch.Arguments.ToList();
            if (Program.VerifyMode && shellName == "powershell" && !arguments.Contains("-NoProfile")) arguments.Add("-NoProfile");
            var displayName = preset.Name;
            // Persist and stream only explicit overrides: the inherited process environment can contain
            // tokens and proxies and must not land in the host state file or every list response.
            var overrides = EnvironmentResolver.Resolve(_settings, preset, project, includeProcessEnvironment: false);
            var session = await _client.CreateAsync(new LaunchSpec { Name = displayName, ProjectId = project.Id,
                Executable = executable, Arguments = arguments, WorkingDirectory = launch.WorkingDirectory, Environment = overrides });
            if(orientation is not null && activeId is not null)
            {
                SaveWorkspaceSnapshot();
                WorkspaceLayout.Select(_layout, owningWorkspace, project.Id);
                _layout.Panes = PaneLayout.Split(panes, activeId, session.Id, orientation);
                _layout.SplitOrientation = orientation;
            }
            else BeginWorkspace(project.Id, session.Id, displayName);
            _layout.SelectedProjectId = project.Id; _layout.SelectedSessionId = session.Id;
            _sessions = (await _client.ListAsync()).ToList(); NormalizePanes();
            // Normalization may repair a stale imported selection; for a newly created pane,
            // explicitly leave focus on the session just launched.
            if (_sessions.Any(s => s.Id == session.Id) && PaneLayout.SessionIds(_layout.Panes).Contains(session.Id))
                _layout.SelectedSessionId = session.Id;
            SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync(); FocusActiveTerminal();
            await RefreshGitStatusAsync(force: true);
        }
        finally { _createLock.Release(); }
    }
    /// <summary>
    /// Windows Terminal's duplicateTab, adapted to panes: a new pane of the current workspace that repeats
    /// the focused pane's executable, arguments, directory and explicit environment overrides.
    /// </summary>
    private async Task DuplicateSessionAsync()
    {
        if (Session is not { } source || Project is not { } project) return;
        await _createLock.WaitAsync();
        try
        {
            NormalizePanes();
            var activeId = source.Id;
            var panes = _layout.Panes;
            SaveWorkspaceSnapshot();
            var owningWorkspace = WorkspaceLayout.Current(_layout);
            var clone = await _client.CreateAsync(new LaunchSpec
            {
                Name = source.Name, ProjectId = source.ProjectId, Executable = source.Executable,
                Arguments = source.Launch.Arguments.ToList(), WorkingDirectory = source.WorkingDirectory,
                Environment = new Dictionary<string, string>(source.Launch.Environment)
            });
            // Always attach the clone: a split inside the current workspace, or a new workspace when the
            // layout had none, so the shortcut can never leave an orphan session behind.
            if (owningWorkspace is null) BeginWorkspace(project.Id, clone.Id, clone.Name);
            else
            {
                WorkspaceLayout.Select(_layout, owningWorkspace, project.Id);
                _layout.Panes = PaneLayout.Split(panes, activeId, clone.Id, "vertical");
                _layout.SplitOrientation = "vertical";
            }
            _layout.SelectedProjectId = project.Id; _layout.SelectedSessionId = clone.Id;
            _sessions = (await _client.ListAsync()).ToList(); NormalizePanes();
            Log.Information("Duplicated pane {Source} as {Clone} in {Directory}", source.Id, clone.Id, clone.WorkingDirectory);
            SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync();
            // A focus event from the pane that was focused before the re-render can write the selection back;
            // re-assert the clone once the new layout exists, then move focus into it.
            _layout.SelectedSessionId = clone.Id; SaveLayout(); UpdatePaneHighlights(); FocusActiveTerminal();
            await RefreshGitStatusAsync(force: true);
        }
        finally { _createLock.Release(); }
    }
    private async void NewToolClick(object? sender, RoutedEventArgs e) => await Guard(NewToolSessionAsync);
    private async Task NewToolSessionAsync()
    {
        if(Project is not {} project) { Notice("请先添加项目目录。"); return; }
        var dialog = new FormDialog("新建工具会话");
        var tool = dialog.Select("工具", _tools.Select(t => t.Name));
        var name = dialog.Text("会话名称", "终端");
        var executable = dialog.Text("程序", _tools.FirstOrDefault()?.Executable);
        var arguments = dialog.Text("参数 · JSON 数组", "[]", "[\"--flag\", \"含空格的参数\"]");
        var cwd = dialog.Text("工作目录", project.Directory);
        var env = dialog.Text("会话环境变量覆盖", "", "KEY=VALUE，每行一项", true);

        void SetTool() { if(tool.SelectedIndex < 0) { return; } var preset = _tools[tool.SelectedIndex]; name.Text = preset.Name; executable.Text = preset.Executable; arguments.Text = System.Text.Json.JsonSerializer.Serialize(preset.Arguments, DesktopJsonContext.Instance.ListString); }
        tool.SelectionChanged += (_, _) => SetTool(); SetTool();
        dialog.Note("仅运行本机已安装的工具。配置按 全局 → 工具 → 项目 → 会话 合并。参数不会经过 Shell 二次解释。");
        dialog.Actions(async () =>
        {
            if(string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(executable.Text)) { throw new ArgumentException("请填写会话名称和程序。"); }
            if (!Directory.Exists(cwd.Text)) { throw new DirectoryNotFoundException("工作目录不存在。"); }
            var preset = tool.SelectedIndex >= 0 ? _tools[tool.SelectedIndex] : null;
            var environment = EnvironmentResolver.Resolve(_settings,preset,project,new ProjectLaunchPlan { Environment = FormDialog.ParseEnvironment(env.Text) }, includeProcessEnvironment: false);
            var session = await _client.CreateAsync(new LaunchSpec { Name = name.Text!.Trim(), ProjectId = project.Id,
                Executable = executable.Text!.Trim(), Arguments = FormDialog.ParseArguments(arguments.Text), WorkingDirectory = cwd.Text!, Environment = environment });
            AttachSessionToWorkspace(project.Id, session.Id, name.Text!.Trim()); SaveLayout();
        }, "启动会话");
        if(await dialog.ShowDialog<bool>(this)) { _workspaceKey = ""; await RefreshAsync(); }
    }
    private async void VerticalSplitClick(object? s, RoutedEventArgs e) => await Guard(() => CreateShellAsync("vertical"));
    private async void HorizontalSplitClick(object? s, RoutedEventArgs e) => await Guard(() => CreateShellAsync("horizontal"));
    private async void SingleClick(object? sender,RoutedEventArgs e) => await Guard(SinglePaneAsync);
    private Task RenameSelectedSessionAsync()
    {
        if (Session is not { } selected) return Task.CompletedTask;
        // Prefer the inline pane editor; the dialog is only a fallback when no pane is rendered.
        if (_paneTitles.ContainsKey(selected.Id))
        {
            ActivatePane(selected.Id);
            BeginPaneTitleEdit(selected.Id);
            return Task.CompletedTask;
        }
        return RenameSessionAsync(selected.Id);
    }
    private async Task RenameSessionAsync(string sessionId)
    {
        var session = _sessions.FirstOrDefault(s => s.Id == sessionId);
        if(session is null) return;
        var d = new FormDialog("设置终端标题", 420);
        var name = d.Text("标题", session.Name, "显示在终端窗格、会话标签和窗口标题栏");
        d.Actions(async () =>
        {
            if(string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("标题不能为空。");
            await _client.RenameAsync(session.Id, name.Text.Trim());
        }, "保存标题");
        if(await d.ShowDialog<bool>(this)) { _workspaceKey = ""; await RefreshAsync(); }
    }
    private async Task CloseSessionAsync(string sessionId)
    {
        if (!await ConfirmCloseSessionsAsync([sessionId])) return;
        await _refreshGate.WaitAsync();
        try
        {
            var session = _sessions.FirstOrDefault(item => item.Id == sessionId);
            if (session?.State == "running") await _client.StopAsync(sessionId);
            // Remove host history and local navigation state as one serialized close operation;
            // a timer refresh or PTY exit callback must not repaint the node between those steps.
            await _client.DeleteAsync(sessionId);
            CloseExitedPane(sessionId);
            _sessions.RemoveAll(item => item.Id == sessionId);
            _pendingExitedPanes.Remove(sessionId);
            RenderNavigation();
            await RenderWorkspaceAsync();
            C<TextBlock>("HostStatus").Text = $"● LOCAL HOST · {_sessions.Count(item => item.State == "running")} 个运行中";
        }
        finally { _refreshGate.Release(); }
    }
    private void ReleaseTerminal(string id)
    {
        if(_terminalHosts.Remove(id, out var host) && _terminals.TryGetValue(id, out var attached)) host.Children.Remove(attached);
        _attachedTerminals.Remove(id);
        if(_terminals.Remove(id,out var terminal)) terminal.DetachConnection();
        _reportedConnectionErrors.Remove(id);
        if(_connections.Remove(id,out var connection)) connection.Dispose();
    }
    private async Task<bool> ConfirmAsync(string title,string text)
    { var d = new FormDialog(title,430); d.Note(text); d.Actions(() => Task.CompletedTask,"确认"); return await d.ShowDialog<bool>(this); }
    private void InspectorClick(object? s,RoutedEventArgs e) => C<Border>("Inspector").IsVisible = !C<Border>("Inspector").IsVisible;
    private void DismissClick(object? s,RoutedEventArgs e) => C<Border>("NoticeBorder").IsVisible = false;
    private async void RevealClick(object? s, RoutedEventArgs e) => await Guard(OpenWorkspaceFolderAsync);
    private string? ResolveWorkspaceDirectory()
    {
        var sessionDirectory = Session?.WorkingDirectory;
        if (!string.IsNullOrWhiteSpace(sessionDirectory) && Directory.Exists(sessionDirectory)) return sessionDirectory;
        var projectDirectory = Project?.Directory;
        return !string.IsNullOrWhiteSpace(projectDirectory) && Directory.Exists(projectDirectory) ? projectDirectory : null;
    }
    private Task OpenWorkspaceFolderAsync()
    {
        var path = ResolveWorkspaceDirectory();
        if (path is null) { Notice("当前工作目录不存在，请先选择项目或会话。", true); return Task.CompletedTask; }
        var (launcher, useShell) = OperatingSystem.IsWindows() ? ("explorer.exe", true) : OperatingSystem.IsMacOS() ? ("open", false) : ("xdg-open", false);
        var start = new ProcessStartInfo(launcher) { UseShellExecute = useShell };
        if (!useShell) start.ArgumentList.Add(path); else start.Arguments = $"\"{path}\"";
        Process.Start(start);
        return Task.CompletedTask;
    }
    private async void SearchClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        if(Session is not {} session || !_terminals.TryGetValue(session.Id,out var terminal)) { return; }
        var d = new FormDialog("搜索终端记录",440); var input = d.Text("查找文字");
        d.Actions(async () => { var count = await terminal.FindInBufferAsync(input.Text ?? ""); Notice($"找到 {count} 处匹配；高亮保留在当前终端。"); },"查找");
        await d.ShowDialog<bool>(this);
    });
    private async void ThemeClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        var updated = System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize(_settings, DesktopJsonContext.Instance.AppSettings), DesktopJsonContext.Instance.AppSettings)!;
        updated.Theme = updated.Theme == "dark" ? "light" : "dark";
        _store.SaveSettings(updated); _settings = updated; RefreshShortcuts(); await ApplyThemeAsync();
    });
    /// <summary>
    /// Derives every palette brush from the shared alpha, so the title bar, sidebar, splitters, status bar
    /// and panes become translucent together with the terminal instead of only the terminal area. Dialogs
    /// keep an opaque shell or their border and shadow would float on a see-through card. The live opacity
    /// shortcuts call this instead of the theme path, which must not re-run the AtomUI theme manager.
    /// </summary>
    private void ApplySurfaceAppearance()
    {
        var palette = Palette;
        var alpha = SurfaceAlpha;
        var translucent = Translucent;
        // The chrome keeps a little more body than the terminal: without it a fully translucent window reads
        // as one flat haze with no hierarchy between title bar, sidebar and the terminal it surrounds. The
        // curve is zero at 0% and 100%, so the ends stay uniform.
        var chrome = alpha >= 0.995 ? 1d : Math.Clamp(alpha + (1 - alpha) * alpha * 0.35, 0, 1);
        var resources = Application.Current!.Resources;
        resources["Canvas"] = Tinted(palette.Canvas, chrome);
        resources["Surface"] = Tinted(palette.Surface, chrome);
        resources["Raised"] = Tinted(palette.Raised, chrome);
        // Hairlines carry pane borders and splitters, so they keep most of their weight on any wallpaper.
        resources["Line"] = Tinted(palette.Line, Math.Max(chrome, 0.55));
        resources["Ink"] = Tinted(palette.Ink, 1);
        resources["Muted"] = Tinted(palette.Muted, 1);
        resources["Accent"] = Tinted(palette.Accent, 1);
        resources["DialogSurface"] = Tinted(palette.Surface, 1);
        // The pane frame carries the terminal tint. It used to be fully clear, which left the 5 px gap around
        // the terminal and the whole pane header sitting on the bare desktop - the title became unreadable.
        // The terminal control then paints a clear background, so the pane keeps exactly one tint layer.
        resources["TerminalSurface"] = translucent ? TerminalBackgroundBrush() : Tinted(palette.Surface, 1);

        TransparencyBackgroundFallback = Tinted(palette.Canvas, 1);
        Background = translucent ? Brushes.Transparent : resources["Canvas"] as IBrush;
        // The hint is process-lifetime independent under the WinUI compositor, but re-setting it on every
        // opacity tick would rebuild the material; only a material change needs it.
        if (_surfaceHintMaterial != _settings.BackdropMaterial)
        {
            _surfaceHintMaterial = _settings.BackdropMaterial;
            TransparencyLevelHint = TransparencyHintFor(_settings.BackdropMaterial);
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(ApplyWindowsBackdrop, Avalonia.Threading.DispatcherPriority.Background);

        foreach (var terminal in _terminals.Values)
        {
            // Only what depends on the opacity: re-assigning the font made every wheel notch relayout the
            // whole terminal buffer. While translucent the pane frame under the terminal already carries the
            // tint, so the terminal itself stays clear instead of stacking a second layer.
            terminal.Background = translucent ? Brushes.Transparent : TerminalBackgroundBrush();
            terminal.Foreground = ResourceBrush("Ink");
            terminal.CursorBlink = _settings.CursorBlink;
        }
        UpdatePaneHighlights();
    }

    /// <summary>
    /// Applies the palette (cheap, drives everything the user sees) and, unless the caller defers it, the
    /// AtomUI control theme catalog. Building that catalog costs a few hundred milliseconds, so start-up
    /// paints first and rebuilds it once the window is up.
    /// </summary>
    private async Task ApplyThemeAsync(bool deferAtomUiTheme = false)
    {
        var dark = _settings.Theme != "light";
        var palette = AppThemeCatalog.Resolve(_settings.ColorTheme, dark);
        _palette = palette;
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        ApplySurfaceAppearance();

        if (deferAtomUiTheme)
        {
            // Not a dispatcher post: even a Background post can run before the first frame and block it for
            // the few hundred milliseconds the catalog rebuild needs. One short timer guarantees the window is
            // already on screen.
            _pendingAtomUiTheme = (dark, palette);
            _atomUiThemeTimer.Stop();
            _atomUiThemeTimer.Start();
            return;
        }
        _pendingAtomUiTheme = null;
        _atomUiThemeTimer.Stop();
        await ApplyAtomUiThemeAsync(dark, palette);
    }

    private static async Task ApplyAtomUiThemeAsync(bool dark, AppThemePalette palette)
    {
        try
        {
            var manager = Application.Current!.GetThemeManager();
            if (manager is null) return;
            var selection = ThemeSelection.Of("AntDesign")
                .WithoutTheme()
                .WithAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light)
                .WithSeed("ColorPrimary", palette.Accent);
            await manager.ApplyAsync(selection);
        }
        catch (Exception ex) { Log.Warning(ex, "Theme update failed"); }
    }
    private void SetupTray()
    {
        var menu = new NativeMenu();
        var open = new NativeMenuItem("打开 TermFold");
        open.Click += (_,_) => { Show(); WindowState = WindowState.Normal; Activate(); SetPolling(true); };
        var newWorkspace = new NativeMenuItem("新建工作区");
        newWorkspace.Click += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(async () => { Show(); Activate(); SetPolling(true); await Guard(NewWorkspaceAsync); });
        var restartHost = new NativeMenuItem("重启后台");
        restartHost.Click += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(async () => { Show(); Activate(); SetPolling(true); await Guard(RestartIdleHostAsync); });
        var settingsItem = new NativeMenuItem("设置");
        settingsItem.Click += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { Show(); Activate(); SetPolling(true); SettingsClick(this, new RoutedEventArgs()); });
        var checkUpdates = new NativeMenuItem("检查更新");
        checkUpdates.Click += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(async () => { Show(); Activate(); SetPolling(true); await CheckForUpdatesAsync(false); });
        var installUpdate = new NativeMenuItem("安装已下载的更新");
        installUpdate.Click += (_,_) => Avalonia.Threading.Dispatcher.UIThread.Post(async () => { Show(); Activate(); SetPolling(true); await OfferInstallAsync(); });
        var quit = new NativeMenuItem("退出界面（后台会话继续）");
        quit.Click += (_,_) => Quit();
        menu.Items.Add(open); menu.Items.Add(newWorkspace); menu.Items.Add(restartHost); menu.Items.Add(settingsItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(checkUpdates); menu.Items.Add(installUpdate);
        menu.Items.Add(new NativeMenuItemSeparator()); menu.Items.Add(quit);
        _tray = new TrayIcon { ToolTipText = "TermFold · 终端工作台", Menu = menu };
        var iconPath = Path.Combine(AppContext.BaseDirectory,"Assets","app.ico"); if(File.Exists(iconPath)) { _tray.Icon = new WindowIcon(iconPath); Icon = new WindowIcon(iconPath); }
        _tray.Clicked += (_,_) => { Show(); Activate(); SetPolling(true); }; TrayIcon.SetIcons(Application.Current!,new TrayIcons{_tray});
    }
    private void OnClosing(object? s,WindowClosingEventArgs e)
    {
        if(!_quitting && _settings.CloseToTray && _tray?.Icon is not null)
        {
            e.Cancel = true; Hide();
            // The download window is owned, so it has to be hidden explicitly; the transfer continues.
            _downloadWindow?.Hide();
            SetPolling(false); return;
        }
        _quitting = true; _timer.Stop(); _gitTimer.Stop(); FlushPendingSettings(); SaveLayout();
        // An owned window keeps the application alive; it must not outlive the main window.
        _downloadWindow?.Close(); _downloadWindow = null;
        foreach(var id in _terminals.Keys.ToList()) { ReleaseTerminal(id); }
        _client.Dispose(); _tray?.Dispose();
    }
    /// <summary>Stops the 3s/15s polling while the window lives in the tray, and resumes on show.</summary>
    internal void SetPolling(bool enabled)
    {
        if (_quitting) return;
        if (enabled)
        {
            if (!_timer.IsEnabled) _timer.Start();
            if (!_gitTimer.IsEnabled) _gitTimer.Start();
            _ = RefreshAsync();
            return;
        }
        _timer.Stop();
        _gitTimer.Stop();
    }
    private void Quit() { _quitting = true; Close(); }
    /// <summary>
    /// Avalonia only has to hand us an alpha-capable surface. The blur itself is requested from DWM (see
    /// <see cref="WindowsBackdrop"/>), because the compositor's own material is built from the desktop
    /// wallpaper and therefore blurs the desktop instead of the windows behind the window. "off" releases
    /// the surface so no material can stay translucent.
    /// </summary>
    private static WindowTransparencyLevel[] TransparencyHintFor(string material) =>
        material == "off" ? [WindowTransparencyLevel.None] : [WindowTransparencyLevel.Transparent];

    /// <summary>
    /// Avalonia 12 draws WindowDrawnDecorations underneath the window content, and AtomUI's theme paints
    /// its PART_WindowFrame with the opaque Ant Design background (#141414). That layer sat under every
    /// transparent surface, so no backdrop material could ever show. It lives in the TopLevelHost, outside
    /// this window's logical tree, so it is cleared here for this window only (dialogs keep their frame).
    /// </summary>
    private void ApplyWindowFrameSurface(bool translucent)
    {
        Avalonia.Visual root = this;
        while (Avalonia.VisualTree.VisualExtensions.GetVisualParent(root) is { } parent) root = parent;
        foreach (var frame in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<Border>().Where(b => b.Name == "PART_WindowFrame"))
        {
            if (translucent) frame.Background = Brushes.Transparent;
            else frame.ClearValue(Border.BackgroundProperty);
        }
    }

    /// <summary>
    /// Applies exactly one window material and keeps it in sync with the theme, the opacity and the window
    /// state. The blur is requested from DWM, so it covers whatever is actually behind the window (other
    /// windows included) instead of the wallpaper-only brush the compositor offers.
    /// </summary>
    private void ApplyWindowsBackdrop()
    {
        var translucent = Translucent;
        ApplyWindowFrameSurface(translucent);
        if (!OperatingSystem.IsWindows()) return;
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;
        var material = translucent ? _settings.BackdropMaterial : "off";
        var canvas = (ResourceBrush("Canvas") as ISolidColorBrush)?.Color ?? Colors.Black;
        // The tint lives in the surface brushes (they carry the palette colour at the requested opacity), so
        // the window material only supplies the blur. A heavy tint here would darken the window twice.
        // Quantized to eight steps: one wheel notch must not cost two DwmSetWindowAttribute calls.
        var tint = (byte)(Math.Round(Math.Round(28 * Math.Clamp(SurfaceAlpha, 0.35, 1)) / 8d) * 8);
        var signature = $"{material}|{tint}|{_settings.Theme}";
        if (_backdropSignature == signature) return;
        _backdropSignature = signature;
        var path = WindowsBackdrop.Apply(handle, material, _settings.Theme != "light", tint, canvas.R, canvas.G, canvas.B);
        Log.Information("Backdrop material={Material} path={Path} actual={Actual} alpha={Alpha} tint={Tint}", material, path, ActualTransparencyLevel, SurfaceAlpha, tint);
    }

    private void RefreshShortcuts() => _shortcuts = ShortcutMap.Resolve(_settings.Shortcuts);
    internal bool ShortcutMatches(string id, Key key, KeyModifiers modifiers) => ShortcutMap.Matches(_shortcuts, id, key, modifiers);
    private async void OnKeyDown(object? s,KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox && !IsAlwaysAvailableShortcut(e.Key, e.KeyModifiers))
            return;
        if (ShortcutMap.Commands.FirstOrDefault(command => ShortcutMatches(command.Id, e.Key, e.KeyModifiers)) is { } matched)
        { e.Handled = true; await Guard(() => ExecuteShortcutAsync(matched.Id)); return; }
        // Alt+Enter is Windows Terminal's second default gesture for fullscreen; the rebindable catalog only
        // stores one gesture per command, so the alias is kept here.
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Alt)
        { e.Handled = true; ToggleFullScreen(); return; }
        // Windows Terminal's ctrl+alt+1..8 activates tab N; workspace count is dynamic, so it is handled here
        // instead of adding eight entries to the rebindable catalog.
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt) && DigitIndex(e.Key) is { } workspaceIndex)
        { e.Handled = true; await Guard(() => ActivateWorkspaceIndexAsync(workspaceIndex)); }
    }
    /// <summary>
    /// Adjusts the window-wide background opacity live; every surface and terminal follows it. The wheel
    /// gesture stays silent (the change is visible) while the keyboard shortcut reports the new value.
    /// </summary>
    internal Task ChangeSurfaceOpacity(int delta, bool reset = false, bool quiet = false)
    {
        _settings.TerminalBackgroundOpacity = reset
            ? 100
            : Math.Clamp(_settings.TerminalBackgroundOpacity + delta, 0, 100);
        // Persisting on every notch meant a SQLite write per wheel event; the in-memory value is the source
        // of truth and the debounce flushes it once the gesture stops.
        _settingsSavePending = true;
        _settingsSaveTimer.Stop();
        _settingsSaveTimer.Start();
        if (quiet) ScheduleSurfaceAppearance();
        else ApplySurfaceAppearance();
        if (!quiet) Notice($"窗口背景不透明度 {_settings.TerminalBackgroundOpacity:0}%");
        return Task.CompletedTask;
    }

    /// <summary>Writes settings once a burst of live changes (wheel, resize) has settled.</summary>
    private void FlushPendingSettings()
    {
        _settingsSaveTimer.Stop();
        if (!_settingsSavePending) return;
        _settingsSavePending = false;
        _store.SaveSettings(_settings);
    }

    /// <summary>
    /// Coalesces wheel-driven opacity changes into one appearance update per frame. Re-deriving the palette
    /// brushes re-resolves every DynamicResource, so a fast spin must not do that per notch.
    /// </summary>
    private void ScheduleSurfaceAppearance()
    {
        if (_opacityApplyScheduled) return;
        _opacityApplyScheduled = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _opacityApplyScheduled = false;
            ApplySurfaceAppearance();
        }, Avalonia.Threading.DispatcherPriority.Render);
    }

    /// <summary>Windows Terminal steps the opacity by one percent per wheel notch.</summary>
    internal const int OpacityWheelStep = 1;

    /// <summary>
    /// Ctrl+Shift+wheel steps the background opacity and Ctrl+wheel zooms the text, both as in Windows
    /// Terminal. Kept separate from the key handler so the regression can drive it without a pointer.
    /// </summary>
    internal void HandleWheel(KeyModifiers modifiers, double delta)
    {
        if (Math.Abs(delta) < 0.01) return;
        if (modifiers.HasFlag(KeyModifiers.Control) && modifiers.HasFlag(KeyModifiers.Shift))
        {
            _ = ChangeSurfaceOpacity(delta > 0 ? OpacityWheelStep : -OpacityWheelStep, quiet: true);
            return;
        }
        if (!modifiers.HasFlag(KeyModifiers.Control)) return;
        if (Session is not { } session || !_terminals.TryGetValue(session.Id, out var terminal)) return;
        if (delta > 0) terminal.ZoomIn(); else terminal.ZoomOut();
    }

    /// <summary>Only Ctrl combinations are terminal gestures; everything else scrolls as usual.</summary>
    private void OnPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        e.Handled = true;
        HandleWheel(e.KeyModifiers, e.Delta.Y);
    }

    /// <summary>Windows Terminal's toggleFullscreen, reachable through F11 (rebindable) or Alt+Enter.</summary>
    internal void ToggleFullScreen() =>
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    private void RememberPane(string id)
    {
        _paneMru.Remove(id);
        _paneMru.Insert(0, id);
        if (_paneMru.Count > 16) _paneMru.RemoveRange(16, _paneMru.Count - 16);
    }

    /// <summary>Windows Terminal's ctrl+alt+left: back to the pane used before the current one.</summary>
    internal void FocusPreviousPane()
    {
        var current = _layout.SelectedSessionId;
        var visible = PaneLayout.SessionIds(_layout.Panes).ToHashSet(StringComparer.Ordinal);
        var target = _paneMru.FirstOrDefault(id => id != current && visible.Contains(id));
        if (target is null) return;
        ActivatePane(target);
    }

    /// <summary>Applies an operation to the focused pane's terminal, if one is live.</summary>
    private void RunTerminal(Action<TerminalControl> action)
    {
        if (Session is not { } session || !_terminals.TryGetValue(session.Id, out var terminal)) return;
        action(terminal);
    }

    /// <summary>
    /// Marker palette for the dot in front of a terminal title. The first entry means "follow the tool
    /// preset"; the rest are explicit picks and cycle on click.
    /// </summary>
    private static readonly string[] PaneMarkers =
        ["", "#7C8CFF", "#45C97A", "#E5C07B", "#E06C75", "#C678DD", "#56B6C2", "#4FB3D9"];

    private ToolProfile? ToolForSession(string sessionId)
    {
        var session = _sessions.FirstOrDefault(candidate => candidate.Id == sessionId);
        if (session is null) return null;
        var executable = Path.GetFileNameWithoutExtension(session.Executable);
        return _tools.FirstOrDefault(tool => string.Equals(
            Path.GetFileNameWithoutExtension(tool.Executable), executable, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Colour of the terminal marker dot: explicit pick first, tool preset otherwise.</summary>
    internal Color PaneMarkerColor(string sessionId)
    {
        var stored = _layout.SessionColors.GetValueOrDefault(sessionId) ?? "";
        var text = stored.Length == 0 ? ToolForSession(sessionId)?.Color ?? "#7C8CFF" : stored;
        return Color.TryParse(text, out var color) ? color : Colors.Gray;
    }

    /// <summary>Advances the marker colour of one terminal and persists it with the layout.</summary>
    internal Color CyclePaneMarker(string sessionId)
    {
        var current = _layout.SessionColors.GetValueOrDefault(sessionId) ?? "";
        var index = Array.IndexOf(PaneMarkers, current);
        var next = index < 0 ? PaneMarkers[1] : PaneMarkers[(index + 1) % PaneMarkers.Length];
        if (next.Length == 0) _layout.SessionColors.Remove(sessionId);
        else _layout.SessionColors[sessionId] = next;
        SaveLayout();
        return PaneMarkerColor(sessionId);
    }

    private static readonly string[] MaterialCycle = ["off", "transparent", "acrylic", "blur", "mica"];

    private static string MaterialLabel(string material) => material switch
    {
        "acrylic" => "亚克力",
        "mica" => "云母",
        "blur" => "模糊",
        "transparent" => "纯透明",
        _ => "关闭"
    };

    /// <summary>Cycles the window material without opening the settings page, so the looks can be compared live.</summary>
    private Task CycleBackdropMaterialAsync()
    {
        var index = Array.IndexOf(MaterialCycle, _settings.BackdropMaterial);
        var next = MaterialCycle[(index + 1 + MaterialCycle.Length) % MaterialCycle.Length];
        _settings.BackdropMaterial = next;
        _store.SaveSettings(_settings);
        _backdropSignature = "";
        ApplySurfaceAppearance();
        Notice($"窗口透明材质：{MaterialLabel(next)}");
        return Task.CompletedTask;
    }

    /// <summary>Windows Terminal's ctrl+alt+1..8 switches to that tab; here it activates workspace N.</summary>
    private async Task ActivateWorkspaceIndexAsync(int index)
    {
        var workspaces = _layout.WorkspaceTabs.Where(w => w.ProjectId == _layout.SelectedProjectId).ToArray();
        if (index < 0 || index >= workspaces.Length) return;
        await SelectWorkspaceAsync(workspaces[index]);
    }

    private static int? DigitIndex(Key key)
    {
        if (key is >= Key.D1 and <= Key.D8) return (int)key - (int)Key.D1;
        if (key is >= Key.NumPad1 and <= Key.NumPad8) return (int)key - (int)Key.NumPad1;
        return null;
    }

    private bool IsAlwaysAvailableShortcut(Key key, KeyModifiers modifiers) =>
        ShortcutMap.Commands.FirstOrDefault(command => ShortcutMatches(command.Id, key, modifiers))?.Id
            is "terminal.zoom-in" or "terminal.zoom-out" or "terminal.zoom-reset" or "window.opacity-up" or "window.opacity-down" or "window.opacity-reset";
    internal async Task ExecuteShortcutAsync(string id)
    {
        switch (id)
        {
            case "terminal.new": await NewSessionAsync(); break;
            case "pane.duplicate": await DuplicateSessionAsync(); break;
            case "pane.focus-previous": FocusPreviousPane(); break;
            case "window.fullscreen": ToggleFullScreen(); break;
            case "window.settings": SettingsClick(this, new RoutedEventArgs()); break;
            case "window.material-cycle": await CycleBackdropMaterialAsync(); break;
            case "terminal.scroll-top": RunTerminal(terminal => terminal.ScrollToTop()); break;
            case "terminal.scroll-bottom": RunTerminal(terminal => terminal.ScrollToBottom()); break;
            case "terminal.scroll-page-up": RunTerminal(terminal => terminal.ScrollPageUp()); break;
            case "terminal.scroll-page-down": RunTerminal(terminal => terminal.ScrollPageDown()); break;
            case "workspace.new": await NewWorkspaceAsync(); break;
            case "pane.split-vertical": await CreateShellAsync("vertical"); break;
            case "pane.split-horizontal": await CreateShellAsync("horizontal"); break;
            case "pane.focus-left": MovePaneFocus(Key.Left); break;
            case "pane.focus-right": MovePaneFocus(Key.Right); break;
            case "pane.focus-up": MovePaneFocus(Key.Up); break;
            case "pane.focus-down": MovePaneFocus(Key.Down); break;
            case "pane.resize-left": AdjustActiveSplit(Key.Left); break;
            case "pane.resize-right": AdjustActiveSplit(Key.Right); break;
            case "pane.resize-up": AdjustActiveSplit(Key.Up); break;
            case "pane.resize-down": AdjustActiveSplit(Key.Down); break;
            case "workspace.next": await CycleSessionAsync(true); break;
            case "workspace.previous": await CycleSessionAsync(false); break;
            case "session.rename": BeginPaneTitleEdit(_layout.SelectedSessionId); break;
            case "workspace.rename": BeginWorkspaceTitleEdit(); break;
            case "session.close": if (Session is {} closing) await CloseSessionAsync(closing.Id); break;
            case "palette.open": CommandClick(this, new RoutedEventArgs()); break;
            case "terminal.search": SearchClick(this, new RoutedEventArgs()); break;
            case "folder.open": await OpenWorkspaceFolderAsync(); break;
            case "project.add": AddProjectClick(this, new RoutedEventArgs()); break;
            case "project.filter": ShowProjectFilter(true); break;
            case "sidebar.toggle": ToggleSidebar(); break;
            case "inspector.toggle": InspectorClick(this, new RoutedEventArgs()); break;
            case "terminal.zoom-in": if (Session is { } zoomIn && _terminals.TryGetValue(zoomIn.Id, out var zoomInTerminal)) zoomInTerminal.ZoomIn(); break;
            case "terminal.zoom-out": if (Session is { } zoomOut && _terminals.TryGetValue(zoomOut.Id, out var zoomOutTerminal)) zoomOutTerminal.ZoomOut(); break;
            case "terminal.zoom-reset": if (Session is { } zoomReset && _terminals.TryGetValue(zoomReset.Id, out var zoomResetTerminal)) zoomResetTerminal.ResetZoom(); break;
            // One opacity for the whole window: chrome and terminal move together, which is what makes the
            // result read as a translucent window instead of one see-through rectangle in the middle.
            case "window.opacity-up": await ChangeSurfaceOpacity(10); break;
            case "window.opacity-down": await ChangeSurfaceOpacity(-10); break;
            case "window.opacity-reset": await ChangeSurfaceOpacity(0, reset: true); break;
        }
    }
    private async Task CycleSessionAsync(bool forward)
    {
        var workspaces = _layout.WorkspaceTabs.Where(w => w.ProjectId == _layout.SelectedProjectId).ToArray();
        if (workspaces.Length < 2) return;
        var index = Array.FindIndex(workspaces, w => w.Id == _layout.SelectedWorkspaceId);
        await SelectWorkspaceAsync(workspaces[(index + (forward ? 1 : -1) + workspaces.Length) % workspaces.Length]);
    }
}
