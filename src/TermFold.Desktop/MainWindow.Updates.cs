using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TermFold.Data;

namespace TermFold.Desktop;

public sealed partial class MainWindow
{
    private readonly UpdateCoordinator _updates = new();
    private UpdateDownloadWindow? _downloadWindow;
    private bool _checkingUpdates;

    private static string UpdatesRoot => Path.Combine(Program.DataDirectory, "Updates");

    private void InitializeUpdates()
    {
        _updates.Restore();
        _updates.Changed += () => Dispatcher.UIThread.Post(() => { UpdateUpdateChip(); _downloadWindow?.Refresh(); });
        CleanupStaleUpdateFolders();
        UpdateUpdateChip();
    }

    /// <summary>Deletes updater copies and installers from earlier runs; a verified payload is kept.</summary>
    private void CleanupStaleUpdateFolders()
    {
        try
        {
            if (!Directory.Exists(UpdatesRoot)) return;
            var keep = _updates.State.Directory;
            foreach (var directory in Directory.EnumerateDirectories(UpdatesRoot))
            {
                if (keep is not null && UpdatePathEquals(directory, keep)) continue;
                if (Directory.GetLastWriteTimeUtc(directory) > DateTime.UtcNow.AddMinutes(-10)) continue;
                try { Directory.Delete(directory, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Serilog.Log.Debug(ex, "A stale update directory stayed in place"); }
            }
        }
        catch (Exception ex) { Serilog.Log.Warning(ex, "Cleaning update directories failed"); }
    }

    private static bool UpdatePathEquals(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // ---------------------------------------------------------------- status bar

    internal void UpdateUpdateChip()
    {
        if (this.FindControl<Button>("UpdateChip") is not { } chip) return;
        var version = _updates.State.Version;
        switch (_updates.Stage)
        {
            case UpdateStage.Available:
                chip.Content = $"更新 {version}"; chip.Classes.Add("ready");
                ToolTip.SetTip(chip, $"发现 TermFold {version}，点击下载（{UpdateDownloadWindow.Size(_updates.State.Size)}）");
                break;
            case UpdateStage.Downloading:
                var percent = (_updates.Progress?.Fraction ?? 0) * 100;
                chip.Content = $"更新 {percent:0}%"; chip.Classes.Remove("ready");
                ToolTip.SetTip(chip, "正在下载更新，点击查看进度");
                break;
            case UpdateStage.Ready:
                chip.Content = $"⤓ {version} 可安装"; chip.Classes.Add("ready");
                ToolTip.SetTip(chip, $"TermFold {version} 已下载并校验，点击安装");
                break;
            case UpdateStage.Failed:
                chip.Content = "更新失败"; chip.Classes.Remove("ready");
                ToolTip.SetTip(chip, _updates.Error ?? "更新失败，点击重试");
                break;
            default:
                chip.IsVisible = false; return;
        }
        chip.IsVisible = true;
    }

    private async void UpdateChipClick(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        switch (_updates.Stage)
        {
            case UpdateStage.Downloading:
                ShowDownloadWindow();
                break;
            case UpdateStage.Ready:
                await OfferInstallAsync();
                break;
            case UpdateStage.Available:
                BeginDownload();
                break;
            case UpdateStage.Failed:
                if (_updates.State.Version is not null && _updates.State.HasVerifiedPayload(AppVersion.Current)) await OfferInstallAsync();
                else if (await ConfirmAsync("更新失败", (_updates.Error ?? "下载未完成。") + "\n\n重新下载？")) BeginDownload();
                break;
        }
    });

    // ---------------------------------------------------------------- check / download

    /// <summary>Startup checks only light up the status bar; manual checks open the dialog.</summary>
    private async Task CheckForUpdatesAsync(bool startup = true)
    {
        if (Program.VerifyMode || _checkingUpdates) return;
        var settings = UpdateSettings.Load();
        if (startup && !settings.CheckOnStartup) return;
        _checkingUpdates = true;
        try
        {
            var stage = await _updates.CheckAsync(manual: !startup);
            if (!startup)
            {
                if (stage == UpdateStage.Idle) await ConfirmAsync("版本与更新", "当前通道暂无可用更新。当前版本：" + AppVersion.Current);
                else if (stage == UpdateStage.Failed) await ConfirmAsync("版本与更新", "检查更新失败：" + (_updates.Error ?? "未知错误"));
                else if (stage == UpdateStage.Available) await ShowUpdatePromptAsync();
                return;
            }
            if (stage == UpdateStage.Available)
            {
                // Auto-download stays silent: the status bar shows the progress.
                if (settings.AutoDownload) BeginDownload(showWindow: false);
                else UpdateUpdateChip();
            }
        }
        catch when (startup) { /* Startup checks are best-effort. */ }
        finally { _checkingUpdates = false; }
    }

    private async Task ShowUpdatePromptAsync()
    {
        if (_updates.State.Version is not { } version) return;
        var dialog = new FormDialog("发现新版本");
        dialog.Note($"TermFold {version}（{_updates.State.Channel}）");
        dialog.Note($"{UpdateDownloadWindow.Size(_updates.State.Size)} · 下载后可立即安装，也可以稍后从状态栏安装。");
        var skip = new Button { Content = "跳过此版本", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        skip.Click += (_, _) => { _updates.Skip(); dialog.Close(false); };
        dialog.Fields.Children.Add(skip);
        dialog.Actions(() => Task.CompletedTask, "下载");
        // Download only after the dialog is gone: a non-modal window opened from a modal one stays behind it.
        if (await dialog.ShowDialog<bool>(this)) BeginDownload();
    }

    private void BeginDownload(bool showWindow = true)
    {
        if (_updates.State.Version is not { } version) return;
        if (showWindow) ShowDownloadWindow();
        _ = DownloadAsync();
    }

    private async Task DownloadAsync()
    {
        var ready = await _updates.DownloadAsync();
        if (!ready) return;
        HideDownloadWindow();
        UpdateUpdateChip();
        if (_updates.State.Version is not { } version) return;
        Notice($"TermFold {version} 已下载并通过校验。", "立即安装", OfferInstallAsync);
    }

    private void ShowDownloadWindow()
    {
        if (_downloadWindow is { IsVisible: true }) { _downloadWindow.Activate(); return; }
        _downloadWindow = new UpdateDownloadWindow(_updates, _updates.State.Version ?? AppVersion.Current);
        _downloadWindow.Closed += (_, _) => _downloadWindow = null;
        _downloadWindow.Refresh();
        _downloadWindow.Show(this);
    }

    private void HideDownloadWindow()
    {
        _downloadWindow?.Hide();
        _downloadWindow = null;
    }

    // ---------------------------------------------------------------- install

    private async Task OfferInstallAsync()
    {
        if (!_updates.State.HasVerifiedPayload(AppVersion.Current)) { BeginDownload(); return; }
        var version = _updates.State.Version!;
        var running = _sessions.Count(session => session.State == "running");
        var dialog = new FormDialog("安装更新");
        dialog.Note($"TermFold {version} 已下载并校验。安装会退出当前工作台，完成后自动打开新版本。");
        dialog.Note(running > 0
            ? $"当前有 {running} 个运行中的终端，安装会先结束它们；布局、工作区与标题都会保留，重新打开后可以一键重启。"
            : "当前没有运行中的终端。");
        var later = new Button { Content = "稍后安装", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        later.Click += (_, _) => dialog.Close(false);
        var skip = new Button { Content = "跳过此版本", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        skip.Click += (_, _) => { _updates.Skip(); dialog.Close(false); };
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(later); row.Children.Add(skip);
        dialog.Fields.Children.Add(row);
        dialog.Actions(() => Task.CompletedTask, "立即安装");
        // Install after the dialog is closed, so no modal window is alive while the app exits.
        if (await dialog.ShowDialog<bool>(this)) await InstallAsync();
    }

    /// <summary>Prepares the updater copy, then hands control to it and exits.</summary>
    private async Task InstallAsync()
    {
        // Outside Windows the payload is a system package; hand it to the OS and let the user finish.
        if (!OperatingSystem.IsWindows() && _updates.State.Kind != "zip")
        {
            if (_updates.State.Path is not { } package) throw new FileNotFoundException("更新包不存在，请重新下载。");
            Process.Start(new ProcessStartInfo(package) { UseShellExecute = true });
            _quitting = true;
            await ShutdownHostForUpdateAsync();
            Close();
            return;
        }
        Notice("正在准备安装，完成后会自动重新打开 TermFold…");
        var prepared = await PrepareInstallAsync();
        Process.Start(new ProcessStartInfo(prepared.RunnerPath)
        {
            WorkingDirectory = Path.GetDirectoryName(prepared.RunnerPath), UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "--apply-update", prepared.PlanFile }
        });
        _quitting = true; // Allow Close() even when close-to-tray is on.
        await ShutdownHostForUpdateAsync();
        Close();
    }

    internal sealed record PreparedUpdate(UpdateInstallPlan Plan, string PlanFile, string RunnerPath);

    /// <summary>
    /// Writes the install plan and copies the app into the update directory so the updater can run
    /// while the installation is being replaced. Returns the plan; verification reuses it as a dry run.
    /// </summary>
    internal async Task<PreparedUpdate> PrepareInstallAsync(bool dryRun = false)
    {
        var version = _updates.State.Version ?? throw new InvalidOperationException("没有可安装的更新。");
        var kind = _updates.State.Kind ?? "zip";
        var payload = _updates.State.Path;
        if (kind == "zip" && (payload is null || !File.Exists(payload))) throw new FileNotFoundException("更新包不存在，请重新下载。");
        var workRoot = Path.Combine(UpdatesRoot, $"install-{version}-{Guid.NewGuid().ToString("N")[..8]}");
        var runnerDirectory = Path.Combine(workRoot, "runner");
        Directory.CreateDirectory(runnerDirectory);
        var plan = new UpdateInstallPlan
        {
            Version = version,
            Kind = kind,
            InstallDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)),
            PayloadPath = payload,
            InstallerPath = kind == "installer" ? payload : null,
            StagingDirectory = Path.Combine(workRoot, "staging"),
            BackupDirectory = Path.Combine(workRoot, "backup"),
            ExecutableName = OperatingSystem.IsWindows() ? "TermFold.exe" : "TermFold",
            ParentProcessId = Environment.ProcessId,
            LogPath = Path.Combine(Program.DataDirectory, "logs", "updater.log")
        };
        plan.Validate();
        var planFile = Path.Combine(workRoot, "plan.json");
        var runnerPath = Path.Combine(runnerDirectory, plan.ExecutableName);
        if (dryRun) { Directory.Delete(workRoot, true); return new(plan, planFile, runnerPath); }
        await CopyRunnerAsync(AppContext.BaseDirectory, runnerDirectory);
        File.WriteAllText(planFile, System.Text.Json.JsonSerializer.Serialize(plan, DesktopJsonContext.Instance.UpdateInstallPlan));
        return new(plan, planFile, runnerPath);
    }

    private static async Task CopyRunnerAsync(string source, string destination)
    {
        await Task.Run(() =>
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file);
                var target = Path.Combine(destination, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }
        });
    }

    // ---------------------------------------------------------------- settings dialog

    private async void UpdatesClick(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var settings = UpdateSettings.Load();
        var dialog = new FormDialog("版本与更新");
        dialog.Note($"当前版本：{AppVersion.Current}");
        var channel = dialog.Select("更新通道", new[] { "稳定版 stable", "预览版 preview" }, settings.Channel == "preview" ? 1 : 0);
        var startup = dialog.Check("启动时检查更新", settings.CheckOnStartup);
        var auto = dialog.Check("发现更新后自动下载（可在状态栏查看进度）", settings.AutoDownload);
        dialog.Note("stable 接收正式版；preview 接收预览版。切换通道不会降级。安装包始终先做 SHA256 校验，安装前会自动关闭后台并退出工作台，完成后自动打开新版本。");
        var check = new Button { Content = "保存设置并检查更新…", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        check.Click += async (_, _) => await Guard(async () =>
        {
            Apply(channel, startup, auto);
            dialog.Close(true); await CheckForUpdatesAsync(false);
        });
        var installNow = new Button { Content = "安装已下载的更新", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, IsVisible = _updates.Stage == UpdateStage.Ready };
        installNow.Click += async (_, _) => { dialog.Close(true); await OfferInstallAsync(); };
        dialog.Fields.Children.Add(installNow);
        dialog.Fields.Children.Add(check);
        dialog.Actions(() => { Apply(channel, startup, auto); return Task.CompletedTask; });
        await dialog.ShowDialog<bool>(this);

        void Apply(ComboBox channelBox, CheckBox startupBox, CheckBox autoBox)
        {
            settings.Channel = channelBox.SelectedIndex == 1 ? "preview" : "stable";
            settings.CheckOnStartup = startupBox.IsChecked == true;
            settings.AutoDownload = autoBox.IsChecked == true;
            settings.Save();
        }
    });

    // ---------------------------------------------------------------- verification hooks

    /// <summary>
    /// Verification only: pretends a channel check found <paramref name="version"/> and, when a payload
    /// is supplied, that it already passed the SHA256 check. Never touches the network.
    /// </summary>
    internal void SimulateUpdate(string version, long size, string? payloadPath, UpdateStage stage = UpdateStage.Ready)
    {
        var asset = new UpdateAsset
        {
            Runtime = "win-x64", FileName = $"TermFold-{version}-win-x64.zip", Size = size,
            Url = $"https://github.com/{UpdateService.Repository}/releases/download/v{version}/TermFold-{version}-win-x64.zip",
            Sha256 = new string('a', 64)
        };
        var update = new AvailableUpdate(new ChannelManifest { SchemaVersion = 1, Channel = "preview", Version = version }, asset);
        _updates.State.Channel = "preview";
        _updates.State.Kind = "zip";
        _updates.State.Path = payloadPath;
        _updates.State.Directory = payloadPath is null ? null : Path.GetDirectoryName(payloadPath);
        _updates.Simulate(update, stage, stage == UpdateStage.Downloading ? new UpdateProgress(size / 2, size, 1024 * 1024, TimeSpan.FromSeconds(30)) : null);
        UpdateUpdateChip();
    }

    internal UpdateStage UpdateStageForTest => _updates.Stage;
    internal UpdateDownloadWindow? DownloadWindowForTest => _downloadWindow;

    /// <summary>Stops the session host and waits for it to exit before the binaries are replaced.</summary>
    internal async Task<bool> ShutdownHostForUpdateAsync()
    {
        await _refreshGate.WaitAsync();
        try
        {
            await _client.ShutdownAsync();
            _hostConnected = false;
            return true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Shutting down the host before an update failed");
            return false;
        }
        finally { _refreshGate.Release(); }
    }
}
