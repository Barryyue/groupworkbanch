using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AButton = AtomUI.Desktop.Controls.Button;

namespace Workbench.Desktop;

internal sealed class FormDialog : Window
{
    public StackPanel Fields { get; } = new() { Spacing = 14 };
    private readonly TextBlock _error = new() { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap };
    public FormDialog(string title, double width = 560)
    {
        Title = title; Width = width; MaxHeight = 760; SizeToContent = SizeToContent.Height;
        WindowDecorations = WindowDecorations.None;
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(false); } }, RoutingStrategies.Tunnel);
        CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var outer = new StackPanel { Margin = new Thickness(26), Spacing = 20 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var heading = new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        heading.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        var close = new AButton { Content = "×", Padding = new Thickness(10, 4) };
        ToolTip.SetTip(close, "关闭 · Esc");
        close.Click += (_, _) => Close(false);
        Grid.SetColumn(close, 1); header.Children.Add(heading); header.Children.Add(close);
        outer.Children.Add(header);
        outer.Children.Add(Fields); outer.Children.Add(_error);
        Content = new ScrollViewer { Content = outer, MaxHeight = 750 };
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
    public void Actions(Func<Task> save, string label = "保存")
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        var cancel = new AButton { Content = "取消" }; cancel.Click += (_, _) => Close(false);
        var ok = new AButton { Content = label, ButtonType = AtomUI.Desktop.Controls.ButtonType.Primary };
        ok.Click += async (_, _) => { ok.IsEnabled = false; try { await save(); Close(true); } catch(Exception ex) { _error.Text = ex.Message; } finally { ok.IsEnabled = true; } };
        buttons.Children.Add(cancel); buttons.Children.Add(ok); Fields.Children.Add(buttons);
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
