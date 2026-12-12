using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Documents;

public sealed record CollisionWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
    public required string RegistryHash { get; init; }
    public required IReadOnlyList<CollisionMapInfo> Maps { get; init; }
    public required IReadOnlyList<CollisionPluginInfo> Plugins { get; init; }
    public IReadOnlyList<string> Diagnostics { get; init; } = [];
}

public sealed record CollisionMapInfo(int Id, string Name, int ParentId, int Order, bool Exists);
public sealed record CollisionPluginInfo(string Name, int Order, bool Active, bool Exists,
    string SourcePath, string Hash, IReadOnlyDictionary<string, string> Parameters);
public sealed record CollisionMapData(int MapId, JsonObject Map, string SourceHash,
    IReadOnlyList<string> Diagnostics, bool HasMapDrawingData = true, JsonObject? TilesetCollisions = null);
