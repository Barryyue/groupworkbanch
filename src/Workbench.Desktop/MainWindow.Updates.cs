using Avalonia.Controls;
using Avalonia.Interactivity;
using AButton = AtomUI.Desktop.Controls.Button;

namespace Workbench.Desktop;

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
        dialog.Note("stable 接收正式版；preview 接收预览版。切换通道不会降级，安装包仅在确认下载并通过 SHA256 校验后由你手动打开。");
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
            if (await ConfirmAsync("更新包已校验", $"SHA256 校验成功。立即打开安装包？\n{path}\n安装前请保存工作并退出当前工作台。")) UpdateService.OpenInstaller(path);
        }
        catch when (startup) { /* Startup checks are best-effort; manual checks report via Guard. */ }
        finally { _checkingUpdates = false; }
    }
}
