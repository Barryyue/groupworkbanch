using Avalonia;
using Avalonia.Markup.Xaml;
using AtomUI;
namespace Workbench.Desktop;
public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void RegisterServices() { base.RegisterServices(); ApplicationStartup.Attach(this); }
}
