using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace TermFold.Desktop.Localization;

/// <summary>
/// Resolves a localized string key as a <see cref="DynamicResourceExtension" /> (<c>L10n.&lt;Key&gt;</c>)
/// so AXAML labels and tooltips update live when the user switches language.
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    public string Key { get; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new DynamicResourceExtension($"L10n.{Key}").ProvideValue(serviceProvider);
}
