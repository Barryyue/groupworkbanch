using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workbench.Data;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, PropertyNameCaseInsensitive = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip)]
[JsonSerializable(typeof(ProjectProfile))]
[JsonSerializable(typeof(ToolProfile))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(PaneNode))]
[JsonSerializable(typeof(SavedLayout))]
[JsonSerializable(typeof(ProjectLaunchPlan))]
[JsonSerializable(typeof(SessionMetadata))]
[JsonSerializable(typeof(WorkbenchSnapshot))]
internal partial class DataJsonContext : JsonSerializerContext
{
    public static DataJsonContext Instance { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
    });
}
