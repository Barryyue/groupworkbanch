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
using Workbench.Data;
using Workbench.Protocol;
using Workbench.Sessions;
using AButton = AtomUI.Desktop.Controls.Button;

namespace Workbench.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly WorkbenchStore _store = new(Program.DataDirectory);
    private readonly SessionClient _client = new(Program.VerifyMode ? new SessionClientOptions {
        PipeName = "groupworkbench-ui-verify-" + Environment.ProcessId,
        LogPath = Path.Combine(Program.DataDirectory,"verification-host.log"),
        StatePath = Path.Combine(Program.DataDirectory,"verification-host-state.json") } : null);
    private List<ProjectProfile> _projects = [];
    private List<ToolProfile> _tools = [];
    private List<SessionInfo> _sessions = [];
    private AppSettings _settings = new();
    private SavedLayout _layout = new();
    private readonly Dictionary<string, TerminalControl> _terminals = [];
    private readonly Dictionary<string, Porta.Pty.IPtyConnection> _connections = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _gitTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly HashSet<string> _pendingExitedPanes = [];
    private readonly HashSet<string> _collapsedProjectIds = new(StringComparer.Ordinal);
    private bool _quitting, _hostConnected;
    private DateTimeOffset _lastHostRetry;
    private TrayIcon? _tray;
    private ProjectProfile? Project => _projects.FirstOrDefault(p => p.Id == _layout.SelectedProjectId);
    private SessionInfo? Session => _sessions.FirstOrDefault(s => s.Id == _layout.SelectedSessionId);
    private T C<T>(string name) where T : Control => this.FindControl<T>(name)!;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Opened += async (_, _) => await InitializeAsync();
        Closing += OnClosing;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _timer.Tick += async (_, _) => await RefreshAsync();
        _gitTimer.Tick += async (_, _) => await RefreshGitStatusAsync();
    }
    private async Task InitializeAsync()
    {
        try
        {
            _projects = _store.LoadProjects().ToList(); _tools = _store.LoadTools().ToList();
            _settings = _store.LoadSettings(); _layout = _store.LoadLayout(); await ApplyThemeAsync();
            if (_projects.Count == 0)
            {
                var project = new ProjectProfile { Id = Guid.NewGuid().ToString("N"), Name = "groupcli-clone", Directory = Environment.CurrentDirectory };
                _store.SaveProject(project); _projects.Add(project); _layout.SelectedProjectId = project.Id;
            }
            if (Project is null) { _layout.SelectedProjectId = _projects[0].Id; }
            SetupTray();
            _timer.Start();
            _gitTimer.Start();
            _ = RefreshGitStatusAsync(force: true);
            await _client.EnsureHostAsync();
            _hostConnected = true;
            if (!Program.VerifyMode)
            {
                // Always reopen into one live terminal; stale split trees or exited pane attachments
                // must never trigger a resize against a dead PTY during the first layout pass.
                _sessions = (await _client.ListAsync()).ToList();
                var running = _sessions.Where(s => s.ProjectId == _layout.SelectedProjectId && s.State == "running").ToList();
                var active = running.FirstOrDefault(s => s.Id == _layout.SelectedSessionId) ?? running.FirstOrDefault();
                if (active is not null)
                {
                    _layout.Panes = PaneLayout.Single(active.Id);
                    _layout.SelectedSessionId = active.Id;
                    _layout.SecondarySessionId = null;
                    SaveLayout();
                }
                else
                {
                    _layout.Panes = null;
                    _layout.SelectedSessionId = null;
                    _layout.SecondarySessionId = null;
                    SaveLayout();
                    await CreateShellAsync();
                }
            }
            await RefreshAsync();
            if(Program.VerifyMode) { await RunVerificationAsync(); }
        }
        catch(Exception ex)
        {
            C<TextBlock>("HostStatus").Text = "● 后台连接中断";
            ShowError(ex); RenderNavigation();
        }
    }
    private async Task RefreshAsync()
    {
        if (_quitting) { return; }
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
            var current = _sessions.ToDictionary(s => s.Id);
            var exitedIds = current.Values.Where(session => session.State == "exited").Select(session => session.Id)
                .Concat(_pendingExitedPanes.Where(id => current.TryGetValue(id, out var now) && now.State == "exited"))
                .Distinct(StringComparer.Ordinal).ToArray();
            foreach (var id in exitedIds)
            {
                if (previous.TryGetValue(id, out var old) && old.State == "running" && current.TryGetValue(id, out var exited))
                    Notice($"「{exited.Name}」已退出，退出码 {exited.ExitCode}。", false);
                CloseExitedPane(id);
                await _client.DeleteAsync(id);
                _sessions.RemoveAll(session => session.Id == id);
                _pendingExitedPanes.Remove(id);
            }
            RenderNavigation();
            await RenderWorkspaceAsync();
            await RefreshGitStatusAsync();
            C<TextBlock>("HostStatus").Text = $"● LOCAL HOST · {_sessions.Count(s => s.State == "running")} 个运行中";
        }
        catch(Exception ex)
        {
            _hostConnected = false;
            C<TextBlock>("HostStatus").Text = "● 后台连接中断 · 正在重试";
            Log.Warning(ex, "Refresh failed");
        }
        finally { _refreshGate.Release(); }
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
                _layout.SelectedProjectId = p.Id;
                _collapsedProjectIds.Remove(p.Id);
                var next = children.FirstOrDefault(session => session.State == "running");
                _layout.SelectedSessionId = next?.Id;
                _layout.SecondarySessionId = null;
                _layout.Panes = next is null ? null : PaneLayout.Single(next.Id);
                SaveLayout(); RenderNavigation(); await RenderWorkspaceAsync();
                await RefreshGitStatusAsync();
            };
            header.Children.Add(toggle); header.Children.Add(row); list.Children.Add(header);

            IEnumerable<SessionInfo> visibleChildren = string.IsNullOrEmpty(filter) && collapsed
                ? Enumerable.Empty<SessionInfo>()
                : projectMatches ? children : matchingSessions;
            foreach (var session in visibleChildren)
            {
                var text = new TextBlock { Text = $"{(session.State == "running" ? "●" : "○")}  {session.Name}", TextTrimming = TextTrimming.CharacterEllipsis };
                var button = new Avalonia.Controls.Button { Content = text, Margin = new Thickness(17,0,0,0), Classes = { "nav" }, FontSize = 12 };
                if (session.Id == _layout.SelectedSessionId) button.Classes.Add("active");
                ToolTip.SetTip(button, $"{session.Executable}\n{session.WorkingDirectory}\n{session.State}");
                button.Click += async (_, _) => await SelectSessionAsync(session);
                list.Children.Add(button);
            }
        }
        C<StackPanel>("ProjectEmptyState").IsVisible = visibleProjectCount == 0;
        C<TextBlock>("ProjectEmptyText").Text = filter.Length == 0 ? "还没有项目，添加一个目录开始工作。" : "没有匹配的项目或会话。";
        C<AButton>("ClearProjectFilterButton").IsVisible = filter.Length > 0;
        C<AButton>("AddFirstProjectButton").IsVisible = filter.Length == 0;
        var tabs = C<StackPanel>("SessionTabs"); tabs.Children.Clear();
        foreach (var session in _sessions.Where(session => session.ProjectId == _layout.SelectedProjectId && session.State == "running"))
        {
            var activeTab = session.Id == _layout.SelectedSessionId;
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var select = new Avalonia.Controls.Button { Content = $"●  {session.Name}", Classes = { "tab-select" }, FontSize = 12 };
            select.Click += async (_, _) => await SelectSessionAsync(session);
            var close = new Avalonia.Controls.Button { Content = "×", Classes = { "tab-close" }, FontSize = 13 };
            ToolTip.SetTip(close, $"关闭终端「{session.Name}」并结束其进程");
            close.Click += async (_, _) => await Guard(() => CloseSessionAsync(session.Id));
            Grid.SetColumn(close, 1); content.Children.Add(select); content.Children.Add(close);
            var tab = new Border { Classes = { "session-tab" }, CornerRadius = new CornerRadius(6, 6, 0, 0),
                BorderThickness = new Thickness(1, 1, 1, 0), Margin = new Thickness(0, 0, 3, 0), Child = content };
            if (activeTab) tab.Classes.Add("active");
            tabs.Children.Add(tab);
        }
        C<TextBlock>("ProjectTitle").Text = Project is {} project ? $"{project.Name}  /  工作空间" : "项目工作台";
        Title = Session is {} titled ? $"{titled.Name} — GroupWorkbench" : "GroupWorkbench";
        var statusText = C<TextBlock>("StatusText");
        statusText.Text = Session is {} active ? $"{active.WorkingDirectory}  ·  {active.Name}  ·  {(active.State == "running" ? $"PID {active.Pid}" : $"退出码 {active.ExitCode}")}" : Project?.Directory ?? "添加项目以开始";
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
            Margin = new Thickness(5), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        var closePaneWhenExited = session.State == "running";
        term.ProcessExited += (_, _) =>
        {
            if (!closePaneWhenExited) return; // Exited history is pruned from the navigation on the next refresh.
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
            _connections[session.Id] = connection; term.AttachedToVisualTree += (_, _) => term.AttachConnection(connection);
        }
        catch { _terminals.Remove(session.Id); throw; }
        return term;
    }
    private IBrush ResourceBrush(string key) => (IBrush)Application.Current!.Resources[key]!;
    private IBrush TerminalBackgroundBrush()
    {
        var value = _settings.TerminalBackground;
        if (string.IsNullOrWhiteSpace(value) || value.Equals("theme", StringComparison.OrdinalIgnoreCase)
            || !System.Text.RegularExpressions.Regex.IsMatch(value, @"^#[0-9A-Fa-f]{6}$")) return ResourceBrush("Canvas");
        var color = Color.Parse(value);
        var opacity = double.IsFinite(_settings.TerminalBackgroundOpacity) ? Math.Clamp(_settings.TerminalBackgroundOpacity, 0, 100) / 100d : 1d;
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), color.R, color.G, color.B));
    }
    private void SaveLayout() => _store.SaveLayout(_layout);
    private void Notice(string message, bool error = false)
    {
        C<TextBlock>("NoticeText").Text = message; C<TextBlock>("NoticeText").Foreground = error ? Brushes.IndianRed : ResourceBrush("Ink");
        C<Border>("NoticeBorder").IsVisible = true;
    }
    private void BeginTitleEditClick(object? sender, RoutedEventArgs e) => BeginSessionTitleEdit();
    private void BeginSessionTitleEdit()
    {
        if (Session is not { } session) return;
        var editor = C<TextBox>("SessionTitleEdit");
        editor.Text = session.Name; C<Button>("SessionTitleButton").IsVisible = false; editor.IsVisible = true;
        editor.Focus(); editor.SelectAll();
    }
    private async void TitleEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await CommitSessionTitleEditAsync(); }
        else if (e.Key == Key.Escape) { e.Handled = true; C<TextBox>("SessionTitleEdit").IsVisible = false; C<Button>("SessionTitleButton").IsVisible = true; }
    }
    private async void TitleEditLostFocus(object? sender, RoutedEventArgs e) => await CommitSessionTitleEditAsync();
    private async Task CommitSessionTitleEditAsync()
    {
        var editor = C<TextBox>("SessionTitleEdit");
        if (!editor.IsVisible) return;
        editor.IsVisible = false; C<Button>("SessionTitleButton").IsVisible = true;
        var name = editor.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name) || Session is not { } session || name == session.Name) { UpdateTitleDisplay(); return; }
        await Guard(async () => { await _client.RenameAsync(session.Id, name); _workspaceKey = ""; await RefreshAsync(); });
    }
    private void UpdateTitleDisplay()
    {
        if (this.FindControl<TextBlock>("ProjectTitle") is { } projectTitle) projectTitle.Text = Project?.Name ?? "项目工作台";
        if (this.FindControl<Button>("SessionTitleButton") is { } titleButton) titleButton.Content = Session?.Name ?? "终端";
        if (this.FindControl<Button>("MaximizeWindowButton") is { } maxButton)
            maxButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
    }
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
        _layout.SelectedProjectId = project.Id; _layout.SelectedSessionId = null; _layout.SecondarySessionId = null; _layout.Panes = null; SaveLayout();
        RenderNavigation(); await RenderWorkspaceAsync();
        await RefreshGitStatusAsync();
    });
    private async void NewSessionClick(object? sender, RoutedEventArgs e) => await Guard(() => CreateShellAsync());
    private async Task NewSessionAsync() => await CreateShellAsync();
    private async Task CreateShellAsync(string? splitOrientation = null)
    {
        await _createLock.WaitAsync();
        try
        {
            if(Project is not {} project) { Notice("请先添加或选择项目。"); return; }
            NormalizePanes();
            var activeId = _layout.SelectedSessionId;
            var panes = _layout.Panes;
            // Validate before starting a process so a rejected split leaves no orphan session.
            if(splitOrientation is not null && activeId is not null)
                PaneLayout.Split(System.Text.Json.JsonSerializer.Deserialize(System.Text.Json.JsonSerializer.Serialize(panes, DesktopJsonContext.Instance.PaneNode), DesktopJsonContext.Instance.PaneNode), activeId, "new-pane", splitOrientation);
            var windows = OperatingSystem.IsWindows();
            var shellName = windows ? (_settings.DefaultShell == "cmd" ? "cmd" : "powershell") : (_settings.DefaultShell == "sh" ? "sh" : "bash");
            var environment = EnvironmentResolver.Resolve(_settings, _tools.FirstOrDefault(t => t.Id == shellName), project);
            var diagnostics = new DiagnosticsService();
            var executable = shellName switch
            {
                "cmd" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
                "powershell" => diagnostics.ResolveExecutable("pwsh.exe", project.Directory, environment).FullPath
                    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                "sh" => diagnostics.ResolveExecutable("sh", project.Directory, environment).FullPath ?? "/bin/sh",
                _ => diagnostics.ResolveExecutable("bash", project.Directory, environment).FullPath ?? "/bin/bash"
            };
            var arguments = shellName switch { "powershell" => new[] { "-NoLogo", "-NoProfile" }, "cmd" => new[] { "/d" }, "bash" => new[] { "--noprofile" }, _ => Array.Empty<string>() };
            var displayName = shellName switch { "powershell" => "PowerShell", "cmd" => "cmd", _ => shellName };
            var session = await _client.CreateAsync(new LaunchSpec { Name = displayName, ProjectId = project.Id,
                Executable = executable, Arguments = arguments, WorkingDirectory = project.Directory, Environment = environment });
            if(splitOrientation is not null && activeId is not null)
            {
                _layout.Panes = PaneLayout.Split(panes, activeId, session.Id, splitOrientation);
                _layout.SplitOrientation = splitOrientation;
            }
            else _layout.Panes = PaneLayout.Single(session.Id);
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
        var first = true;
        void SetTool() { if(tool.SelectedIndex < 0) { return; } var preset = _tools[tool.SelectedIndex]; name.Text = preset.Name; executable.Text = preset.Executable; arguments.Text = System.Text.Json.JsonSerializer.Serialize(preset.Arguments, DesktopJsonContext.Instance.ListString); }
        tool.SelectionChanged += (_, _) => SetTool(); if(first) { SetTool(); first = false; }
        dialog.Note("仅运行本机已安装的工具。配置按 全局 → 工具 → 项目 → 会话 合并。参数不会经过 Shell 二次解释。");
        dialog.Actions(async () =>
        {
            if(string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(executable.Text)) { throw new ArgumentException("请填写会话名称和程序。"); }
            if (!Directory.Exists(cwd.Text)) { throw new DirectoryNotFoundException("工作目录不存在。"); }
            var preset = tool.SelectedIndex >= 0 ? _tools[tool.SelectedIndex] : null;
            var environment = EnvironmentResolver.Resolve(_settings,preset,project,new ProjectLaunchPlan { Environment = FormDialog.ParseEnvironment(env.Text) });
            var session = await _client.CreateAsync(new LaunchSpec { Name = name.Text!.Trim(), ProjectId = project.Id,
                Executable = executable.Text!.Trim(), Arguments = FormDialog.ParseArguments(arguments.Text), WorkingDirectory = cwd.Text!, Environment = environment });
            _layout.SelectedSessionId = session.Id; _layout.SelectedProjectId = project.Id;
            _layout.Panes = PaneLayout.Single(session.Id); _layout.SecondarySessionId = null; SaveLayout();
        }, "启动会话");
        if(await dialog.ShowDialog<bool>(this)) { _workspaceKey = ""; await RefreshAsync(); }
    }
    private async void VerticalSplitClick(object? s, RoutedEventArgs e) => await Guard(() => CreateShellAsync("vertical"));
    private async void HorizontalSplitClick(object? s, RoutedEventArgs e) => await Guard(() => CreateShellAsync("horizontal"));
    private async void SingleClick(object? sender,RoutedEventArgs e) => await Guard(SinglePaneAsync);
    private async void RenameClick(object? sender,RoutedEventArgs e) => await Guard(RenameSelectedSessionAsync);
    private Task RenameSelectedSessionAsync() { BeginSessionTitleEdit(); return Task.CompletedTask; }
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
        if(_terminals.Remove(id,out var terminal)) terminal.DetachConnection();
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
        _store.SaveSettings(updated); _settings = updated; await ApplyThemeAsync();
    });
    private async Task ApplyThemeAsync()
    {
        var dark = _settings.Theme != "light";
        var palette = AppThemeCatalog.Resolve(_settings.ColorTheme, dark);
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var colors = new[]{palette.Canvas,palette.Surface,palette.Raised,palette.Line,palette.Ink,palette.Muted,palette.Accent};
        var keys = new[]{"Canvas","Surface","Raised","Line","Ink","Muted","Accent"};
        for(var i=0;i<keys.Length;i++) { Application.Current.Resources[keys[i]] = new SolidColorBrush(Color.Parse(colors[i])); }
        foreach(var terminal in _terminals.Values) { terminal.Background = TerminalBackgroundBrush(); terminal.Foreground = ResourceBrush("Ink"); terminal.FontFamily = new FontFamily(_settings.FontFamily); terminal.FontSize = _settings.FontSize; }
        try
        {
            var manager = Application.Current.GetThemeManager();
            if(manager is not null)
            {
                var selection = ThemeSelection.Of("AntDesign")
                    .WithoutTheme()
                    .WithAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light)
                    .WithSeed("ColorPrimary", palette.Accent);
                await manager.ApplyAsync(selection);
            }
        }
        catch(Exception ex) { Log.Warning(ex,"Theme update failed"); }
    }
    private void SetupTray()
    {
        var menu = new NativeMenu(); var open = new NativeMenuItem("打开 GroupWorkbench"); open.Click += (_,_) => { Show(); WindowState = WindowState.Normal; Activate(); };
        var quit = new NativeMenuItem("退出界面（后台会话继续）"); quit.Click += (_,_) => Quit(); menu.Items.Add(open); menu.Items.Add(quit);
        _tray = new TrayIcon { ToolTipText = "GroupWorkbench · 终端工作台", Menu = menu };
        var iconPath = Path.Combine(AppContext.BaseDirectory,"Assets","app.ico"); if(File.Exists(iconPath)) { _tray.Icon = new WindowIcon(iconPath); Icon = new WindowIcon(iconPath); }
        _tray.Clicked += (_,_) => { Show(); Activate(); }; TrayIcon.SetIcons(Application.Current!,new TrayIcons{_tray});
    }
    private void OnClosing(object? s,WindowClosingEventArgs e)
    {
        if(!_quitting && _settings.CloseToTray && _tray?.Icon is not null) { e.Cancel = true; Hide(); return; }
        _quitting = true; _timer.Stop(); _gitTimer.Stop(); SaveLayout();
        foreach(var id in _terminals.Keys.ToList()) { ReleaseTerminal(id); }
        _client.Dispose(); _tray?.Dispose();
    }
    private void Quit() { _quitting = true; Close(); }
    private async void OnKeyDown(object? s,KeyEventArgs e)
    {
        if(e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.P)
        { e.Handled = true; CommandClick(s,new RoutedEventArgs()); return; }
        if(e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.F)
        { e.Handled = true; SearchClick(s,new RoutedEventArgs()); return; }
        if(e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.W)
        { e.Handled = true; await Guard(() => Session is {} session ? CloseSessionAsync(session.Id) : Task.CompletedTask); return; }
        if(e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.E)
        { e.Handled = true; await Guard(OpenWorkspaceFolderAsync); return; }
        if(e.KeyModifiers == KeyModifiers.None && e.Key == Key.F2 && !C<TextBox>("SessionTitleEdit").IsVisible)
        { e.Handled = true; await Guard(RenameSelectedSessionAsync); return; }
        if(IsTerminalShortcut(e.Key,e.KeyModifiers))
        { e.Handled = true; await Guard(() => ExecuteTerminalShortcutAsync(e.Key,e.KeyModifiers)); return; }
        if(e.KeyModifiers == KeyModifiers.Control && Session is {} session && _terminals.TryGetValue(session.Id,out var term))
        { if(e.Key is Key.OemPlus or Key.Add) { term.ZoomIn(); e.Handled=true; } else if(e.Key is Key.OemMinus or Key.Subtract) { term.ZoomOut(); e.Handled=true; } else if(e.Key == Key.D0) { term.ResetZoom(); e.Handled=true; } }
    }
    private static bool IsTerminalShortcut(Key key, KeyModifiers modifiers) =>
        (modifiers == (KeyModifiers.Control | KeyModifiers.Shift) && key is Key.N or Key.T)
        || (modifiers == (KeyModifiers.Alt | KeyModifiers.Shift) && key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract)
        || (modifiers == KeyModifiers.Alt && key is Key.Left or Key.Right or Key.Up or Key.Down)
        || ((modifiers == KeyModifiers.Control || modifiers == (KeyModifiers.Control | KeyModifiers.Shift)) && key == Key.Tab);
    private async Task ExecuteTerminalShortcutAsync(Key key, KeyModifiers modifiers)
    {
        if(modifiers == (KeyModifiers.Control | KeyModifiers.Shift) && key is Key.N or Key.T) await NewSessionAsync();
        else if(modifiers == (KeyModifiers.Alt | KeyModifiers.Shift) && key is Key.OemPlus or Key.Add) await CreateShellAsync("vertical");
        else if(modifiers == (KeyModifiers.Alt | KeyModifiers.Shift) && key is Key.OemMinus or Key.Subtract) await CreateShellAsync("horizontal");
        else if(modifiers == KeyModifiers.Alt && key is Key.Left or Key.Right or Key.Up or Key.Down) MovePaneFocus(key);
        else if(key == Key.Tab && (modifiers == KeyModifiers.Control || modifiers == (KeyModifiers.Control | KeyModifiers.Shift))) await CycleSessionAsync(modifiers == KeyModifiers.Control);
    }
    private async Task CycleSessionAsync(bool forward)
    {
        var sessions = _sessions.Where(s => s.ProjectId == _layout.SelectedProjectId && s.State == "running").ToArray();
        if(sessions.Length < 2) return;
        var index = Array.FindIndex(sessions, s => s.Id == _layout.SelectedSessionId);
        var next = (index + (forward ? 1 : -1) + sessions.Length) % sessions.Length;
        await SelectSessionAsync(sessions[next]);
    }
}
