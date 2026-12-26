using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Documents;

public sealed record TraversalMapInfo(int Id, string Name, bool Enabled);

/// <summary>Quote del Traversal (data/fusion/traversal.json) sulle mappe vere.</summary>
public sealed record TraversalWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
    public required JsonObject Root { get; init; }
    public required string? ContentHash { get; init; }
    public required bool RuntimeInstalled { get; init; }
    /// <summary>Motore precedente al Traversal 0.28.0: su quel progetto serve ancora la nota di mappa.</summary>
    public bool EngineNeedsNote { get; init; }
    public required IReadOnlyList<TraversalMapInfo> Maps { get; init; }
    /// <summary>Nomi delle immagini di img/parallaxes, scorribili dietro a chi cade.</summary>
    public IReadOnlyList<string> Parallaxes { get; init; } = [];
}
