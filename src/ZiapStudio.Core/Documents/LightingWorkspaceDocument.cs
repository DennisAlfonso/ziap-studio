using ZiapStudio.Core.Lighting;

namespace ZiapStudio.Core.Documents;

public sealed record LightingWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
    public required string PluginName { get; init; }
    public required string PluginPath { get; init; }
    public required string PluginHash { get; init; }
    public required string RegistryHash { get; init; }
    public required string PluginVersion { get; init; }
    public required IReadOnlyDictionary<string, string> Parameters { get; init; }
    public required IReadOnlyList<LightingMapInfo> Maps { get; init; }
    public IReadOnlyList<string> VisualPlugins { get; init; } = [];
}

public sealed record LightingMapInfo(int Id, string Name, int ParentId, int Order)
{
    public string DisplayName => $"{Id:000} · {Name}";
}
