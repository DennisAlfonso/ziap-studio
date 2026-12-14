using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Documents;

public sealed record MapLinksWorkspaceDocument : StudioDocument
{
    public required string ProjectPath { get; init; }
    public required JsonObject Catalog { get; init; }
    public required IReadOnlyDictionary<string, string> SourceHashes { get; init; }
}
