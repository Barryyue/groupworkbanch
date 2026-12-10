using AtomUI;
using AtomUI.Desktop.Controls;
using AtomUI.DesignLanguages.AntDesign;
using AtomUI.Desktop.Controls.Themes.AntDesign;
using Avalonia;
using Serilog;

namespace Workbench.Desktop;

internal static class Program
{
    public static readonly string DataDirectory = Environment.GetEnvironmentVariable("GROUPWORKBENCH_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GroupWorkbench");

    public static bool VerifyMode { get; private set; }
    [STAThread]
    public static void Main(string[] args)
    {
        VerifyMode = args.Contains("--verify-ui");
        Directory.CreateDirectory(DataDirectory);
        Log.Logger = new LoggerConfiguration().WriteTo.File(Path.Combine(DataDirectory, "logs", "desktop-.log"),
            rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7).CreateLogger();
        try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(args); }
        catch (Exception ex) { Log.Fatal(ex, "Desktop crashed"); throw; }
        finally { Log.CloseAndFlush(); }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseAtomUIPlatformDetect().WithAtomUIDefaultOptions()
        .UseAtomUI(builder =>
        {
            builder.WithApplicationId("GroupWorkbench");
            builder.UseDesktopControls();
            builder.UseAntDesign(ant => ant.WithDefaultTheme(AntDesignThemes.DaybreakBlue).AddDesktopControls());
            builder.WithInitialDesignLanguage<AntDesignLanguage>();
            builder.UseMainWindow(_ => Task.FromResult<Avalonia.Controls.Window>(new MainWindow()));
        }).LogToTrace();
}
