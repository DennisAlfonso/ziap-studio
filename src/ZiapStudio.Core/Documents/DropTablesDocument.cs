using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;

namespace ZiapStudio.Core.Documents;

public sealed record DropTablesDocument : StudioDocument
{
    public required JsonObject Catalog { get; init; }
    public required DocumentSourceSnapshot Snapshot { get; init; }
    public IReadOnlyList<DropItemOption> Items { get; init; } = [];
    public bool PluginActive { get; init; }
    public string IconSetPath { get; init; } = "";
}

public sealed record DropItemOption(string Kind, int Id, string Name, int IconIndex = 0, bool ChestTagged = false)
{
    public override string ToString() => $"{Name} · #{Id}";
}

public sealed record DropTableDiagnostic(string Path, string Message, bool IsError, string? TableId = null);
public sealed record DropTablesAnalysis(IReadOnlyList<DropTableDiagnostic> Diagnostics, IReadOnlySet<string> UsableTableIds);
