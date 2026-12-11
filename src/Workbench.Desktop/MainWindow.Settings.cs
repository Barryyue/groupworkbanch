using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Workbench.Data;
using AButton = AtomUI.Desktop.Controls.Button;

namespace Workbench.Desktop;
public sealed partial class MainWindow
{
    private async void SettingsClick(object? s,RoutedEventArgs e) => await Guard(async () => await CreateSettingsDialog().ShowDialog<bool>(this));
    private FormDialog CreateSettingsDialog()
    {
        var d = new FormDialog("工作台设置");
        var colorTheme = d.Select("配色主题",AppThemeCatalog.Presets.Select(x => x.Name).ToArray(),AppThemeCatalog.IndexOf(_settings.ColorTheme));
        var theme = d.Select("外观",new[]{"深色","浅色"},_settings.Theme == "light" ? 1 : 0);
        d.Note("配色预设会同步工作台界面与 AtomUI 控件主色；外观单独控制深色或浅色。支持 TermFold、VS Code、IntelliJ IDEA、Atom 和 GitHub。");
        var shellChoices = OperatingSystem.IsWindows() ? new[] { "PowerShell", "cmd" } : new[] { "bash", "sh" };
        var storedShell = _settings.DefaultShell switch { "cmd" => "cmd", "bash" => "bash", "sh" => "sh", _ => OperatingSystem.IsWindows() ? "PowerShell" : "bash" };
        var shellIndex = Array.IndexOf(shellChoices, storedShell);
        var shell = d.Select("新建终端默认 Shell", shellChoices, shellIndex < 0 ? 0 : shellIndex);
        var font = d.Text("终端字体",_settings.FontFamily);
        var size = d.Text("终端字号",_settings.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var cursorBlink = d.Check("光标闪烁（关闭可减少约 1% 单核占用）", _settings.CursorBlink);
        var terminalBackground = d.Text("终端背景色",_settings.TerminalBackground,"theme 或 #RRGGBB");
        var terminalOpacity = d.Text("背景不透明度 %（整个窗口）",_settings.TerminalBackgroundOpacity.ToString(System.Globalization.CultureInfo.InvariantCulture),"0 为全透明，100 为不透明；标题栏、侧栏、状态栏、分栏与终端共用");
        var backdropModes = new[] { "acrylic", "mica", "blur", "transparent", "off" };
        var backdrop = d.Select("窗口透明材质（不透明度 < 100% 时生效）",
            new[] { "亚克力（模糊后方窗口）", "云母（Windows 11）", "模糊（仅高斯模糊）", "纯透明（清晰看到后方窗口，默认）", "关闭" },
            Math.Max(0, Array.IndexOf(backdropModes, _settings.BackdropMaterial)));
        d.Note("材质由 DWM 绘制，模糊的是窗口后方真实内容（含其它窗口），与 Windows Terminal 一致：亚克力=模糊+着色，云母=Win11 系统云母（旧系统回退亚克力），模糊=只做高斯模糊，纯透明=完全不模糊、桌面与后方窗口清晰可见（Windows Terminal 的默认效果），关闭=整窗不透明。需开启系统“透明效果”，远程桌面和省电模式下会回退到面板底色。");
        var tray = d.Check("关闭窗口时收起到托盘",_settings.CloseToTray);
        var exitModes = new[] { "graceful", "always", "never" };
        var closeOnExit = d.Select("进程退出后", new[] { "正常退出关闭，错误退出保留", "总是关闭", "总是保留" }, Math.Max(0, Array.IndexOf(exitModes, _settings.CloseOnExit)));
        var restoreModes = new[] { "ask", "auto", "never" };
        var restore = d.Select("后台重启后恢复会话", new[] { "保留历史，提示手动重启", "自动重启历史会话", "丢弃历史会话" }, Math.Max(0, Array.IndexOf(restoreModes, _settings.RestoreOnHostRestart)));
        var confirmClose = d.Check("关闭运行中的终端前确认", _settings.ConfirmCloseRunningSessions);
        var sidebarTerminals = d.Check("在侧栏工作区下显示终端节点（默认只显示工作区）", _settings.ShowSidebarTerminals);
        var replay = d.Check("保留终端回放（重启界面及后台后生效）", _settings.ReplayEnabled);
        var logging = d.Check("启用后台日志（重启界面及后台后生效）", _settings.LogEnabled);
        var proxy = d.Text("全局代理",_settings.GlobalProxy,"http://127.0.0.1:7890");
        var env = d.Text("全局环境变量",FormDialog.FormatEnvironment(_settings.GlobalEnvironment),"KEY=VALUE，每行一项",true);
        d.Note("终端快捷键：Ctrl+Tab / Ctrl+Shift+Tab 切换工作区；Ctrl+Shift+C/V 复制/粘贴；Ctrl+Plus/Minus/0 缩放；Shift+PgUp/PgDn 翻页；Ctrl+Shift+Home/End 跳到首尾。Ctrl+C 在选中文本时复制，否则向 Shell 发送中断。背景色支持 theme 或 #RRGGBB，透明度 0–100%。");
        d.Note("环境与代理配置应用于新建会话。现有会话保留启动时的环境。配置在本机保存，导出配置也会包含环境变量值。");
        d.Note("工具与数据");
        var toolsButton = new Button { Content = "管理工具预设…", Classes = { "flat" } };
        toolsButton.Click += (_, _) => { d.Close(true); ToolsClick(this, new RoutedEventArgs()); };
        var transferButton = new Button { Content = "导入 / 导出工作台配置…", Classes = { "flat" } };
        transferButton.Click += (_, _) => { d.Close(true); TransferClick(this, new RoutedEventArgs()); };
        d.Fields.Children.Add(toolsButton); d.Fields.Children.Add(transferButton);
        var shortcutsButton = new Button { Content = "自定义快捷键…", Classes = { "flat" } };
        shortcutsButton.Click += (_, _) => { d.Close(true); ShortcutsClick(this, new RoutedEventArgs()); };
        d.Fields.Children.Add(shortcutsButton);
        var dataButton = new Button { Content = "打开配置目录", Classes = { "flat" } };
        dataButton.Click += (_, _) =>
        {
            var start = new System.Diagnostics.ProcessStartInfo(_store.DataDirectory) { UseShellExecute = true };
            System.Diagnostics.Process.Start(start);
        };
        d.Fields.Children.Add(dataButton);
        var updatesButton = new Button { Content = "版本与更新渠道…", Classes = { "flat" } };
        updatesButton.Click += (_, _) => { d.Close(true); UpdatesClick(this, new RoutedEventArgs()); };
        d.Fields.Children.Add(updatesButton);
        d.Note("工作区：Ctrl+Shift+T 新建终端，Ctrl+Shift+D 复制当前终端，Ctrl+Shift+N 新建工作区，Ctrl+Tab 切换工作区；Alt+Shift++ / - 分屏，Alt+方向键切换窗格，Alt+Shift+方向键调整大小；F11 / Alt+Enter 全屏。透明度：Ctrl+Shift+滚轮 逐 1% 调整窗口背景不透明度（同 Windows Terminal），Ctrl+Alt+↑/↓ 每次 10%，Ctrl+Alt+0 恢复不透明；Ctrl+滚轮缩放字号。F2 重命名，Esc 关闭弹窗。");
        d.Actions(async () =>
        {
            if(!double.TryParse(size.Text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var value) || !double.IsFinite(value) || value < 9 || value > 32) { throw new ArgumentException("字号范围为 9–32。"); }
            if(!double.TryParse(terminalOpacity.Text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var opacity) || !double.IsFinite(opacity) || opacity < 0 || opacity > 100) { throw new ArgumentException("背景不透明度范围为 0–100。"); }
            var bg = (terminalBackground.Text ?? "theme").Trim();
            if(bg.Equals("theme",StringComparison.OrdinalIgnoreCase)) bg = "theme";
            if(bg != "theme" && !System.Text.RegularExpressions.Regex.IsMatch(bg,@"^#[0-9A-Fa-f]{6}$")) { throw new ArgumentException("终端背景色请使用 theme 或 #RRGGBB。"); }
            // Clone the current settings so fields this dialog does not edit (shortcuts, sidebar
            // width/collapsed, and future additions) survive a save instead of being reset.
            var updated = System.Text.Json.JsonSerializer.Deserialize(
                System.Text.Json.JsonSerializer.Serialize(_settings, DesktopJsonContext.Instance.AppSettings),
                DesktopJsonContext.Instance.AppSettings)!;
            updated.Theme = theme.SelectedIndex == 1 ? "light" : "dark";
            updated.ColorTheme = AppThemeCatalog.Presets[Math.Clamp(colorTheme.SelectedIndex, 0, AppThemeCatalog.Presets.Count - 1)].Id;
            updated.DefaultShell = shellChoices[Math.Clamp(shell.SelectedIndex, 0, shellChoices.Length - 1)].ToLowerInvariant();
            updated.FontFamily = font.Text ?? "Cascadia Mono"; updated.FontSize = value;
            updated.CursorBlink = cursorBlink.IsChecked == true;
            updated.TerminalBackground = bg; updated.TerminalBackgroundOpacity = opacity;
            updated.CloseToTray = tray.IsChecked == true; updated.ReplayEnabled = replay.IsChecked == true;
            updated.CloseOnExit = exitModes[Math.Clamp(closeOnExit.SelectedIndex, 0, 2)];
            updated.RestoreOnHostRestart = restoreModes[Math.Clamp(restore.SelectedIndex, 0, 2)];
            updated.ConfirmCloseRunningSessions = confirmClose.IsChecked == true;
            updated.ShowSidebarTerminals = sidebarTerminals.IsChecked == true;
            updated.BackdropMaterial = backdropModes[Math.Clamp(backdrop.SelectedIndex, 0, backdropModes.Length - 1)];
            updated.LogEnabled = logging.IsChecked == true; updated.GlobalProxy = proxy.Text?.Trim() ?? "";
            updated.GlobalEnvironment = FormDialog.ParseEnvironment(env.Text);
            _store.SaveSettings(updated); _settings = updated; RefreshShortcuts(); await ApplyThemeAsync(); RenderNavigation();
        }, "保存", () =>
        {
            // Reset only the editor to defaults; projects, tools and sessions are untouched.
            colorTheme.SelectedIndex = AppThemeCatalog.IndexOf(AppThemeCatalog.Default.Id);
            theme.SelectedIndex = 0;
            shell.SelectedIndex = Math.Max(0, Array.IndexOf(shellChoices, OperatingSystem.IsWindows() ? "PowerShell" : "bash"));
            font.Text = "Cascadia Mono"; size.Text = "14"; cursorBlink.IsChecked = true;
            terminalBackground.Text = "theme"; terminalOpacity.Text = "100";
            backdrop.SelectedIndex = Math.Max(0, Array.IndexOf(backdropModes, "transparent"));
            tray.IsChecked = true; closeOnExit.SelectedIndex = 0; restore.SelectedIndex = 0;
            confirmClose.IsChecked = true; sidebarTerminals.IsChecked = false;
            replay.IsChecked = true; logging.IsChecked = false; proxy.Text = ""; env.Text = "";
            return Task.CompletedTask;
        });
        return d;
    }
    private async void ProjectSettingsClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        if(Project is not {} project) { return; }
        var d = new FormDialog("项目设置");
        var name = d.Text("项目名称",project.Name); var directory = d.Text("项目目录",project.Directory);
        var favorite = d.Check("收藏，置顶显示",project.IsFavorite);
        var env = d.Text("项目环境变量",FormDialog.FormatEnvironment(project.Environment),"KEY=VALUE，每行一项",true);
        var remove = new Button { Content = "移除项目", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        remove.Click += async (_,_) => await Guard(async () =>
        {
            if(await ConfirmAsync("移除项目","将结束该项目所有工作区的终端进程，目录文件保留。"))
            {
                d.Close(true);
                await RemoveProjectFromListAsync(project);
            }
        });
        d.Fields.Children.Add(remove);
        d.Actions(() =>
        {
            if(string.IsNullOrWhiteSpace(name.Text)) { throw new ArgumentException("请填写名称。"); }
            if(!Directory.Exists(directory.Text)) { throw new DirectoryNotFoundException("项目目录不存在。"); }
            var updated = new ProjectProfile
            {
                Id = project.Id, Name = name.Text.Trim(), Directory = directory.Text!, IsFavorite = favorite.IsChecked == true,
                Environment = FormDialog.ParseEnvironment(env.Text)
            };
            _store.SaveProject(updated);
            _projects[_projects.FindIndex(p => p.Id == project.Id)] = updated;
            return Task.CompletedTask;
        });
        if(await d.ShowDialog<bool>(this)) { RenderNavigation(); await RenderWorkspaceAsync(); await RefreshGitStatusAsync(force: true); }
    });
    private async void ToolsClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        var d = new FormDialog("工具预设",620);
        var picker = d.Select("编辑工具",new[]{"＋ 新建工具"}.Concat(_tools.Select(t => t.Name)));
        var name = d.Text("显示名称"); var exe = d.Text("程序或完整路径", "", "pwsh.exe / claude / codex / 自定义程序");
        var args = d.Text("启动参数 · JSON 数组","[]","[\"--flag\"]");
        var resume = d.Text("历史恢复参数 · JSON 数组", "[]", "预留模板，例如 [\"--continue\"]；重启仍使用原启动参数");
        var env = d.Text("工具环境变量","","KEY=VALUE，每行一项",true);
        picker.SelectionChanged += (_,_) =>
        {
            var t = picker.SelectedIndex > 0 ? _tools[picker.SelectedIndex-1] : null;
            name.Text = t?.Name ?? ""; exe.Text = t?.Executable ?? "";
            resume.Text = JsonSerializer.Serialize(t?.ResumeArguments ?? [], DesktopJsonContext.Instance.ListString);
            args.Text = JsonSerializer.Serialize(t?.Arguments ?? [], DesktopJsonContext.Instance.ListString); env.Text = t is null ? "" : FormDialog.FormatEnvironment(t.Environment);
        };
        var delete = new Button { Content = "删除所选预设", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        delete.Click += async (_,_) => await Guard(() =>
        {
            if(picker.SelectedIndex > 0)
            {
                var tool = _tools[picker.SelectedIndex-1];
                _store.DeleteTool(tool.Id); _tools.Remove(tool); d.Close(true);
            }
            return Task.CompletedTask;
        });
        d.Fields.Children.Add(delete);
        d.Note("预设只描述启动方法；请先自行安装对应 CLI。每个参数分别作为一个 JSON 数组元素填写。");
        d.Actions(() =>
        {
            if(string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(exe.Text)) { throw new ArgumentException("请填写工具名称和程序。"); }
            var existing = picker.SelectedIndex > 0 ? _tools[picker.SelectedIndex-1] : null;
            var updated = new ToolProfile
            {
                Id = existing?.Id ?? Guid.NewGuid().ToString("N"), Name = name.Text.Trim(), Executable = exe.Text.Trim(),
                Arguments = FormDialog.ParseArguments(args.Text), ResumeArguments = FormDialog.ParseArguments(resume.Text), Environment = FormDialog.ParseEnvironment(env.Text),
                Color = existing?.Color ?? "#7C8CFF"
            };
            _store.SaveTool(updated);
            if(existing is null) { _tools.Add(updated); }
            else { _tools[_tools.FindIndex(t => t.Id == existing.Id)] = updated; }
            return Task.CompletedTask;
        });
        await d.ShowDialog<bool>(this);
    });
    private async void TransferClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        var d = new FormDialog("导入 / 导出配置",450);
        d.Note("JSON 包含项目、工具、全局设置及布局。环境变量以原值导出；终端进程和终端输出不在配置包中。");
        var export = new Button { Content = "导出配置到 JSON", Classes = { "flat" } };
        export.Click += async (_,_) => await Guard(async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "导出配置", SuggestedFileName = "termfold.json", DefaultExtension = "json" });
            if(file?.TryGetLocalPath() is {} path) { await _store.ExportAsync(path); Notice("配置已导出。"); d.Close(true); }
        });
        var import = new Button { Content = "从 JSON 合并导入", Classes = { "flat" } };
        import.Click += async (_,_) => await Guard(async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "导入配置", AllowMultiple = false, FileTypeFilter = new[]{ new FilePickerFileType("JSON 配置") { Patterns = new[]{"*.json"} } } });
            if(files.FirstOrDefault()?.TryGetLocalPath() is {} path)
            {
                await _store.ImportAsync(path);
                _projects = _store.LoadProjects().ToList(); _tools = _store.LoadTools().ToList();
                _settings = _store.LoadSettings(); _layout = _store.LoadLayout();
                _sessions = (await _client.ListAsync()).ToList();
                if(_layout.SelectedProjectId is null || !_projects.Any(p => p.Id == _layout.SelectedProjectId))
                    _layout.SelectedProjectId = _projects.FirstOrDefault()?.Id;
                var projectId = _layout.SelectedProjectId;
                if(_layout.SelectedSessionId is not null && !_sessions.Any(s => s.Id == _layout.SelectedSessionId && s.ProjectId == projectId))
                    _layout.SelectedSessionId = null;
                if(_layout.SecondarySessionId is not null && !_sessions.Any(s => s.Id == _layout.SecondarySessionId && s.ProjectId == projectId && s.Id != _layout.SelectedSessionId))
                    _layout.SecondarySessionId = null;
                NormalizePanes();
                SaveLayout();
                await ApplyThemeAsync();
                _workspaceKey = ""; RenderNavigation(); await RenderWorkspaceAsync();
                await RefreshGitStatusAsync(force: true);
                Notice("配置已合并导入。"); d.Close(true);
            }
        });
        d.Fields.Children.Add(export); d.Fields.Children.Add(import); await d.ShowDialog<bool>(this);
    });
    private async void CommandClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        var d = new FormDialog("命令面板",620); var search = d.Text("搜索命令或会话","","输入名称…");
        var list = new StackPanel { Spacing = 4 }; d.Fields.Children.Add(list);
        var actions = new List<(string Title,Func<Task> Run)>
        {
            ("＋ 当前工作区新终端  ·  Ctrl+Shift+T",NewSessionAsync),
            ("＋ 新建工作区  ·  Ctrl+Shift+N",NewWorkspaceAsync),
            ("左右分屏  ·  Alt+Shift++",() => CreateShellAsync("vertical")),
            ("上下分屏  ·  Alt+Shift+-",() => CreateShellAsync("horizontal")),
            ("单屏，保留当前终端",SinglePaneAsync),
            ("重启当前终端",() => Session is {} restartTarget ? RestartSessionAsync(restartTarget.Id) : Task.CompletedTask),
            ("全部重启此工作区",() => WorkspaceLayout.Current(_layout) is {} restartWorkspace ? RestartWorkspaceAsync(restartWorkspace) : Task.CompletedTask),
            ("搜索终端记录  ·  Ctrl+Shift+F",() => { SearchClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("重命名当前终端  ·  F2",RenameSelectedSessionAsync),
            ("关闭当前终端并结束进程  ·  Ctrl+Shift+W",Session is {} closing ? () => CloseSessionAsync(closing.Id) : () => Task.CompletedTask),
            ("在资源管理器中打开当前工作目录  ·  Ctrl+Shift+E",OpenWorkspaceFolderAsync),
            ("切换详情面板  ·  Ctrl+Shift+I",() => { InspectorClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("新建工具会话…",NewToolSessionAsync),
            ("添加项目目录  ·  Ctrl+O",() => { AddProjectClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("添加项目目录",() => { AddProjectClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("工作台设置",() => { SettingsClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("工具预设",() => { ToolsClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("项目设置",() => { ProjectSettingsClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("切换深色 / 浅色",() => { ThemeClick(this,new RoutedEventArgs()); return Task.CompletedTask; }),
            ("收起 / 展开左侧面板  ·  Ctrl+B",() => { ToggleSidebar(); return Task.CompletedTask; }),
            ("筛选项目或会话  ·  Ctrl+F",() => { ShowProjectFilter(true); return Task.CompletedTask; }),
            ("自定义快捷键…",ShowShortcutsDialogAsync),
            ("空闲时重启后台",RestartIdleHostAsync),
            ("退出界面，保留后台会话",() => { Quit(); return Task.CompletedTask; })
        };
        actions.AddRange(_sessions.Select(session => ($"切换会话  ·  {session.Name}",(Func<Task>)(() => SelectSessionAsync(session)))));
        actions.AddRange(_layout.WorkspaceTabs.Select(workspace => ($"切换工作区  ·  {workspace.Name}",(Func<Task>)(() => SelectWorkspaceAsync(workspace)))));
        // Deduplicate identical titles while keeping the richer command first.
        var unique = actions.GroupBy(action => action.Title, StringComparer.Ordinal).Select(group => group.First()).ToList();
        var buttons = new List<Button>();
        var current = 0;
        List<(string Title, Func<Task> Run)> visible = [];

        void Highlight()
        {
            for (var i = 0; i < buttons.Count; i++)
            {
                if (i == current) buttons[i].Classes.Add("active");
                else buttons[i].Classes.Remove("active");
            }
            if (buttons.Count > 0) buttons[current].BringIntoView();
        }
        void Move(int delta)
        {
            if (buttons.Count == 0) return;
            current = (current + delta + buttons.Count) % buttons.Count;
            Highlight();
        }
        void Execute(int index)
        {
            if (index < 0 || index >= buttons.Count) return;
            var action = visible[index].Run;
            d.Close(true);
            _ = Guard(action);
        }

        void Filter()
        {
            var text = (search.Text ?? "").Trim();
            var ranked = unique
                .Select(action => (action, score: text.Length == 0 ? 1
                    : action.Title.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 3
                    : action.Title.Contains(text, StringComparison.OrdinalIgnoreCase) ? 2 : -1))
                .Where(item => item.score > 0)
                .OrderByDescending(item => item.score)
                .ThenBy(item => item.action.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            visible = ranked.Select(item => item.action).ToList();
            current = 0; buttons.Clear(); list.Children.Clear();
            if (visible.Count == 0)
            {
                list.Children.Add(new TextBlock { Text = "没有匹配的命令。", Classes = { "muted" }, Margin = new Thickness(4, 8), FontSize = 12 });
                return;
            }
            foreach (var action in visible)
            {
                var button = new Button { Content = action.Title, Classes = { "flat" } };
                var index = buttons.Count;
                button.Click += (_, _) => Execute(index);
                button.PointerEntered += (_, _) => { current = index; Highlight(); };
                buttons.Add(button); list.Children.Add(button);
            }
            Highlight();
        }

        d.AddHandler(KeyDownEvent, (_, keyEvent) =>
        {
            if (keyEvent.Key == Key.Down) { keyEvent.Handled = true; Move(1); }
            else if (keyEvent.Key == Key.Up) { keyEvent.Handled = true; Move(-1); }
            else if (keyEvent.Key == Key.Enter) { keyEvent.Handled = true; Execute(current); }
        }, RoutingStrategies.Tunnel);
        search.TextChanged += (_, _) => Filter();
        Filter();
        search.Focus();
        await d.ShowDialog<bool>(this);
    });
    private async void DiagnoseClick(object? s,RoutedEventArgs e) => await Guard(async () =>
    {
        var target = C<TextBlock>("DiagnosticText"); target.Text = "正在检查…";
        var exe = Session?.Executable ?? _tools.FirstOrDefault()?.Executable ?? "pwsh.exe";
        var cwd = Session?.WorkingDirectory ?? Project?.Directory ?? Environment.CurrentDirectory;
        var preset = _tools.FirstOrDefault(t => t.Executable == exe) ?? new ToolProfile { Executable = exe };
        var environment = Session?.Launch.Environment ?? EnvironmentResolver.Resolve(_settings,preset,Project);
        var result = await new DiagnosticsService().CheckAsync(preset,cwd,environment);
        target.Text = $"工作目录：{(result.WorkingDirectoryExists ? "存在" : "不存在")}\n程序定位：\n{result.Executable.FullPath ?? result.Executable.Error}\n版本：{result.Version.Version ?? result.Version.Error}\n\n全局代理：{(string.IsNullOrWhiteSpace(_settings.GlobalProxy) ? "未配置" : "已配置")}\n环境覆盖：全局 {_settings.GlobalEnvironment.Count} 项，项目 {Project?.Environment.Count ?? 0} 项。\n新建会话启动失败时，消息栏显示后台返回的具体原因。";
    });
    private async void GitClick(object? s, RoutedEventArgs e) => await RefreshGitStatusAsync(force: true);
    private static async Task<string> RunCommandAsync(string executable,IEnumerable<string> arguments,string cwd,int timeout)
    {
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Directory.Exists(cwd) ? cwd : Environment.CurrentDirectory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach(var arg in arguments) { start.ArgumentList.Add(arg); }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("进程启动失败。");
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        try { await process.WaitForExitAsync(cancellation.Token); }
        catch(OperationCanceledException) { process.Kill(true); return "检查超时。"; }
        var output = (await stdout + "\n" + await stderr).Trim(); return output.Length > 12000 ? output[..12000] + "\n…" : output;
    }
}
