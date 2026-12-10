using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace Workbench.Desktop;

public sealed partial class MainWindow
{
    private void ToggleSidebarClick(object? sender, RoutedEventArgs e) => ToggleSidebar();

    /// <summary>Zed-style dock toggle: keeps the terminal area as the primary surface.</summary>
    internal void ToggleSidebar()
    {
        _settings.SidebarCollapsed = !_settings.SidebarCollapsed;
        _store.SaveSettings(_settings);
        ApplySidebarState();
    }

    internal const double DefaultSidebarWidth = 248;
    private bool _resizingSidebar;

    internal double ClampedSidebarWidth => Math.Clamp(double.IsFinite(_settings.SidebarWidth) ? _settings.SidebarWidth : DefaultSidebarWidth, 160, 480);

    internal void ApplySidebarState()
    {
        if (this.FindControl<Grid>("BodyGrid") is not { } body) return;
        var collapsed = _settings.SidebarCollapsed;
        body.ColumnDefinitions = collapsed
            ? new ColumnDefinitions("0,0,*,Auto")
            : new ColumnDefinitions($"{ClampedSidebarWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)},6,*,Auto");
        if (this.FindControl<Border>("SidebarPane") is { } sidebar) sidebar.IsVisible = !collapsed;
        if (this.FindControl<Grid>("SidebarSplitter") is { } splitter) splitter.IsVisible = !collapsed;
        if (this.FindControl<Button>("SidebarToggleButton") is { } toggle) ToolTip.SetTip(toggle, collapsed ? "展开左侧面板 · Ctrl+B" : "收起左侧面板 · Ctrl+B");
    }

    internal void UseSidebarWidth(double width, bool persist = true)
    {
        _settings.SidebarWidth = Math.Clamp(width, 160, 480);
        if (_settings.SidebarCollapsed) _settings.SidebarCollapsed = false;
        ApplySidebarState();
        // Dragging updates the column on every pointer move; only the release writes SQLite.
        if (persist) _store.SaveSettings(_settings);
    }

    private void PersistSidebarWidth() => _store.SaveSettings(_settings);

    private void SidebarSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) { UseSidebarWidth(DefaultSidebarWidth); return; }
        _resizingSidebar = true;
        e.Pointer.Capture((IInputElement)sender!);
        e.Handled = true;
    }

    private void SidebarSplitterMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizingSidebar) return;
        var position = e.GetPosition(this);
        UseSidebarWidth(position.X, persist: false);
    }

    private void SidebarSplitterReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizingSidebar) return;
        _resizingSidebar = false;
        e.Pointer.Capture(null);
        PersistSidebarWidth();
    }

    private void FilterToggleClick(object? sender, RoutedEventArgs e) => ToggleProjectFilter();

    internal void ToggleProjectFilter()
    {
        // The field lives inside the search row; its own IsVisible stays true while that row is hidden,
        // so the toggle must look at the row or the click would "close" an already hidden search.
        var searchVisible = this.FindControl<Grid>("SidebarSearch") is { IsVisible: true };
        ShowProjectFilter(!searchVisible);
    }

    private void CloseFilterClick(object? sender, RoutedEventArgs e) => ShowProjectFilter(false);

    /// <summary>The search field takes over the header row, then the row returns to its normal icons.</summary>
    internal void ShowProjectFilter(bool show)
    {
        if (this.FindControl<TextBox>("ProjectFilter") is not { } filter) return;
        if (_settings.SidebarCollapsed && show) { _settings.SidebarCollapsed = false; ApplySidebarState(); }
        if (this.FindControl<Grid>("SidebarHeader") is { } header) header.IsVisible = !show;
        if (this.FindControl<Grid>("SidebarSearch") is { } search) search.IsVisible = show;
        if (show) { filter.Focus(); filter.SelectAll(); }
        else if (!string.IsNullOrEmpty(filter.Text)) { filter.Text = ""; }
        else RenderNavigation();
    }

    private void FilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Escape or Key.Enter)) return;
        e.Handled = true;
        ShowProjectFilter(false);
    }
}
