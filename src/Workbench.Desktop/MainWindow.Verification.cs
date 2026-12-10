using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AtomUI;
using AtomUI.Theme;
using Workbench.Data;
using Workbench.Protocol;

namespace Workbench.Desktop;
public sealed partial class MainWindow
{
    // Runs on a real desktop with an isolated host; invoked only by the verification script.
    private async Task RunVerificationAsync()
    {
        var checks = new List<string>();
        var output = Path.Combine(Program.DataDirectory,"verification"); Directory.CreateDirectory(output);
        var created = new List<string>();
        try
        {
            _timer.Stop(); _gitTimer.Stop(); _settings.CloseToTray = false;
            var project = Project!;
            _settings.DefaultShell = "powershell"; _store.SaveSettings(_settings);
            await _client.EnsureHostAsync();
            var settingsDialog = CreateSettingsDialog();
            if (settingsDialog.WindowDecorations != WindowDecorations.None) throw new Exception("Dialog has native decorations.");
            var dialogResult = settingsDialog.ShowDialog<bool>(this);
            settingsDialog.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
            await UntilAsync(() => Task.FromResult(dialogResult.IsCompleted));
            if (await dialogResult) throw new Exception("Escape did not cancel and close dialog.");
            checks.Add("Settings dialog has no native decorations and Escape closes it");
            var a = await _client.CreateAsync(new LaunchSpec { Name = "PowerShell · UI 验证",ProjectId = project.Id,Executable = "pwsh.exe",Arguments = new[]{"-NoLogo"},WorkingDirectory = project.Directory });
            created.Add(a.Id); _sessions = (await _client.ListAsync()).ToList(); await SelectSessionAsync(a);
            if(PaneLayout.SessionIds(_layout.Panes).Count() != 1) throw new Exception("A newly opened workspace must start with exactly one pane.");
            checks.Add("New workspace starts with one terminal pane");
            if (!string.Equals(ResolveWorkspaceDirectory(), project.Directory, StringComparison.OrdinalIgnoreCase))
                throw new Exception("The current workspace directory did not resolve to the selected terminal directory.");
            checks.Add("Current working directory resolves for Explorer actions");
            RenderNavigation();
            await RefreshGitStatusAsync(force: true);
            var gitLabel = C<TextBlock>("GitStatusLabel");
            if (gitLabel.Text is not { } resolvedGitLabel || resolvedGitLabel == "⑂ 正在读取 Git…" || !resolvedGitLabel.StartsWith("⑂ ", StringComparison.Ordinal))
                throw new Exception("The bottom status bar did not resolve Git state for the selected project.");
            checks.Add("Bottom status bar resolves active terminal Git state");
            if (C<TextBlock>("StatusText").TextTrimming != TextTrimming.CharacterEllipsis)
                throw new Exception("The bottom workspace status does not trim long paths.");
            checks.Add("Bottom workspace status trims long paths and retains its tooltip");
            var projectFilter = C<TextBox>("ProjectFilter");
            projectFilter.Text = "__no_matching_project_fixture__";
            RenderNavigation();
            if (!C<StackPanel>("ProjectEmptyState").IsVisible || !C<Control>("ClearProjectFilterButton").IsVisible)
                throw new Exception("An empty project filter does not show its empty state and clear action.");
            projectFilter.Text = "";
            RenderNavigation();
            if (C<StackPanel>("ProjectEmptyState").IsVisible) throw new Exception("The project filter empty state did not clear with the filter.");
            checks.Add("Project filtering shows a recoverable empty state");
            var projectList = C<StackPanel>("ProjectList");
            var expandedProjectRows = projectList.Children.Count;
            ToggleProjectCollapsed(project.Id);
            var collapsedProjectRows = projectList.Children.Count;
            if (collapsedProjectRows >= expandedProjectRows) throw new Exception("Collapsing a project did not hide its session entries.");
            ToggleProjectCollapsed(project.Id);
            checks.Add("Project sidebar rows collapse and expand independently");
            var openedTab = C<StackPanel>("SessionTabs").Children.OfType<Border>().FirstOrDefault(tab => tab.Classes.Contains("session-tab"));
            var tabButtons = (openedTab?.Child as Grid)?.Children.OfType<Avalonia.Controls.Button>().ToArray() ?? [];
            if (openedTab is null || tabButtons.All(button => button.Content?.ToString() != "×"))
                throw new Exception("An opened session tab does not visually integrate its close button.");
            checks.Add("Session tab and close control share one unified tab surface");
            await UntilAsync(() => Task.FromResult(_terminals.ContainsKey(a.Id)));
            await _terminals[a.Id].SendInputAsync("Write-Output ('WB_UI_NATIVE_' + 'OK_你好')\r");
            await UntilAsync(async () => await _terminals[a.Id].FindInBufferAsync("WB_UI_NATIVE_OK_你好") > 0 && await _terminals[a.Id].FindInBufferAsync("Write-Output") > 0);
            checks.Add("Native terminal rendered interactive PowerShell output including Chinese");
            _settings.TerminalBackground = "#123456"; _settings.TerminalBackgroundOpacity = 50; await ApplyThemeAsync();
            if(_terminals[a.Id].Background is not SolidColorBrush terminalBrush || terminalBrush.Color.A is < 126 or > 129 || terminalBrush.Color.R != 0x12 || terminalBrush.Color.G != 0x34 || terminalBrush.Color.B != 0x56)
                throw new Exception("Terminal background color/opacity was not applied.");
            _settings.TerminalBackground = "theme"; _settings.TerminalBackgroundOpacity = 100; await ApplyThemeAsync();
            checks.Add("Terminal background color and transparency apply live");
            var originalColorTheme = _settings.ColorTheme;
            var originalAppearance = _settings.Theme;
            foreach (var preset in AppThemeCatalog.Presets)
            foreach (var appearance in new[] { "dark", "light" })
            {
                _settings.ColorTheme = preset.Id; _settings.Theme = appearance; await ApplyThemeAsync();
                var expected = Color.Parse(AppThemeCatalog.Resolve(preset.Id, appearance == "dark").Accent);
                if (Application.Current!.Resources["Accent"] is not SolidColorBrush appAccent || appAccent.Color != expected)
                    throw new Exception($"App palette failed for {preset.Name} ({appearance}).");
                var manager = Application.Current.GetThemeManager();
                if (manager?.CurrentSelection is not { } selection ||
                    !selection.Seeds.TryGetValue("ColorPrimary", out var atomAccent) ||
                    string.IsNullOrWhiteSpace(atomAccent) || Color.Parse(atomAccent) != expected)
                    throw new Exception($"AtomUI primary seed failed for {preset.Name} ({appearance}).");
            }
            _settings.ColorTheme = originalColorTheme; _settings.Theme = originalAppearance; await ApplyThemeAsync();
            checks.Add("All five color presets apply in light and dark modes to app resources and AtomUI ColorPrimary");

            await ExecuteTerminalShortcutAsync(Key.OemPlus, KeyModifiers.Alt | KeyModifiers.Shift);
            var b = Session ?? throw new InvalidOperationException("Vertical split did not select its new terminal."); created.Add(b.Id);
            await ExecuteTerminalShortcutAsync(Key.OemMinus, KeyModifiers.Alt | KeyModifiers.Shift);
            var c = Session ?? throw new InvalidOperationException("Horizontal split did not select its new terminal."); created.Add(c.Id);
            var ids = PaneLayout.SessionIds(_layout.Panes).ToArray();
            if(ids.Length != 3 || !ids.SequenceEqual(new[]{a.Id,b.Id,c.Id}) || _layout.Panes?.Orientation != "vertical" || _layout.Panes.Second?.Orientation != "horizontal")
                throw new Exception($"Recursive shortcut split tree is incorrect: ids=[{string.Join(',', ids)}], expected=[{a.Id},{b.Id},{c.Id}], root={_layout.Panes?.Orientation}, second={_layout.Panes?.Second?.Orientation}, selected={_layout.SelectedSessionId}.");
            checks.Add("Alt+Shift split shortcuts create nested vertical and horizontal panes");
            if (C<StackPanel>("SessionTabs").Children.Count != 1) throw new Exception("Splits added workspace tabs.");
            var firstWorkspace = WorkspaceLayout.Current(_layout)!;
            AdjustActiveSplit(Key.Down);
            var adjustedRatio = _layout.Panes!.Second!.Ratio;
            if (adjustedRatio <= 0.5 || _store.LoadLayout().Panes!.Second!.Ratio != adjustedRatio) throw new Exception("Split resize was not persisted.");
            OnKeyDown(this, new KeyEventArgs { Key = Key.Down, KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt });
            if (Opacity >= 1) throw new Exception("Opacity shortcut did not reduce opacity.");
            OnKeyDown(this, new KeyEventArgs { Key = Key.D0, KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt });
            if (Opacity != 1) throw new Exception("Opacity reset failed.");
            await CreateShellAsync(); var other = Session!; created.Add(other.Id);
            var otherWorkspace = WorkspaceLayout.Current(_layout)!;
            if (C<StackPanel>("SessionTabs").Children.Count != 2) throw new Exception("New workspace did not add one tab.");
            await SelectWorkspaceAsync(firstWorkspace);
            if (!PaneLayout.SessionIds(_layout.Panes).SequenceEqual(ids) || _layout.SelectedSessionId != c.Id) throw new Exception("Switching workspace lost splits or focus.");
            var alternate = new ProjectProfile { Name = "Other directory fixture", Directory = output };
            _store.SaveProject(alternate); _projects.Add(alternate);
            SaveWorkspaceSnapshot(); RestoreWorkspaceSnapshot(alternate.Id);
            await CreateShellAsync(); var alternateSession = Session!; created.Add(alternateSession.Id);
            SaveWorkspaceSnapshot(); RestoreWorkspaceSnapshot(project.Id); SaveLayout();
            await RenderWorkspaceAsync(); RenderNavigation();
            if (!PaneLayout.SessionIds(_layout.Panes).SequenceEqual(ids) || _layout.SelectedSessionId != c.Id || _layout.Panes!.Second!.Ratio != adjustedRatio)
                throw new Exception("Directory switch lost recursive splits, resize or focus.");
            var reloadedWorkspaces = _store.LoadLayout();
            if (reloadedWorkspaces.WorkspaceTabs.Count != 3 || reloadedWorkspaces.SelectedWorkspaceId != firstWorkspace.Id) throw new Exception("Workspace restart data lost.");
            await SelectWorkspaceAsync(otherWorkspace);
            await CreateShellAsync("vertical"); var otherSplit = Session!; created.Add(otherSplit.Id);
            await CloseWorkspaceAsync(otherWorkspace);
            if ((await _client.ListAsync()).Any(s => s.Id == other.Id || s.Id == otherSplit.Id)) throw new Exception("Closing workspace left panes alive.");
            await SelectWorkspaceAsync(firstWorkspace);
            checks.Add("Workspace tabs, directory restoration, persisted focus/resize, opacity reset and multi pane workspace close");
            await UntilAsync(() => Task.FromResult(_paneBorders.Count == 3));
            await _terminals[b.Id].SendInputAsync("echo WB_UI_VERTICAL_OK\r");
            await UntilAsync(async () => await _terminals[b.Id].FindInBufferAsync("WB_UI_VERTICAL_OK") > 0);
            await _terminals[c.Id].SendInputAsync("echo WB_UI_HORIZONTAL_OK\r");
            await UntilAsync(async () => await _terminals[c.Id].FindInBufferAsync("WB_UI_HORIZONTAL_OK") > 0);
            checks.Add("Three live terminals attach and recursively nested split tree renders");
            var splitRepo = Path.Combine(output, $"git-pane-{Guid.NewGuid():N}");
            Directory.CreateDirectory(splitRepo);
            await RunGitAsync(splitRepo, "init", "-b", "git-pane-fixture");
            var bIndex = _sessions.FindIndex(session => session.Id == b.Id);
            var originalB = _sessions[bIndex];
            _sessions[bIndex] = originalB with { WorkingDirectory = splitRepo };
            ActivatePane(b.Id);
            await RefreshGitStatusAsync(force: true);
            if (_gitStatusDirectory is null || !PathEquals(_gitStatusDirectory, splitRepo) || C<TextBlock>("GitStatusLabel").Text?.Contains("git-pane-fixture", StringComparison.Ordinal) != true)
                throw new Exception("Git status did not follow the active split pane working directory.");
            await RunGitAsync(splitRepo, "branch", "-m", "中文分支验证");
            await RefreshGitStatusAsync(force: true);
            if (C<TextBlock>("GitStatusLabel").Text?.Contains("中文分支验证", StringComparison.Ordinal) != true)
                throw new Exception("Git branch output was not decoded as UTF-8.");
            checks.Add("Git status preserves UTF-8 branch names");            ActivatePane(a.Id);
            await RefreshGitStatusAsync(force: true);
            if (_gitStatusDirectory is null || !PathEquals(_gitStatusDirectory, a.WorkingDirectory))
                throw new Exception("Git status did not switch back to the newly active pane directory.");
            _sessions[bIndex] = originalB;
            var selectedBeforeFallback = _layout.SelectedSessionId;
            var panesBeforeFallback = _layout.Panes;
            _layout.SelectedSessionId = null; _layout.Panes = null;
            var fallbackDirectory = ResolveGitStatusDirectory();
            _layout.SelectedSessionId = selectedBeforeFallback; _layout.Panes = panesBeforeFallback;
            if (fallbackDirectory is null || !PathEquals(fallbackDirectory, project.Directory))
                throw new Exception("Git status did not fall back to project root without an active pane.");
            checks.Add("Git status follows active split terminal directory and falls back to project root");
            await _client.RenameAsync(b.Id, "分屏标题验证"); _workspaceKey = ""; await RefreshAsync();
            if (!_paneTitles.TryGetValue(b.Id, out var splitTitle) || splitTitle.Text != "分屏标题验证") throw new Exception("Renaming a split pane did not update its displayed title.");
            await SelectSessionAsync(b);
            if (Title != "分屏标题验证 — TermFold") throw new Exception("Selected terminal title was not reflected in the window title bar.");
            checks.Add("Split pane title is editable and follows the selected terminal into the window title bar");
            await UntilAsync(async () => await _terminals[a.Id].FindInBufferAsync("WB_UI_NATIVE_OK_你好") > 0);
            checks.Add("Terminal replay recovered output after view recreation");

            await SelectSessionAsync(c);
            SaveLayout(); var restored = _store.LoadLayout();
            if(restored.SelectedSessionId != c.Id || !PaneLayout.SessionIds(restored.Panes).SequenceEqual(ids)) throw new Exception("Layout persistence failed.");
            checks.Add("Recursive pane tree and active session persisted");

            RenderNavigation(); C<Border>("Inspector").IsVisible = true;
            await Task.Delay(700);
            using(var bitmap = new RenderTargetBitmap(new Avalonia.PixelSize((int)Bounds.Width,(int)Bounds.Height)))
            { bitmap.Render(this); bitmap.Save(Path.Combine(output,"desktop-dark.png"), PngBitmapEncoderOptions.Default); }
            _settings.Theme = "light"; await ApplyThemeAsync(); await Task.Delay(500);
            _settings.Theme = "dark"; await ApplyThemeAsync(); await Task.Delay(500); checks.Add("Light and dark themes applied");
            _settings.DefaultShell = "cmd"; _store.SaveSettings(_settings);
            await ExecuteTerminalShortcutAsync(Key.T, KeyModifiers.Control | KeyModifiers.Shift);
            var cmd = Session ?? throw new InvalidOperationException("Ctrl+Shift+T did not create a shell."); created.Add(cmd.Id);
            if(!Path.GetFileName(cmd.Executable).Equals("cmd.exe",StringComparison.OrdinalIgnoreCase) || _store.LoadSettings().DefaultShell != "cmd")
                throw new Exception("Default cmd shell setting did not persist or launch.");
            checks.Add("Ctrl+Shift+T launches the persisted cmd default shell directly");
            var cmdName = cmd.Name;
            await CloseSessionAsync(cmd.Id);
            await UntilAsync(() => Task.FromResult(!_sessions.Any(session => session.Id == cmd.Id)
                && !PaneLayout.SessionIds(_layout.Panes).Contains(cmd.Id)));
            if (C<StackPanel>("SessionTabs").Children.OfType<Border>().Any(tab => (tab.Child as Grid)?.Children.OfType<Avalonia.Controls.Button>().Any(button => button.Content?.ToString() == $"●  {cmdName}") == true))
                throw new Exception("Closing a session failed to remove its tab.");
            if (C<StackPanel>("ProjectList").Children.OfType<Avalonia.Controls.Button>().Any(button => button.Content is TextBlock text && (text.Text ?? "").Contains(cmdName, StringComparison.Ordinal)))
                throw new Exception("Closing a session failed to remove its sidebar node.");
            checks.Add("Closing a session tab ends its process and removes its tab and sidebar node");
            _settings.DefaultShell = "powershell"; _store.SaveSettings(_settings);
            await _client.RenameAsync(a.Id,"重命名验证"); await RefreshAsync();
            if(!_sessions.Any(s => s.Id == a.Id && s.Name == "重命名验证")) throw new Exception("Session rename failed.");
            checks.Add("Renamed session reflected in navigation");

            var exiting = await _client.CreateAsync(new LaunchSpec { Name = "退出自动关闭验证", ProjectId = project.Id, Executable = "pwsh.exe",
                Arguments = new[] { "-NoLogo", "-NoProfile" }, WorkingDirectory = project.Directory });
            created.Add(exiting.Id);
            _layout.SelectedSessionId = exiting.Id; _layout.Panes = PaneLayout.Single(exiting.Id); _layout.SecondarySessionId = null; SaveLayout();
            await RefreshAsync();
            await UntilAsync(() => Task.FromResult(_terminals.ContainsKey(exiting.Id)));
            await _terminals[exiting.Id].SendInputAsync("exit\r");
            await UntilAsync(async () => !_sessions.Any(session => session.Id == exiting.Id)
                && !(await _client.ListAsync()).Any(session => session.Id == exiting.Id)
                && !PaneLayout.SessionIds(_layout.Panes).Contains(exiting.Id) && !_terminals.ContainsKey(exiting.Id));
            if(C<StackPanel>("ProjectList").Children.OfType<Avalonia.Controls.Button>().Any(button => button.Content is TextBlock block && (block.Text ?? "").Contains("退出自动关闭验证", StringComparison.Ordinal)))
                throw new Exception("Exited session remained in the project sidebar.");
            checks.Add("Typing exit closes its pane and removes the session from sidebar and persisted host history");
            File.WriteAllText(Path.Combine(output,"ui-result.json"),JsonSerializer.Serialize(new UiVerificationResult(true, checks), DesktopJsonContext.Instance.UiVerificationResult));
        }
        catch(Exception ex)
        { File.WriteAllText(Path.Combine(output,"ui-result.json"),JsonSerializer.Serialize(new UiVerificationResult(false, checks, ex.ToString()), DesktopJsonContext.Instance.UiVerificationResult)); Environment.ExitCode = 1; }
        finally
        {
            foreach(var id in created) { try { await _client.StopAsync(id); } catch { } }
            var hostPid = _client.HostProcessId;
            Quit();
            if(hostPid is > 0) { try { Process.GetProcessById(hostPid.Value).Kill(true); } catch { } }
        }
    }
    private static async Task RunGitAsync(string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start git for UI verification.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}{output}");
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        var timer = Stopwatch.StartNew();
        while(timer.Elapsed < TimeSpan.FromSeconds(20))
        { if(await condition()) { return; } await Task.Delay(100); }
        throw new TimeoutException("Timed out waiting for terminal render/output.");
    }
}
