using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace TermFold.Desktop;

/// <summary>Shared chrome for the update windows so they match the settings/rename dialogs.</summary>
internal abstract class UpdateWindowBase : Window
{
    protected readonly StackPanel Body = new() { Margin = new Thickness(24, 20, 24, 22), Spacing = 14 };
    private readonly TextBlock _heading;

    protected UpdateWindowBase(string title, double width)
    {
        Title = title; Width = width; SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        _heading = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _heading.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(_heading);
        var close = new Button
        {
            Classes = { "title-icon" },
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M1,1 L11,11 M11,1 L1,11"), Width = 12, Height = 12,
                Stretch = Stretch.None, Classes = { "glyph-close" }
            }
        };
        ToolTip.SetTip(close, "关闭");
        close.Click += (_, _) => OnCloseRequested();
        Grid.SetColumn(close, 1); header.Children.Add(close);
        Body.Children.Add(header);
        Body.Children.Add(new Border { Height = 1, Classes = { "dialog-rule" } });

        var shell = new StackPanel();
        shell.Children.Add(Body);
        Content = new Border { Classes = { "dialog-shell" }, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = shell };
    }

    protected virtual void OnCloseRequested() => Close();

    protected void AddActions(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        foreach (var button in buttons) row.Children.Add(button);
        Body.Children.Add(row);
    }

    protected static Button FlatButton(string label) => new()
    {
        Content = label, Classes = { "flat" }, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 6)
    };

    protected static Button AccentButton(string label) => new()
    {
        Content = label, Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Right
    };
}

/// <summary>
/// Non-modal download window: closing it (X, Esc or 「后台下载」) keeps the transfer running, which is
/// why it must never be shown with ShowDialog.
/// </summary>
internal sealed class UpdateDownloadWindow : UpdateWindowBase
{
    private readonly UpdateCoordinator _coordinator;
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 6, Value = 0 };
    private readonly TextBlock _percent = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _detail = new() { FontSize = 11, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _note = new()
    {
        Text = "下载在后台进行：关闭此窗口或收起窗口都不会中断，完成后状态栏会提示安装。",
        TextWrapping = TextWrapping.Wrap, FontSize = 11, Classes = { "muted" }
    };
    private readonly Button _background;

    internal bool IsModal => false;

    internal UpdateDownloadWindow(UpdateCoordinator coordinator, string version)
        : base("下载更新", 460)
    {
        _coordinator = coordinator;
        Body.Children.Add(new TextBlock { Text = $"TermFold {version}", FontSize = 13, Classes = { "muted" } });
        Body.Children.Add(_bar);
        var stats = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        stats.Children.Add(_percent); Grid.SetColumn(_detail, 1); stats.Children.Add(_detail);
        Body.Children.Add(stats);
        Body.Children.Add(_note);
        _background = FlatButton("后台下载");
        _background.Click += (_, _) => Hide();
        var cancel = FlatButton("取消下载");
        cancel.Click += (_, _) => { _coordinator.CancelDownload(); Hide(); };
        AddActions(_background, cancel);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true; Hide();
        }, RoutingStrategies.Tunnel);
        Refresh();
    }

    protected override void OnCloseRequested() => Hide();

    internal void Refresh()
    {
        var progress = _coordinator.Progress;
        var fraction = progress?.Fraction ?? 0;
        _bar.Value = fraction;
        _percent.Text = $"{fraction * 100:0}%";
        _detail.Text = progress is null || progress.Received <= 0
            ? "正在连接…"
            : $"{Size(progress.Received)} / {Size(progress.Total)}"
              + (progress.BytesPerSecond > 1 ? $"  ·  {Size((long)progress.BytesPerSecond)}/s" : "")
              + (progress.Remaining is { } remaining && remaining.TotalSeconds < 3600 ? $"  ·  剩余 {remaining:mm\\:ss}" : "");
        _background.IsEnabled = _coordinator.Stage is UpdateStage.Downloading;
        if (_coordinator.Stage is UpdateStage.Ready or UpdateStage.Failed) Hide();
    }

    internal static string Size(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / 1024d / 1024 / 1024:0.0} GB",
        >= 1024L * 1024 => $"{bytes / 1024d / 1024:0.0} MB",
        >= 1024 => $"{bytes / 1024d:0} KB",
        _ => $"{bytes} B"
    };
}

/// <summary>
/// Install window hosted by the updater copy of the app. It owns the whole replace step, so the app
/// itself can exit before any file is touched.
/// </summary>
internal sealed class UpdateInstallWindow : UpdateWindowBase
{
    private readonly TermFold.Data.UpdateInstallPlan _plan;
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 6, Value = 0 };
    private readonly TextBlock _step = new() { FontSize = 12.5, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _error = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.IndianRed, IsVisible = false };
    private readonly Button _close;
    private bool _running = true;

    internal UpdateInstallWindow(TermFold.Data.UpdateInstallPlan plan) : base("正在安装更新", 480)
    {
        _plan = plan;
        Body.Children.Add(new TextBlock { Text = $"TermFold {plan.Version}", FontSize = 13, Classes = { "muted" } });
        Body.Children.Add(_bar);
        Body.Children.Add(_step);
        Body.Children.Add(_error);
        _close = FlatButton("关闭");
        _close.IsVisible = false;
        _close.Click += (_, _) => Close();
        AddActions(_close);
        Opened += async (_, _) => await RunAsync();
    }

    protected override void OnCloseRequested()
    {
        // Files are being replaced; closing mid-way could leave a half-copied installation.
        if (_running) return;
        Close();
    }

    private async Task RunAsync()
    {
        try
        {
            var progress = new Progress<(string Step, double Value)>(value =>
            {
                _step.Text = value.Step;
                _bar.Value = Math.Clamp(value.Value, 0, 1);
            });
            var success = await UpdateRunner.ApplyAsync(_plan, progress);
            if (success)
            {
                _step.Text = "安装完成，正在启动新版本…";
                _bar.Value = 1;
                await Task.Delay(900);
                Close();
            }
            else
            {
                ShowFailure("本次更新未完成，已恢复到之前的版本。");
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Applying the update failed");
            ShowFailure(ex.Message);
        }
        finally { _running = false; }
    }

    private void ShowFailure(string message)
    {
        _error.Text = message;
        _error.IsVisible = true;
        _step.Text = "已停止";
        _close.IsVisible = true;
    }
}
