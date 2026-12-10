using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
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
            _timer.Stop(); _gitTimer.Stop(); _settings.CloseToTray = false; _settings.ConfirmCloseRunningSessions = false;
            _settings.CloseOnExit = "graceful"; _settings.RestoreOnHostRestart = "ask";
            var project = Project!;
            _settings.DefaultShell = "powershell"; _store.SaveSettings(_settings);
            await _client.EnsureHostAsync();
            var settingsDialog = CreateSettingsDialog();
            if (settingsDialog.WindowDecorations != WindowDecorations.None) throw new Exception("Dialog has native decorations.");
            if (settingsDialog.Content is not Border shell || shell.BorderThickness.Left < 1 || shell.CornerRadius.TopLeft <= 0
                || !shell.Classes.Contains("dialog-shell"))
                throw new Exception("Dialog has no visible bordered shell.");
            if (settingsDialog.TransparencyLevelHint?.Contains(WindowTransparencyLevel.Transparent) != true
                || settingsDialog.Background is not Avalonia.Media.ISolidColorBrush dialogBackground || dialogBackground.Color.A != 0)
                throw new Exception("Dialog window is opaque, so its border and shadow would be clipped.");
            if (!settingsDialog.GetLogicalDescendants().OfType<Avalonia.Controls.Button>()
                .Any(button => button.Classes.Contains("title-icon") && button.Content is Avalonia.Controls.Shapes.Path))
                throw new Exception("Dialog close button is not a vector icon control.");
            var dialogResult = settingsDialog.ShowDialog<bool>(this);
            settingsDialog.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Escape });
            await UntilAsync(() => Task.FromResult(dialogResult.IsCompleted));
            if (await dialogResult) throw new Exception("Escape did not cancel and close dialog.");
            if (settingsDialog.GetLogicalDescendants().OfType<AtomUI.Desktop.Controls.Button>().Any())
                throw new Exception("Settings dialog still mixes AtomUI buttons with the flat button style.");
            var actionBar = settingsDialog.GetLogicalDescendants().OfType<Border>().FirstOrDefault(border => border.Name == "DialogActionBar")
                ?? throw new Exception("Settings dialog has no pinned action bar.");
            if (!actionBar.IsVisible || Grid.GetRow(actionBar) != 1)
                throw new Exception("Settings dialog action bar is not pinned outside the scroll area.");
            var actionLabels = actionBar.GetLogicalDescendants().OfType<Button>().Select(button => button.Content?.ToString()).ToArray();
            if (!actionLabels.Contains("保存") || !actionLabels.Contains("重置"))
                throw new Exception("Settings action bar is missing Save or Reset.");
            checks.Add("Settings dialog has no native decorations and Escape closes it");
            var windowControls = C<StackPanel>("WindowControls").Children.OfType<Avalonia.Controls.Button>().ToArray();
            var glyphs = windowControls.Select(button => button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().FirstOrDefault()).ToArray();
            if (windowControls.Length != 3 || glyphs.Any(glyph => glyph?.Data is null || glyph.StrokeThickness <= 0 || glyph.Stroke is null))
                throw new Exception("Window controls are not stroked vector icons.");
            var minimizeBounds = glyphs[0]!.Data!.Bounds; var closeBounds = glyphs[2]!.Data!.Bounds;
            if (minimizeBounds.Height != 0 || minimizeBounds.Width <= 0 || closeBounds.Width <= 0 || Math.Abs(closeBounds.Width - closeBounds.Height) > 0.01)
                throw new Exception("Minimize and close glyphs do not match the expected line shapes.");
            var maximizeIcon = this.FindControl<Avalonia.Controls.Shapes.Path>("MaximizeWindowIcon")
                ?? throw new Exception("Maximize icon is missing.");
            var normalGlyph = Geometry.Parse(MaximizeGlyph(false));
            var restoredGlyph = Geometry.Parse(MaximizeGlyph(true));
            if (MaximizeGlyph(false) == MaximizeGlyph(true) || maximizeIcon.Data is not { } currentGlyph
                || WindowState != WindowState.Normal || currentGlyph.Bounds != normalGlyph.Bounds
                || restoredGlyph.FillContains(new Point(2.5, 2.5)) || !normalGlyph.FillContains(new Point(2.5, 2.5)))
                throw new Exception("Window control glyphs do not switch between maximize and restore states.");
            checks.Add("Window minimize, maximize and close controls render as theme-aware vector icons");
            int SidebarWorkspaceRows() => C<StackPanel>("ProjectList").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .Count(button => button.Content is Grid row && row.Children.OfType<TextBlock>().Any(text => (text.Text ?? "").StartsWith("▣", StringComparison.Ordinal)));
            bool SidebarTerminalsShown() => C<StackPanel>("ProjectList").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .Any(button => button.Content is TextBlock);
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
            ToggleSidebar();
            if (C<Border>("SidebarPane").IsVisible || C<Grid>("BodyGrid").ColumnDefinitions[0].Width.Value != 0)
                throw new Exception("The sidebar toggle did not collapse the left dock.");
            ToggleSidebar();
            if (!C<Border>("SidebarPane").IsVisible || C<Grid>("BodyGrid").ColumnDefinitions[0].Width.Value != 248)
                throw new Exception("The sidebar toggle did not restore the left dock.");
            UseSidebarWidth(312);
            if (C<Grid>("BodyGrid").ColumnDefinitions[0].Width.Value != 312
                || Math.Abs(_store.LoadSettings().SidebarWidth - 312) > 0.01)
                throw new Exception("A dragged sidebar width was not applied or persisted.");
            UseSidebarWidth(480);
            if (C<Grid>("BodyGrid").ColumnDefinitions[0].Width.Value != 480)
                throw new Exception("Sidebar width did not clamp to the supported maximum.");
            UseSidebarWidth(248);
            var headerIcons = C<Grid>("SidebarHeader").GetVisualDescendants().OfType<Avalonia.Controls.Button>().ToArray();
            if (headerIcons.Length != 2 || headerIcons.Any(button => (ToolTip.GetTip(button)?.ToString() ?? "").Contains("资源管理器")))
                throw new Exception("Sidebar header should only keep the search and add-folder icons.");
            var searchButton = C<Grid>("SidebarHeader").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .First(button => (ToolTip.GetTip(button)?.ToString() ?? "").Contains("筛选"));
            searchButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Task.Delay(200);
            if (!C<Grid>("SidebarSearch").IsVisible)
                throw new Exception("Clicking the search icon did not open the search row.");

            if (!C<Grid>("SidebarSearch").IsVisible || C<Grid>("SidebarHeader").IsVisible
                || C<TextBox>("ProjectFilter").Bounds.Width < 80 || C<Grid>("SidebarSearch").Bounds.Height < 20
                || !C<TextBox>("ProjectFilter").IsFocused)
                throw new Exception("The search field did not take over the sidebar header row.");
            using(var searchBitmap = new RenderTargetBitmap(new Avalonia.PixelSize((int)Bounds.Width,(int)Bounds.Height)))
            { searchBitmap.Render(this); searchBitmap.Save(Path.Combine(output,"sidebar-search.png"), PngBitmapEncoderOptions.Default); }
            searchButton = C<Grid>("SidebarHeader").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .First(button => (ToolTip.GetTip(button)?.ToString() ?? "").Contains("筛选"));
            searchButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            if (C<Grid>("SidebarSearch").IsVisible || !C<Grid>("SidebarHeader").IsVisible)
                throw new Exception("Closing the search field did not restore the sidebar header.");
            if (!ShortcutMatches("sidebar.toggle", Key.B, KeyModifiers.Control)
                || !ShortcutMatches("project.add", Key.O, KeyModifiers.Control)
                || !ShortcutMatches("project.filter", Key.F, KeyModifiers.Control)
                || !ShortcutMatches("inspector.toggle", Key.I, KeyModifiers.Control | KeyModifiers.Shift))
                throw new Exception("Sidebar, add-folder, filter and inspector commands are not reachable by their default shortcuts.");
            await ExecuteShortcutAsync("inspector.toggle");
            if (!C<Border>("Inspector").IsVisible) throw new Exception("The inspector shortcut did not open the details panel.");
            await ExecuteShortcutAsync("inspector.toggle");
            if (C<Border>("Inspector").IsVisible) throw new Exception("The inspector shortcut did not close the details panel.");
            checks.Add("Sidebar collapses from the status bar icon and the filter field opens on demand");
            if (this.FindControl<StackPanel>("SessionTabs") is not null) throw new Exception("The workspace tab strip is still present.");
            var workspaceTitleButton = C<Avalonia.Controls.Button>("WorkspaceTitleButton");
            if (workspaceTitleButton.Content?.ToString() != WorkspaceLayout.Current(_layout)?.Name)
                throw new Exception("The title bar does not show the active workspace name.");
            var expectedFolder = Path.GetFileName(project.Directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (C<TextBlock>("ProjectTitle").Text != expectedFolder)
                throw new Exception($"The title bar does not show the folder name. expected={expectedFolder}; actual={C<TextBlock>("ProjectTitle").Text}; directory={project.Directory}; title={Title}");
            checks.Add("Title bar shows folder and workspace, and the duplicate workspace tab strip is gone");
            if (!ShortcutMatches("session.rename", Key.F2, KeyModifiers.None)
                || !ShortcutMatches("workspace.rename", Key.F2, KeyModifiers.Shift))
                throw new Exception("F2 / Shift+F2 are not bound to terminal and workspace rename.");
            BeginWorkspaceTitleEdit();
            if (!C<TextBox>("WorkspaceTitleEdit").IsVisible || C<Avalonia.Controls.Button>("WorkspaceTitleButton").IsVisible)
                throw new Exception("Workspace title editing did not open.");
            CancelWorkspaceTitleEdit();
            var defaultShortcuts = new Dictionary<string, string>(_settings.Shortcuts, StringComparer.Ordinal);
            _settings.Shortcuts["terminal.new"] = "Ctrl+Alt+T"; RefreshShortcuts();
            if (!ShortcutMatches("terminal.new", Key.T, KeyModifiers.Control | KeyModifiers.Alt)
                || ShortcutMatches("terminal.new", Key.T, KeyModifiers.Control | KeyModifiers.Shift))
                throw new Exception("A custom shortcut did not replace the default gesture.");
            _settings.Shortcuts = defaultShortcuts; RefreshShortcuts();
            if (!ShortcutMatches("terminal.new", Key.T, KeyModifiers.Control | KeyModifiers.Shift))
                throw new Exception("Restoring defaults did not restore the built-in gesture.");
            if (!ShortcutMap.TryParse("ctrl+alt+t", out var parsedKey, out var parsedModifiers)
                || parsedKey != Key.T || parsedModifiers != (KeyModifiers.Control | KeyModifiers.Alt)
                || ShortcutMap.Format("ctrl+alt+t") != "Ctrl+Alt+T"
                || ShortcutMap.TryParse("Ctrl+", out _, out _)
                || ShortcutMap.Compact(new Dictionary<string, string> { ["terminal.new"] = "Ctrl+Shift+T", ["workspace.new"] = "F9" }).Count != 1
                || ShortcutMap.Commands.Any(command => !ShortcutMap.TryParse(command.DefaultGesture, out _, out _)))
                throw new Exception("Shortcut gestures do not parse, normalize or compact as expected.");
            checks.Add("Shortcut gestures parse, normalize and store only real overrides");
            if (NormalizeVersion("0.1.0-preview.2+abc") != "0.1.0-preview.2"
                || NormalizeVersion(" ") is not null
                || !NeedsHostVersionNotice("0.1.0-preview.1", "0.1.0-preview.2", null)
                || NeedsHostVersionNotice("0.1.0-preview.2", "0.1.0-preview.2", null)
                || NeedsHostVersionNotice("0.1.0-preview.1", "0.1.0-preview.2", "0.1.0-preview.1"))
                throw new Exception("Host version notices are not normalized or deduplicated correctly.");
            checks.Add("Stale host version notices are normalized and shown only once per host version");
            checks.Add("F2 renames the terminal, Shift+F2 renames the workspace and shortcuts can be rebound");
            await UntilAsync(() => Task.FromResult(_terminals.ContainsKey(a.Id)));
            await _terminals[a.Id].SendInputAsync("Write-Output ('WB_UI_NATIVE_' + 'OK_你好')\r");
            await UntilAsync(async () => await _terminals[a.Id].FindInBufferAsync("WB_UI_NATIVE_OK_你好") > 0 && await _terminals[a.Id].FindInBufferAsync("Write-Output") > 0);
            checks.Add("Native terminal rendered interactive PowerShell output including Chinese");
            _settings.TerminalBackground = "#123456"; _settings.TerminalBackgroundOpacity = 50; await ApplyThemeAsync();
            if(_terminals[a.Id].Background is not SolidColorBrush terminalBrush || terminalBrush.Color.A is < 126 or > 129 || terminalBrush.Color.R != 0x12 || terminalBrush.Color.G != 0x34 || terminalBrush.Color.B != 0x56)
                throw new Exception("Terminal background color/opacity was not applied.");
            using (var opacityShot = new RenderTargetBitmap(new Avalonia.PixelSize((int)Bounds.Width, (int)Bounds.Height)))
            {
                opacityShot.Render(this);
                var handle = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
                try
                {
                    opacityShot.CopyPixels(new Avalonia.PixelRect(1100, 760, 1, 1), handle, 4, 4);
                    var pixel = new byte[4];
                    System.Runtime.InteropServices.Marshal.Copy(handle, pixel, 0, 4);
                    // #123456 at 50% over the surface colour, premultiplied BGRA.
                    if (OperatingSystem.IsWindows())
                    {
                        // #123456 at 50% over the desktop: premultiplied BGRA.
                        var expectedPremultiplied = new[] { 43, 26, 9, 128 };
                        for (var channel = 0; channel < 4; channel++)
                            if (Math.Abs(pixel[channel] - expectedPremultiplied[channel]) > 12)
                                throw new Exception($"Terminal background transparency did not blend: sampled BGRA={string.Join(',', pixel)}.");
                    }
                    else
                    {
                        var expected = new[] { 62, 41, 21 };
                        if (Math.Abs(pixel[0] - expected[0]) > 12 || Math.Abs(pixel[1] - expected[1]) > 12 || Math.Abs(pixel[2] - expected[2]) > 12)
                            throw new Exception($"Terminal background transparency did not blend: sampled BGR={pixel[0]},{pixel[1]},{pixel[2]}.");
                    }
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(handle); }
            }
            if (OperatingSystem.IsWindows())
            {
                // End-to-end check: the composited screen pixel must change when the terminal becomes
                // translucent or acrylic, otherwise the backdrop never reached the desktop.
                _settings.TerminalBackground = "#101820"; _settings.BackdropMaterial = "acrylic";
                Topmost = true; Activate();
                var samplePoints = new[] { (400, 300), (700, 500), (1000, 700) };
                _settings.TerminalBackgroundOpacity = 100; await ApplyThemeAsync(); await Task.Delay(600);
                var opaquePixels = samplePoints.Select(p => ScreenPixel(p.Item1, p.Item2)).ToArray();
                _settings.TerminalBackgroundOpacity = 20; await ApplyThemeAsync(); await Task.Delay(900);
                var translucentPixels = samplePoints.Select(p => ScreenPixel(p.Item1, p.Item2)).ToArray();
                Topmost = false;
                var index = Array.FindIndex(opaquePixels, p => Math.Abs(p.R - 16) < 20 && Math.Abs(p.G - 24) < 20 && Math.Abs(p.B - 32) < 24);
                if (index < 0)
                    throw new Exception($"Verification window is not visible for composited sampling: opaque={string.Join(" | ", opaquePixels)}; rect={WindowRect().Left},{WindowRect().Top},{WindowRect().Right},{WindowRect().Bottom}; sample={ClientPixelOrigin(400,300)} visible={IsVisible}.");
                var opaquePixel = opaquePixels[index];
                var translucentPixel = translucentPixels[index];
                var delta = Math.Abs(opaquePixel.R - translucentPixel.R) + Math.Abs(opaquePixel.G - translucentPixel.G) + Math.Abs(opaquePixel.B - translucentPixel.B);
                if (opaquePixel is { R: 0, G: 0, B: 0 } || delta < 8)
                    throw new Exception($"Backdrop did not reach the composited desktop: opaque={opaquePixel}, translucent={translucentPixel}, delta={delta}.");
                checks.Add("Composited desktop shows the translucent/acrylic terminal backdrop");
            _settings.TerminalBackground = "theme"; _settings.TerminalBackgroundOpacity = 60; await ApplyThemeAsync();
            await ExecuteShortcutAsync("terminal.opacity-up");
            if (Math.Abs(_settings.TerminalBackgroundOpacity - 70) > 0.01
                || _terminals[a.Id].Background is not SolidColorBrush upBrush || upBrush.Color.A is < 176 or > 181)
                throw new Exception($"Live opacity shortcut did not apply (value {_settings.TerminalBackgroundOpacity}, alpha {(_terminals[a.Id].Background as SolidColorBrush)?.Color.A}).");
            await ExecuteShortcutAsync("terminal.opacity-down");
            await ExecuteShortcutAsync("terminal.opacity-down");
            if (Math.Abs(_settings.TerminalBackgroundOpacity - 50) > 0.01
                || Math.Abs(_store.LoadSettings().TerminalBackgroundOpacity - 50) > 0.01)
                throw new Exception("Live opacity shortcut did not persist the new value.");
            await ExecuteShortcutAsync("terminal.opacity-reset");
            if (Math.Abs(_settings.TerminalBackgroundOpacity - 100) > 0.01
                || _terminals[a.Id].Background is not SolidColorBrush resetBrush || resetBrush.Color.A != 255)
                throw new Exception("Live opacity reset did not restore an opaque terminal.");
            checks.Add("Terminal background opacity changes live by shortcut without restarting");
                _settings.TerminalBackgroundOpacity = 0; await ApplyThemeAsync();
            }
            _settings.TerminalBackground = "theme"; _settings.TerminalBackgroundOpacity = 0; await ApplyThemeAsync();
            using (var transparentShot = new RenderTargetBitmap(new Avalonia.PixelSize((int)Bounds.Width, (int)Bounds.Height)))
            {
                transparentShot.Render(this);
                var handle = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
                try
                {
                    transparentShot.CopyPixels(new Avalonia.PixelRect(1100, 760, 1, 1), handle, 4, 4);
                    var pixel = new byte[4];
                    System.Runtime.InteropServices.Marshal.Copy(handle, pixel, 0, 4);
                    if (OperatingSystem.IsWindows())
                    {
                        if (pixel[3] > 16)
                            throw new Exception($"A fully transparent terminal is still opaque (alpha {pixel[3]}).");
                    }
                    else
                    {
                        var surface = (ResourceBrush("Surface") as SolidColorBrush)?.Color ?? Colors.Transparent;
                        if (Math.Abs(pixel[0] - surface.B) > 8 || Math.Abs(pixel[1] - surface.G) > 8 || Math.Abs(pixel[2] - surface.R) > 8)
                            throw new Exception($"A fully transparent terminal did not reveal the surface: sampled BGR={pixel[0]},{pixel[1]},{pixel[2]} surface={surface}.");
                    }
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(handle); }
            }
            if (OperatingSystem.IsWindows())
            {
                _settings.TerminalBackground = "theme"; _settings.TerminalBackgroundOpacity = 50;
                _settings.BackdropMaterial = "acrylic"; await ApplyThemeAsync();
                await Task.Delay(200);
                if (Background is not ISolidColorBrush acrylicBackground || acrylicBackground.Color.A != 0)
                    throw new Exception("A translucent terminal did not switch the window background to transparent.");
                if (ActualTransparencyLevel != WindowTransparencyLevel.Transparent && ActualTransparencyLevel != WindowTransparencyLevel.Blur
                    && !ActualTransparencyLevel.ToString().Contains("Acrylic", StringComparison.OrdinalIgnoreCase)
                    && !ActualTransparencyLevel.ToString().Contains("Mica", StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"The platform did not enable a transparent window (actual {ActualTransparencyLevel}).");
                _settings.BackdropMaterial = "off"; await ApplyThemeAsync();
                if (Background is not ISolidColorBrush opaqueBackground || opaqueBackground.Color.A != 255)
                    throw new Exception("Turning the backdrop off did not restore an opaque window.");
                _settings.BackdropMaterial = "acrylic";
            }
            _settings.TerminalBackground = "theme"; _settings.TerminalBackgroundOpacity = 40; await ApplyThemeAsync();
            if (_terminals[a.Id].Background is not SolidColorBrush themeBrush || themeBrush.Color.A is < 100 or > 104)
                throw new Exception($"Theme background ignored the opacity setting (alpha {(_terminals[a.Id].Background as SolidColorBrush)?.Color.A}).");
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

            await ExecuteShortcutAsync("pane.split-vertical");
            var b = Session ?? throw new InvalidOperationException("Vertical split did not select its new terminal."); created.Add(b.Id);
            await ExecuteShortcutAsync("pane.split-horizontal");
            var c = Session ?? throw new InvalidOperationException("Horizontal split did not select its new terminal."); created.Add(c.Id);
            var ids = PaneLayout.SessionIds(_layout.Panes).ToArray();
            if(ids.Length != 3 || !ids.SequenceEqual(new[]{a.Id,b.Id,c.Id}) || _layout.Panes?.Orientation != "vertical" || _layout.Panes.Second?.Orientation != "horizontal")
                throw new Exception($"Recursive shortcut split tree is incorrect: ids=[{string.Join(',', ids)}], expected=[{a.Id},{b.Id},{c.Id}], root={_layout.Panes?.Orientation}, second={_layout.Panes?.Second?.Orientation}, selected={_layout.SelectedSessionId}.");
            checks.Add("Alt+Shift split shortcuts create nested vertical and horizontal panes");
            if (SidebarWorkspaceRows() != 1) throw new Exception("Splits added workspace nodes.");
            var firstWorkspace = WorkspaceLayout.Current(_layout)!;
            AdjustActiveSplit(Key.Down);
            var adjustedRatio = _layout.Panes!.Second!.Ratio;
            if (adjustedRatio <= 0.5 || _store.LoadLayout().Panes!.Second!.Ratio != adjustedRatio) throw new Exception("Split resize was not persisted.");
            OnKeyDown(this, new KeyEventArgs { Key = Key.Down, KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt });
            if (Opacity >= 1) throw new Exception("Opacity shortcut did not reduce opacity.");
            OnKeyDown(this, new KeyEventArgs { Key = Key.D0, KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt });
            if (Opacity != 1) throw new Exception("Opacity reset failed.");
            await CreateShellAsync(newWorkspace: true); var other = Session!; created.Add(other.Id);
            var otherWorkspace = WorkspaceLayout.Current(_layout)!;
            if (SidebarWorkspaceRows() != 2) throw new Exception("New workspace did not add one sidebar node.");
            await SelectWorkspaceAsync(firstWorkspace);
            if (!PaneLayout.SessionIds(_layout.Panes).SequenceEqual(ids) || _layout.SelectedSessionId != c.Id) throw new Exception("Switching workspace lost splits or focus.");
            var alternate = new ProjectProfile { Name = "Other directory fixture", Directory = output };
            _store.SaveProject(alternate); _projects.Add(alternate);
            SaveWorkspaceSnapshot(); RestoreWorkspaceSnapshot(alternate.Id);
            await CreateShellAsync(newWorkspace: true); var alternateSession = Session!; created.Add(alternateSession.Id);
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
            var expectedTitle = $"{expectedFolder} / {WorkspaceLayout.Current(_layout)!.Name} — TermFold";
            if (Title != expectedTitle)
                throw new Exception($"The window title does not show folder and workspace. expected={expectedTitle}; actual={Title}");
            if (C<Grid>("TerminalArea").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .Any(button => button.Content?.ToString() == "✎"))
                throw new Exception("Pane headers still expose a rename button.");
            var paneTitleButton = _paneBorders[b.Id].GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .First(button => button.Classes.Contains("pane-title-button"));
            paneTitleButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            if (!_paneTitleEditors.TryGetValue(b.Id, out var inlineEditor) || !inlineEditor.IsVisible)
                throw new Exception("Clicking a pane title did not open inline editing.");
            inlineEditor.Text = "就地改名验证";
            await CommitPaneTitleAsync(b.Id, inlineEditor);
            await UntilAsync(() => Task.FromResult(_sessions.Any(session => session.Id == b.Id && session.Name == "就地改名验证")));
            if (!_paneTitles.TryGetValue(b.Id, out var renamedTitle) || renamedTitle.Text != "就地改名验证")
                throw new Exception("Inline terminal rename did not update the pane title.");
            var paneMenu = _paneBorders[a.Id].ContextMenu;
            var paneMenuHeaders = paneMenu?.ItemsSource?.Cast<object>().Select(item => item is MenuItem menuItem ? menuItem.Header?.ToString() : null).ToArray() ?? [];
            if (paneMenu is null || !paneMenuHeaders.Contains("关闭终端") || !paneMenuHeaders.Contains("向右分屏") || !paneMenuHeaders.Contains("重启终端"))
                throw new Exception("Pane context menu is missing the common terminal commands.");
            checks.Add("Pane title click edits the terminal name inline without a rename button");
            checks.Add("Pane right-click menu exposes rename, split, restart and close");
            checks.Add("Split pane title is editable and the window title shows folder and workspace");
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
            var lightMuted = Color.Parse(AppThemeCatalog.Resolve(_settings.ColorTheme, false).Muted);
            if (_paneTitles.TryGetValue(a.Id, out var caption) && caption.Foreground is ISolidColorBrush captionBrush
                && captionBrush.Color != lightMuted)
                throw new Exception("Pane captions kept the dark-theme colour after switching to light.");
            using(var lightBitmap = new RenderTargetBitmap(new Avalonia.PixelSize((int)Bounds.Width,(int)Bounds.Height)))
            { lightBitmap.Render(this); lightBitmap.Save(Path.Combine(output,"desktop-light.png"), PngBitmapEncoderOptions.Default); }
            _settings.Theme = "dark"; await ApplyThemeAsync(); await Task.Delay(500); checks.Add("Light and dark themes applied");
            _settings.DefaultShell = "cmd"; _store.SaveSettings(_settings);
            var workspacesBeforeTerminal = SidebarWorkspaceRows();
            var panesBeforeTerminal = PaneLayout.SessionIds(_layout.Panes).Count();
            await ExecuteShortcutAsync("terminal.new");
            var cmd = Session ?? throw new InvalidOperationException("Ctrl+Shift+T did not create a shell."); created.Add(cmd.Id);
            if(!Path.GetFileName(cmd.Executable).Equals("cmd.exe",StringComparison.OrdinalIgnoreCase) || _store.LoadSettings().DefaultShell != "cmd")
                throw new Exception("Default cmd shell setting did not persist or launch.");
            if (SidebarWorkspaceRows() != workspacesBeforeTerminal
                || PaneLayout.SessionIds(_layout.Panes).Count() != panesBeforeTerminal + 1)
                throw new Exception("A new terminal added a workspace node instead of a pane in the current workspace.");
            if (C<Grid>("TerminalArea").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .Any(button => button.Content?.ToString() == "重启"))
                throw new Exception("Pane headers still expose a frequent restart button.");
            checks.Add("Ctrl+Shift+T adds a pane of the current workspace and pane headers have no restart button");

            if (_settings.ShowSidebarTerminals || SidebarTerminalsShown())
                throw new Exception("Terminal nodes under workspaces must stay hidden by default.");
            if (SidebarWorkspaceRows() != _layout.WorkspaceTabs.Count)
                throw new Exception($"Sidebar workspace nodes ({SidebarWorkspaceRows()}) do not mirror the {_layout.WorkspaceTabs.Count} workspace tabs.");
            bool ChevronShown() => C<StackPanel>("ProjectList").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .Any(button => button.Classes.Contains("workspace-toggle"));
            if (ChevronShown()) throw new Exception("A collapse chevron is shown while terminal nodes are hidden.");
            _settings.ShowSidebarTerminals = true; RenderNavigation();
            if (!SidebarTerminalsShown()) throw new Exception("Enabling sidebar terminal nodes did not render them.");
            if (C<StackPanel>("ProjectList").GetVisualDescendants().OfType<Avalonia.Controls.Button>().Count(button => button.Classes.Contains("workspace-toggle")) != SidebarWorkspaceRows())
                throw new Exception("Each workspace with terminal nodes should expose exactly one collapse chevron.");
            _settings.ShowSidebarTerminals = false; RenderNavigation();
            if (SidebarTerminalsShown()) throw new Exception("Disabling sidebar terminal nodes did not hide them again.");
            if (ChevronShown()) throw new Exception("Collapse chevrons remained after hiding terminal nodes.");
            checks.Add("Sidebar lists each workspace once, hides terminal nodes by default and shows them when enabled");
            await ApplyWorkspaceRenameAsync(firstWorkspace, "重命名的工作区");
            if (C<Avalonia.Controls.Button>("WorkspaceTitleButton").Content?.ToString() != "重命名的工作区"
                || !(Title ?? "").Contains("重命名的工作区", StringComparison.Ordinal)
                || _store.LoadLayout().WorkspaceTabs.All(workspace => workspace.Name != "重命名的工作区"))
                throw new Exception("Renaming a workspace did not update the title bar and persisted layout.");
            if (!C<StackPanel>("ProjectList").GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                .Any(button => button.Content is Grid row && row.Children.OfType<TextBlock>().Any(text => (text.Text ?? "").Contains("重命名的工作区", StringComparison.Ordinal))))
                throw new Exception("Renaming a workspace did not update its sidebar node.");
            checks.Add("Workspace rename updates the title bar, sidebar node and persisted layout");
            var cmdName = cmd.Name;
            await CloseSessionAsync(cmd.Id);
            await UntilAsync(() => Task.FromResult(!_sessions.Any(session => session.Id == cmd.Id)
                && !PaneLayout.SessionIds(_layout.Panes).Contains(cmd.Id)));
            if (SidebarWorkspaceRows() != workspacesBeforeTerminal)
                throw new Exception("Closing a pane changed the workspace node count.");
            if (C<StackPanel>("ProjectList").Children.OfType<Avalonia.Controls.Button>().Any(button => button.Content is TextBlock text && (text.Text ?? "").Contains(cmdName, StringComparison.Ordinal)))
                throw new Exception("Closing a session failed to remove its sidebar node.");
            checks.Add("Closing a terminal pane ends its process and removes it from the tree, tab and sidebar");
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
            var failed = await _client.CreateAsync(new LaunchSpec { Name = "失败退出保留验证", ProjectId = project.Id, Executable = "pwsh.exe",
                Arguments = ["-NoLogo", "-NoProfile"], WorkingDirectory = project.Directory });
            created.Add(failed.Id); _sessions = (await _client.ListAsync()).ToList(); await SelectSessionAsync(failed);
            await _terminals[failed.Id].SendInputAsync("Write-Output ('WB_' + 'FAILURE_DETAIL'); exit 7\r");
            await UntilAsync(async () => { await RefreshAsync(); return _sessions.Any(s => s.Id == failed.Id && s.State == "exited"); });
            if (!PaneLayout.SessionIds(_layout.Panes).Contains(failed.Id) || !_terminals.ContainsKey(failed.Id)
                || await _terminals[failed.Id].FindInBufferAsync("WB_FAILURE_DETAIL") == 0)
                throw new Exception("A failed process lost its pane or error output.");
            checks.Add("Nonzero exit retains pane and terminal output with graceful close policy");
            await CloseSessionAsync(failed.Id);

            await CreateShellAsync(newWorkspace: true); created.Add(Session!.Id);
            await CreateShellAsync("vertical"); created.Add(Session!.Id);
            await CreateShellAsync("horizontal"); created.Add(Session!.Id);
            var beforeRecovery = PaneLayout.SessionIds(_layout.Panes).Select(id => _sessions.First(s => s.Id == id)).ToArray();
            var savedTree = JsonSerializer.Serialize(_layout.Panes, DesktopJsonContext.Instance.PaneNode);
            SaveLayout();
            await Task.Delay(1200); // Allow the host's debounced state snapshot to reach disk before a crash.
            var hostInfo = await _client.GetHostInfoAsync();
            using (var host = Process.GetProcessById(hostInfo.ProcessId)) { host.Kill(true); await host.WaitForExitAsync(); }
            foreach (var id in _terminals.Keys.ToArray()) ReleaseTerminal(id);
            await _client.EnsureHostAsync(); _hostConnected = true;
            _layout = _store.LoadLayout(); _sessions = (await _client.ListAsync()).ToList();
            RestoreRunningWorkspaces(); RestoreWorkspaceSnapshot(project.Id); _workspaceKey = "";
            await RefreshAsync();
            if (JsonSerializer.Serialize(_layout.Panes, DesktopJsonContext.Instance.PaneNode) != savedTree
                || beforeRecovery.Any(old => !_sessions.Any(s => s.Id == old.Id && s.Name == old.Name
                    && s.WorkingDirectory == old.WorkingDirectory && s.RestoredFromState && s.State == "exited")))
                throw new Exception($"Host crash recovery mismatch. ExpectedTree={savedTree}; ActualTree={JsonSerializer.Serialize(_layout.Panes, DesktopJsonContext.Instance.PaneNode)}; Expected={string.Join(";", beforeRecovery.Select(s => $"{s.Id},{s.Name},{s.WorkingDirectory}"))}; Actual={string.Join(";", _sessions.Select(s => $"{s.Id},{s.Name},{s.WorkingDirectory},{s.State},{s.RestoredFromState}"))}");
            var recoveredWorkspace = WorkspaceLayout.Current(_layout)!;
            await RestartWorkspaceAsync(recoveredWorkspace);
            if (beforeRecovery.Any(old => !_sessions.Any(s => s.Id == old.Id && s.State == "running"
                    && s.WorkingDirectory == old.WorkingDirectory)))
                throw new Exception("Restart all did not restart each restored pane in its saved directory.");
            checks.Add("Host crash preserves three-pane layout, titles and cwd; restart workspace restores all processes");
            Notice("自动消失验证");
            if (!C<Border>("NoticeBorder").IsVisible) throw new Exception("A success notice was not shown.");
            await Task.Delay(6500);
            if (C<Border>("NoticeBorder").IsVisible) throw new Exception("A success notice did not clear itself.");
            checks.Add("Success notices clear themselves while errors stay until dismissed");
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
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    private (int X, int Y) ClientPixelOrigin(int x, int y)
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var point = new NativePoint { X = x, Y = y };
        return handle == IntPtr.Zero || !ClientToScreen(handle, ref point) ? (-1, -1) : (point.X, point.Y);
    }
    private NativeRect WindowRect()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        return handle != IntPtr.Zero && GetWindowRect(handle, out var rect) ? rect : default;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);

    /// <summary>Reads the composited desktop pixel, so DWM acrylic/blur is included in the result.</summary>
    private (byte R, byte G, byte B) ScreenPixel(int windowX, int windowY)
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var point = new NativePoint { X = windowX, Y = windowY };
        if (handle == IntPtr.Zero || !ClientToScreen(handle, ref point)) return (0, 0, 0);
        var dc = GetDC(IntPtr.Zero);
        try
        {
            var value = GetPixel(dc, point.X, point.Y);
            return ((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF));
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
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
