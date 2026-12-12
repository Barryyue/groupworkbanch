using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using TermFold.Data;

namespace TermFold.Desktop;

public sealed partial class MainWindow
{
    private async void ShortcutsClick(object? sender, RoutedEventArgs e) => await Guard(ShowShortcutsDialogAsync);

    /// <summary>Editor for the rebindable command gestures; stored as overrides over the catalog defaults.</summary>
    internal async Task ShowShortcutsDialogAsync()
    {
        var dialog = new FormDialog(Localization.Strings.T("Shortcuts.Title"), 640);
        var pending = new Dictionary<string, string>(ShortcutMap.Compact(_settings.Shortcuts), StringComparer.Ordinal);
        var gestureButtons = new Dictionary<string, AtomUI.Desktop.Controls.Button>(StringComparer.Ordinal);
        var rows = new StackPanel { Spacing = 4 };
        var status = new TextBlock { Classes = { "secondary" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        string? capturing = null;

        void Render(string id)
        {
            var command = ShortcutMap.Commands.First(c => c.Id == id);
            var active = capturing == id;
            gestureButtons[id].Content = active ? Localization.Strings.T("Shortcuts.Capturing") : ShortcutMap.GestureFor(command, pending) ?? command.DefaultGesture;
            // The bordered key cap is the edit affordance itself; it turns primary while recording.
            gestureButtons[id].ButtonType = active ? AtomUI.Desktop.Controls.ButtonType.Primary : AtomUI.Desktop.Controls.ButtonType.Default;
        }
        void BeginCapture(string id)
        {
            var command = ShortcutMap.Commands.First(c => c.Id == id);
            capturing = id;
            status.Text = Localization.Strings.F("Shortcuts.StatusCapturing", command.Label);
            foreach (var other in ShortcutMap.Commands) Render(other.Id);
            Render(id);
        }
        void ResetAll()
        {
            pending.Clear();
            foreach (var command in ShortcutMap.Commands) Render(command.Id);
            status.Text = Localization.Strings.T("Shortcuts.StatusReset");
        }

        foreach (var command in ShortcutMap.Commands)
        {
            var label = new TextBlock { Text = command.Label, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
            var gestureButton = new AtomUI.Desktop.Controls.Button
            {
                ButtonType = AtomUI.Desktop.Controls.ButtonType.Default,
                SizeType = AtomUI.CustomizableSizeType.Small,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            ToolTip.SetTip(gestureButton, Localization.Strings.T("Shortcuts.Edit"));
            gestureButtons[command.Id] = gestureButton;
            var id = command.Id;
            gestureButton.Click += (_, _) => BeginCapture(id);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,160"), Margin = new Thickness(0, 2, 12, 2) };
            row.Children.Add(label); Grid.SetColumn(gestureButton, 1); row.Children.Add(gestureButton);
            rows.Children.Add(row);
            Render(command.Id);
        }

        dialog.Add(new ScrollViewer { Content = rows, MaxHeight = 420, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        dialog.Add(status);
        dialog.Note(Localization.Strings.T("Shortcuts.Note"));
        var reset = new AtomUI.Desktop.Controls.Button
        {
            Content = Localization.Strings.T("Shortcuts.ResetDefaults"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        reset.Click += (_, _) => ResetAll();
        dialog.Add(reset);

        dialog.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (capturing is null) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { var canceled = capturing; capturing = null; Render(canceled); status.Text = Localization.Strings.T("Shortcuts.StatusCanceled"); return; }
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
                return;
            var gesture = ShortcutMap.Format(e.Key, e.KeyModifiers);
            if (ShortcutMap.Commands.FirstOrDefault(command => command.Id != capturing && ShortcutMap.GestureFor(command, pending) == gesture) is { } conflict)
            {
                status.Text = Localization.Strings.F("Shortcuts.StatusConflict", conflict.Label);
                return;
            }
            pending[capturing] = gesture;
            var updated = capturing; capturing = null; Render(updated);
            status.Text = Localization.Strings.F("Shortcuts.StatusUpdated", ShortcutMap.Commands.First(c => c.Id == updated).Label, gesture);
        }, RoutingStrategies.Tunnel);

        dialog.EscapeHook = () =>
        {
            if (capturing is null) return false;
            var canceled = capturing;
            capturing = null; Render(canceled);
            status.Text = Localization.Strings.T("Shortcuts.StatusCanceled");
            return true;
        };
        dialog.Actions(async () =>
        {
            var updated = System.Text.Json.JsonSerializer.Deserialize(
                System.Text.Json.JsonSerializer.Serialize(_settings, DesktopJsonContext.Instance.AppSettings),
                DesktopJsonContext.Instance.AppSettings)!;
            updated.Shortcuts = ShortcutMap.Compact(pending);
            _store.SaveSettings(updated);
            _settings = updated;
            RefreshShortcuts();
            await Task.CompletedTask;
        });

        await dialog.ShowDialog<bool>(this);
    }
}
