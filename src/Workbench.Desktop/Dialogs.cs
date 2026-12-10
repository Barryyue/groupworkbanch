using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AButton = AtomUI.Desktop.Controls.Button;

namespace Workbench.Desktop;

internal sealed class FormDialog : Window
{
    public StackPanel Fields { get; } = new() { Spacing = 14 };
    private readonly TextBlock _error = new() { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
    private readonly Border _actionBar;
    /// <summary>Lets a child dialog consume Escape (for example while recording a shortcut).</summary>
    internal Func<bool>? EscapeHook;
    public FormDialog(string title, double width = 560)
    {
        Title = title; Width = width; MaxHeight = 760; SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (EscapeHook?.Invoke() == true) return;
            Close(false);
        }, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            var firstInput = this.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault();
            firstInput?.Focus();
        };
        CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        var outer = new StackPanel { Margin = new Thickness(24, 20, 24, 22), Spacing = 16 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var heading = new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        heading.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        var close = new Button
        {
            Classes = { "title-icon" },
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Avalonia.Media.Geometry.Parse("M1,1 L11,11 M11,1 L1,11"), Width = 12, Height = 12,
                Stretch = Avalonia.Media.Stretch.None, Classes = { "glyph-close" }
            }
        };
        ToolTip.SetTip(close, "关闭 · Esc");
        close.Click += (_, _) => Close(false);
        Grid.SetColumn(close, 1); header.Children.Add(heading); header.Children.Add(close);
        outer.Children.Add(header);
        outer.Children.Add(new Border { Height = 1, Classes = { "dialog-rule" } });
        outer.Children.Add(Fields);
        // The action bar sits outside the scroll area so Save/Reset stay visible in long forms.
        _actionBar = new Border
        {
            Name = "DialogActionBar", IsVisible = false, BorderThickness = new Thickness(0, 1, 0, 0), Classes = { "dialog-actions" },
            Padding = new Thickness(0, 10, 0, 0), Margin = new Thickness(24, 0, 24, 16),
            Child = new StackPanel { Spacing = 6, Children = { _error, _actions } }
        };
        var shell = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        shell.Children.Add(new ScrollViewer { Content = outer, MaxHeight = 700 });
        Grid.SetRow(_actionBar, 1); shell.Children.Add(_actionBar);
        Content = new Border
        {
            Classes = { "dialog-shell" }, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Child = shell
        };
    }
    public TextBox Text(string label, string? value = null, string? hint = null, bool multiline = false)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = label });
        var input = new TextBox { Text = value ?? "", PlaceholderText = hint, AcceptsReturn = multiline,
            MinHeight = multiline ? 76 : 34, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap };
        panel.Children.Add(input); Fields.Children.Add(panel); return input;
    }
    public ComboBox Select(string label, IEnumerable<string> items, int index = 0)
    {
        var input = new ComboBox { ItemsSource = items.ToArray(), SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch };
        Fields.Children.Add(new TextBlock { Text = label }); Fields.Children.Add(input); return input;
    }
    public CheckBox Check(string label, bool value)
    { var input = new CheckBox { Content = label, IsChecked = value }; Fields.Children.Add(input); return input; }
    public void Note(string text) => Fields.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 12 });
    public void Actions(Func<Task> save, string label = "保存", Func<Task>? reset = null)
    {
        _actions.Children.Clear();
        if (reset is not null)
        {
            var resetButton = new Button { Content = "重置", Classes = { "flat" }, HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(16, 6) };
            resetButton.Click += async (_, _) => { resetButton.IsEnabled = false; try { await reset(); _error.Text = ""; _error.IsVisible = false; } catch (Exception ex) { _error.Text = ex.Message; _error.IsVisible = true; } finally { resetButton.IsEnabled = true; } };
            _actions.Children.Add(resetButton);
        }
        var cancel = new Button { Content = "取消", Classes = { "flat" }, HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 6) };
        cancel.Click += (_, _) => Close(false);
        var ok = new Button { Content = label, Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        ok.Click += async (_, _) => { ok.IsEnabled = false; try { await save(); Close(true); } catch(Exception ex) { _error.Text = ex.Message; _error.IsVisible = true; } finally { ok.IsEnabled = true; } };
        _actions.Children.Add(cancel); _actions.Children.Add(ok);
        _actionBar.IsVisible = true;
    }
    public static Dictionary<string,string> ParseEnvironment(string? text)
    {
        var env = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim(); if (line.StartsWith('#') || line.Length == 0) { continue; }
            var split = line.IndexOf('='); if (split <= 0) { throw new ArgumentException("环境变量请按每行 KEY=VALUE 填写。"); }
            env[line[..split].Trim()] = line[(split+1)..];
        }
        return env;
    }
    public static string FormatEnvironment(IEnumerable<KeyValuePair<string,string>> env) => string.Join("\n", env.Select(x => $"{x.Key}={x.Value}"));
    public static List<string> ParseArguments(string? value)
    {
        // A JSON array preserves spaces and quoting without passing through a shell.
        if (string.IsNullOrWhiteSpace(value)) { return []; }
        return System.Text.Json.JsonSerializer.Deserialize(value, DesktopJsonContext.Instance.ListString) ?? [];
    }
}
