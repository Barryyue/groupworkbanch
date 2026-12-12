using Avalonia;
using Avalonia.Markup.Xaml;
using AtomUI;
namespace TermFold.Desktop;
public sealed partial class App : Application
{
    public override void Initialize() { AvaloniaXamlLoader.Load(this); Localization.Strings.ApplyResources(this); }
    public override void RegisterServices() { base.RegisterServices(); ApplicationStartup.Attach(this); }
}
