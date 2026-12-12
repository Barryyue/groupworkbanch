using AtomUI.Controls;
using AtomUI.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace TermFold.Desktop;

/// <summary>
/// A modal form window built from AtomUI parts: an <see cref="AtomUI.Desktop.Controls.Window" /> for the frame and
/// title bar (only the close caption is shown), a vertical <see cref="Form" /> for the fields and a footer with the
/// primary and secondary actions. The save callback runs before the window closes; an exception it throws keeps the
/// window open and shows its message above the buttons.
/// </summary>
internal sealed class FormDialog : Window
{
    public Form Fields { get; } = new()
    {
        FormLayout = FormLayout.Vertical, IsShowColon = false, RequiredMark = FormRequiredMark.Hidden
    };
    private readonly Alert _error = new() { Type = AlertType.Error, IsShowIcon = true, IsVisible = false };
    private readonly StackPanel _extraContent = new() { Spacing = 10 };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
    private readonly Control _actionBar;
    /// <summary>Lets a child dialog consume Escape (for example while recording a shortcut).</summary>
    internal Func<bool>? EscapeHook;

    public FormDialog(string title, double width = 560)
    {
        Title = title;
        Width = width;
        MaxHeight = 760;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        IsMinimizeCaptionButtonVisible = false;
        IsMaximizeCaptionButtonVisible = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape)
            {
                return;
            }
            e.Handled = true;
            if (EscapeHook?.Invoke() == true)
            {
                return;
            }
            Close(false);
        }, RoutingStrategies.Tunnel);
        Opened += (_, _) => this.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault()?.Focus();

        // The footer sits outside the scroll area so Save/Reset stay visible in long forms.
        _actionBar = new StackPanel
        {
            Name = "DialogActionBar", IsVisible = false, Spacing = 8, Margin = new Thickness(24, 0, 24, 16),
            Children = { new Separator(), _error, _actions }
        };
        var shell = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var body = new StackPanel { Spacing = 12, Children = { Fields, _extraContent } };
        shell.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(24, 12, 24, 8), Child = body }, MaxHeight = 680 });
        Grid.SetRow(_actionBar, 1);
        shell.Children.Add(_actionBar);
        Content = shell;
    }

    /// <summary>Adds any control as its own row of the form.</summary>
    public T Add<T>(T content) where T : Control
    {
        // AtomUI FormItem requires its Content to implement IFormItemAware; layout containers
        // (StackPanel, ScrollViewer) go into _extraContent below the form, preserving order once started.
        if (content is IFormItemAware && _extraContent.Children.Count == 0)
        {
            Fields.Items.Add(new FormItem { Content = content });
        }
        else
        {
            _extraContent.Children.Add(content);
        }
        return content;
    }

    /// <summary>A labelled text field; <paramref name="multiline" /> gives a growing <see cref="TextArea" />.</summary>
    public TextBox Text(string label, string? value = null, string? hint = null, bool multiline = false)
    {
        TextBox input = multiline
            ? new TextArea { Text = value ?? "", PlaceholderText = hint, MinLines = 3, MaxLines = 8, IsAutoSize = true }
            : new LineEdit { Text = value ?? "", PlaceholderText = hint };
        Fields.Items.Add(new FormItem { LabelText = label, Content = input });
        return input;
    }

    public ChoiceField Select(string label, IEnumerable<string> items, int index = 0)
    {
        var field = new ChoiceField(items, index);
        Fields.Items.Add(new FormItem { LabelText = label, Content = field.Control });
        return field;
    }

    public CheckBox Check(string label, bool value) => Add(new CheckBox { Content = label, IsChecked = value });

    public void Note(string text) => Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Classes = { "secondary", "status" } });

    public void Actions(Func<Task> save, string? label = null, Func<Task>? reset = null)
    {
        _actions.Children.Clear();
        if (reset is not null)
        {
            var resetButton = new Button { Content = Localization.Strings.T("Dialog.Reset") };
            resetButton.Click += async (_, _) =>
            {
                resetButton.IsEnabled = false;
                try
                {
                    await reset();
                    _error.IsVisible = false;
                }
                catch (Exception ex)
                {
                    ShowError(ex);
                }
                finally
                {
                    resetButton.IsEnabled = true;
                }
            };
            _actions.Children.Add(resetButton);
        }
        var cancel = new Button { Content = Localization.Strings.T("Dialog.Cancel") };
        cancel.Click += (_, _) => Close(false);
        var ok = new Button { Content = label ?? Localization.Strings.T("Dialog.Save"), ButtonType = ButtonType.Primary, IsDefault = true };
        ok.Click += async (_, _) =>
        {
            ok.IsLoading = true;
            try
            {
                await save();
                Close(true);
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
            finally
            {
                ok.IsLoading = false;
            }
        };
        _actions.Children.Add(cancel);
        _actions.Children.Add(ok);
        _actionBar.IsVisible = true;
    }

    private void ShowError(Exception ex)
    {
        _error.Message = ex.Message;
        _error.IsVisible = true;
    }

    public static Dictionary<string,string> ParseEnvironment(string? text)
    {
        var env = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim(); if (line.StartsWith('#') || line.Length == 0) { continue; }
            var split = line.IndexOf('='); if (split <= 0) { throw new ArgumentException(Localization.Strings.T("Dialog.EnvFormatErr")); }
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

/// <summary>
/// A single-choice <see cref="AtomUI.Desktop.Controls.Select" /> over a fixed list of labels, addressed by index the
/// way the settings code stores its choices.
/// </summary>
internal sealed class ChoiceField
{
    private readonly SelectOption[] _options;

    public ChoiceField(IEnumerable<string> labels, int index)
    {
        _options = labels.Select(label => new SelectOption { Header = label }).ToArray();
        Control = new AtomUI.Desktop.Controls.Select { OptionsSource = _options, HorizontalAlignment = HorizontalAlignment.Stretch };
        SelectedIndex = index;
        Control.SelectionChanged += (_, _) => SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public AtomUI.Desktop.Controls.Select Control { get; }

    public int SelectedIndex
    {
        get => Control.SelectedOption is SelectOption option ? Array.IndexOf(_options, option) : -1;
        set => Control.SelectedOption = value >= 0 && value < _options.Length ? _options[value] : null;
    }

    public event EventHandler? SelectionChanged;
}
