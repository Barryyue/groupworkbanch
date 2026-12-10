namespace Workbench.Desktop;

internal sealed record AppThemePreset(string Id, string Name, AppThemePalette Dark, AppThemePalette Light);

internal sealed record AppThemePalette(
    string Canvas,
    string Surface,
    string Raised,
    string Line,
    string Ink,
    string Muted,
    string Accent);

internal static class AppThemeCatalog
{
    public static IReadOnlyList<AppThemePreset> Presets { get; } =
    [
        new("workbench", "GroupWorkbench",
            new("#11151B", "#191E26", "#222A36", "#2B3442", "#DEE5EF", "#8995A7", "#719DFF"),
            new("#FAFBFD", "#F1F3F7", "#E5EAF2", "#D5DBE5", "#1D2838", "#647188", "#356FE0")),
        new("vscode", "VS Code",
            new("#1E1E1E", "#252526", "#2D2D30", "#3E3E42", "#CCCCCC", "#858585", "#007ACC"),
            new("#FFFFFF", "#F3F3F3", "#EAEAEA", "#D4D4D4", "#333333", "#767676", "#007ACC")),
        new("idea", "IntelliJ IDEA",
            new("#2B2B2B", "#323232", "#3C3F41", "#4C5052", "#A9B7C6", "#808080", "#589DF6"),
            new("#F7F8FA", "#FFFFFF", "#EAF2FF", "#D7DBE2", "#202124", "#687385", "#3574F0")),
        new("atom", "Atom",
            new("#282C34", "#21252B", "#2C313A", "#3E4451", "#ABB2BF", "#7F848E", "#61AFEF"),
            new("#FAFAFA", "#F0F0F0", "#E5E5E6", "#D0D0D0", "#383A42", "#696C77", "#4078F2")),
        new("github", "GitHub",
            new("#0D1117", "#161B22", "#21262D", "#30363D", "#E6EDF3", "#8B949E", "#2F81F7"),
            new("#FFFFFF", "#F6F8FA", "#EAEEF2", "#D0D7DE", "#1F2328", "#656D76", "#0969DA"))
    ];

    public static AppThemePreset Default => Presets[0];

    public static int IndexOf(string? id)
    {
        for (var i = 0; i < Presets.Count; i++)
            if (string.Equals(Presets[i].Id, id, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }

    public static AppThemePalette Resolve(string? id, bool dark)
    {
        var preset = Presets[IndexOf(id)];
        return dark ? preset.Dark : preset.Light;
    }
}
