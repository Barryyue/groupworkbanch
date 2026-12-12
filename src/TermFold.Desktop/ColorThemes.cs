using AtomUI;
using AtomUI.DesignLanguages.AntDesign;
using AtomUI.Theme;
using AtomUI.Theme.Languages;
using Avalonia;

namespace TermFold.Desktop;

/// <summary>
/// The colour presets the settings dialog offers. Each preset is an AtomUI theme definition in
/// <c>Themes/&lt;id&gt;.theme.xml</c>, compiled into the app's theme package; this class only fixes the order the
/// presets are listed in and builds the selection that applies one. Names come from the theme catalog, so a preset
/// is described in exactly one place.
/// </summary>
internal static class ColorThemes
{
    public const string DefaultId = "termfold";

    /// <summary>Theme ids in display order. They are also the values stored in <c>AppSettings.ColorTheme</c>.</summary>
    public static IReadOnlyList<string> Ids { get; } = ["termfold", "vscode", "idea", "atom", "github"];

    /// <summary>Maps a stored id to a known preset; an unknown or empty id falls back to the default preset.</summary>
    public static string Normalize(string? id) =>
        id is not null && Ids.Contains(id, StringComparer.OrdinalIgnoreCase)
            ? Ids.First(known => string.Equals(known, id, StringComparison.OrdinalIgnoreCase))
            : DefaultId;

    public static int IndexOf(string? id) => Ids.ToList().IndexOf(Normalize(id));

    /// <summary>The display name from the theme catalog, or the id while the catalog is not available yet.</summary>
    public static string Name(string id) =>
        Application.Current?.GetThemeManager()?.Themes.FirstOrDefault(theme => theme.Id == id)?.Name ?? id;

    /// <summary>
    /// The full selection TermFold runs: Ant Design, the preset, the appearance and the compact density. A terminal
    /// workbench is dense by nature, so compact applies everywhere instead of per control.
    /// </summary>
    public static ThemeSelection Selection(string? id, bool dark) =>
        ThemeSelection.Of<AntDesignLanguage>()
            .WithTheme(Normalize(id))
            .WithAppearance(dark ? ThemeAppearance.Dark : ThemeAppearance.Light)
            .WithDensity(DesignDensity.Compact);
}
