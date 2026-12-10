using System.Text.Json;
using System.Text.Json.Serialization;
using Workbench.Data;

namespace Workbench.Desktop;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, WriteIndented = true, PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip)]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(PaneNode))]
[JsonSerializable(typeof(List<Workbench.Data.PaneNode>))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(UiVerificationResult))]
[JsonSerializable(typeof(AppSettings))]
internal partial class DesktopJsonContext : JsonSerializerContext
{
    public static DesktopJsonContext Instance { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
    });
}

internal sealed record UiVerificationResult(bool Passed, IReadOnlyList<string> Checks, string? Error = null);
