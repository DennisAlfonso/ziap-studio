using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Documents;

public sealed record MapDrawingWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
    public required IReadOnlyList<MapDrawingMapInfo> Maps { get; init; }
    public required JsonArray Tilesets { get; init; }
    public int TileSize { get; init; } = 48;
}
public sealed record MapDrawingMapInfo(int Id, string Name, int ParentId, int Order, bool Exists);
public sealed record MapDrawingMapData(int MapId, JsonObject Map, JsonObject Entry, int Revision, string? Error, MapDrawingComparison? Comparison = null);
public sealed record MapDrawingComparison(JsonObject? AppliedEntry, bool HasAppliedMap, string? Error = null);
