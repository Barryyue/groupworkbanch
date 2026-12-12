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
        var labels = new Dictionary<string, TextBlock>(StringComparer.Ordinal);
        var buttons = new Dictionary<string, AtomUI.Desktop.Controls.Button>(StringComparer.Ordinal);
        var rows = new StackPanel { Spacing = 4 };
        var status = new TextBlock { Classes = { "secondary" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        string? capturing = null;

        void Render(string id)
        {
            var command = ShortcutMap.Commands.First(c => c.Id == id);
            labels[id].Text = ShortcutMap.GestureFor(command, pending) ?? command.DefaultGesture;
            buttons[id].Content = capturing == id ? Localization.Strings.T("Shortcuts.Capturing") : Localization.Strings.T("Shortcuts.Edit");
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
            var gesture = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Classes = { "secondary" }, MinWidth = 130 };
            var edit = new AtomUI.Desktop.Controls.Button { Content = Localization.Strings.T("Shortcuts.Edit"), SizeType = AtomUI.CustomizableSizeType.Small };
            labels[command.Id] = gesture; buttons[command.Id] = edit;
            var id = command.Id;
            edit.Click += (_, _) =>
            {
                capturing = id;
                status.Text = Localization.Strings.F("Shortcuts.StatusCapturing", command.Label);
                foreach (var other in ShortcutMap.Commands) Render(other.Id);
                Render(id);
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,130,Auto"), Margin = new Thickness(0, 2) };
            row.Children.Add(label); Grid.SetColumn(gesture, 1); row.Children.Add(gesture);
            Grid.SetColumn(edit, 2); row.Children.Add(edit);
            rows.Children.Add(row);
            Render(command.Id);
        }

        dialog.Add(new ScrollViewer { Content = rows, MaxHeight = 420, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        dialog.Add(status);
        dialog.Note(Localization.Strings.T("Shortcuts.Note"));
        var reset = new AtomUI.Desktop.Controls.Button { Content = Localization.Strings.T("Shortcuts.ResetDefaults"), HorizontalAlignment = HorizontalAlignment.Left };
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
