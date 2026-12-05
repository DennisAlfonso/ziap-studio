using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;

namespace ZiapStudio.Core.Documents;

public sealed record PrismaticConverterDocument : StudioDocument
{
    public required JsonObject Catalog { get; init; }
    public required DocumentSourceSnapshot Snapshot { get; init; }
    public IReadOnlyList<PrismaticItemOption> Items { get; init; } = [];
    public IReadOnlySet<int> UsableSynthChests { get; init; } = new HashSet<int>();
    public IReadOnlyList<string> CompatibilityWarnings { get; init; } = [];
    public int SwitchCount { get; init; }
    public int VariableCount { get; init; }
}

public sealed record PrismaticItemOption(string Kind, int Id, string Name)
{
    public string Key => $"{Kind}:{Id}";
    public override string ToString() => $"{Name} · {Kind} #{Id}";
}

public sealed record PrismaticDiagnostic(string Path, string Message, bool IsError = true);
