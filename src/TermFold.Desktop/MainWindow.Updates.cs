using Avalonia.Controls;
using Avalonia.Interactivity;
using AButton = AtomUI.Desktop.Controls.Button;

namespace TermFold.Desktop;

public sealed partial class MainWindow
{
    private readonly UpdateService _updateService = new();
    private bool _checkingUpdates;
    private async void UpdatesClick(object? sender, RoutedEventArgs e) => await Guard(async () =>
    {
        var settings = UpdateSettings.Load();
        var dialog = new FormDialog("版本与更新");
        dialog.Note($"当前版本：{AppVersion.Current}");
        var channel = dialog.Select("更新通道", new[] { "稳定版 stable", "预览版 preview" }, settings.Channel == "preview" ? 1 : 0);
        var startup = dialog.Check("启动时检查更新（仅提示）", settings.CheckOnStartup);
        dialog.Note("stable 接收正式版；preview 接收预览版。切换通道不会降级，安装包仅在确认下载并通过 SHA256 校验后打开；打开前会自动关闭后台进程并退出工作台。");
        var check = new Button { Content = "保存设置并检查更新…", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        check.Click += async (_, _) => await Guard(async () =>
        {
            settings.Channel = channel.SelectedIndex == 1 ? "preview" : "stable";
            settings.CheckOnStartup = startup.IsChecked == true; settings.Save();
            dialog.Close(true); await CheckForUpdatesAsync(false);
        });
        dialog.Fields.Children.Add(check);
        dialog.Actions(() =>
        {
            settings.Channel = channel.SelectedIndex == 1 ? "preview" : "stable";
            settings.CheckOnStartup = startup.IsChecked == true; settings.Save();
            return Task.CompletedTask;
        });
        await dialog.ShowDialog<bool>(this);
    });

    // Invoke once from the window's async startup path after it is shown.
    private async Task CheckForUpdatesAsync(bool startup = true)
    {
        if (Program.VerifyMode || _checkingUpdates) return;
        var settings = UpdateSettings.Load();
        if (startup && !settings.CheckOnStartup) return;
        _checkingUpdates = true;
        try
        {
            var update = await _updateService.CheckAsync(settings.Channel);
            if (update is null)
            {
                if (!startup) await ConfirmAsync("版本与更新", "当前通道暂无可用更新。当前版本：" + AppVersion.Current);
                return;
            }
            if (!await ConfirmAsync("发现更新", $"发现 {update.Manifest.Version}（{settings.Channel}）。下载 {update.Asset.FileName} 并校验 SHA256？")) return;
            using var cancellation = new CancellationTokenSource();
            var progress = new FormDialog("下载更新");
            progress.Note($"正在下载并校验 {update.Asset.FileName}（{update.Asset.Size / 1024 / 1024} MB）…");
            var cancel = new Button { Content = "取消下载", Classes = { "flat" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            cancel.Click += (_, _) => cancellation.Cancel();
            progress.Fields.Children.Add(cancel);
            progress.Closed += (_, _) => cancellation.Cancel();
            var shown = progress.ShowDialog<bool>(this);
            string path;
            try { path = await _updateService.DownloadAsync(update, cancellation.Token); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
            finally { progress.Close(false); await shown; }
            var running = _sessions.Count(session => session.State == "running");
            var prompt = running > 0
                ? $"SHA256 校验成功。\n安装会结束 {running} 个运行中的终端、关闭后台进程并退出 TermFold，然后打开安装包。\n继续？"
                : "SHA256 校验成功。\n安装会关闭后台进程并退出 TermFold，然后打开安装包。\n继续？";
            if (await ConfirmAsync("更新包已校验", prompt)) await InstallVerifiedUpdateAsync(path);
        }
        catch when (startup) { /* Startup checks are best-effort; manual checks report via Guard. */ }
        finally { _checkingUpdates = false; }
    }

    /// <summary>
    /// Opens the verified installer, then stops the background host and closes the window. The host
    /// outlives the UI by design, so leaving it running makes the installer fail on locked host
    /// binaries or ask a second time; stopping it here keeps the update to a single confirmation.
    /// </summary>
    private async Task InstallVerifiedUpdateAsync(string path)
    {
        try { UpdateService.OpenInstaller(path); }
        catch (Exception ex)
        {
            // A cancelled elevation prompt must not end the running sessions.
            ShowError(ex);
            return;
        }
        _quitting = true; // Let Close() through even when close-to-tray is enabled.
        await ShutdownHostForUpdateAsync();
        Close();
    }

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
