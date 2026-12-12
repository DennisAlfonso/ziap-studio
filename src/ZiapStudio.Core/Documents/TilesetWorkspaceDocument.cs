using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Documents;

public sealed record TilesetWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
}

public sealed record TilesetFlagEdit(int TilesetId, int TileId, int Mask, int Value);
