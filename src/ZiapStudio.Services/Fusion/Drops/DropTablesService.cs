using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Drops;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Localization;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Fusion.Drops;

public sealed class DropTablesService(FileSystemService fs, AtomicJsonFileWriter writer)
{
    public const string FileName = "FHD_DropTables.json";
    public async Task<IReadOnlyList<int>> ReadBindingIdsAsync(ZiapProject project)
    {
        var path = Path.Combine(project.Path, "data", FileName); if (!fs.FileExists(path)) return [];
        try { var root = JsonNode.Parse(await fs.ReadAllTextAsync(path)); return (root?["synthChests"] as JsonArray ?? []).OfType<JsonObject>().Select(b => DropTablesCatalog.Int(b["itemId"])).Where(id => id > 0).ToArray(); }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { return []; }
    }
    public async Task<DropTablesDocument> LoadAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken ct = default)
    {
        var path = Path.Combine(project.Path, "data", FileName); var bytes = await fs.ReadAllBytesAsync(path, ct);
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("Atteso un catalogo premi JSON.");
        var items = new List<DropItemOption>(); var resolver = new CompositeLocalizationTextResolver(new LocalizationService([new FusionLocalizationProvider(fs)]));
        foreach (var (kind, name) in new[] { ("item", "Items"), ("weapon", "Weapons"), ("armor", "Armors") })
        {
            var db = Path.Combine(project.Path, "data", name + ".json"); if (!fs.FileExists(db)) continue;
            foreach (var row in (JsonNode.Parse(await fs.ReadAllTextAsync(db, ct)) as JsonArray ?? []).OfType<JsonObject>())
            {
                var id = DropTablesCatalog.Int(row["id"]); var title = DropTablesCatalog.Text(row["name"]); if (id <= 0 || string.IsNullOrWhiteSpace(title)) continue;
                items.Add(new(kind, id, (await resolver.ResolveAsync(project.Path, title, cancellationToken: ct)).DisplayText, DropTablesCatalog.Int(row["iconIndex"], 0), kind == "item" && DropTablesCatalog.HasChestTag(DropTablesCatalog.Text(row["note"]))));
            }
        }
        var registry = await new RpgMakerPluginRegistryService(fs).LoadAsync(project, ct);
        bool Active(string name) => registry.Any(p => p.IsActive && RpgMakerPluginRegistryService.PluginNameEquals(p.Name, name));
        return new DropTablesDocument { Descriptor = descriptor, Catalog = root, Items = items, IconSetPath = Path.Combine(project.Path, "img", "system", "IconSet.png"), PluginActive = Active("FHD_DropTables") && Active("CGMZ_DropTables"),
            Snapshot = new DocumentSourceSnapshot { SourcePath = path, ContentHash = Convert.ToHexString(SHA256.HashData(bytes)), Length = bytes.Length, LoadedAtUtc = DateTimeOffset.UtcNow, LastWriteTimeUtc = fs.GetLastWriteTimeUtc(path) } };
    }
    public static byte[] Serialize(JsonObject root) => Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    public async Task<DocumentSaveResult> SaveAsync(DropTablesDocument document, JsonObject root, CancellationToken ct = default)
    {
        var errors = DropTablesCatalog.Analyze(root, document.Items).Diagnostics.Where(i => i.IsError).ToArray();
        if (errors.Length > 0) return new() { Status = DocumentSaveStatus.ValidationFailed, Message = string.Join("\n", errors.Select(i => i.Path + ": " + i.Message)) };
        try { await writer.WriteAsync(document.Snapshot.SourcePath, Serialize(root), document.Snapshot.ContentHash, ct); return new() { Status = DocumentSaveStatus.Saved, Message = "Tabelle premi salvate." }; }
        catch (ExternalDocumentModificationException e) { return new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message }; }
        catch (ProjectWriteException e) { return new() { Status = e.Failure == ProjectWriteFailure.ExternalModification ? DocumentSaveStatus.ExternalModification : DocumentSaveStatus.Failed, Message = e.Message }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new() { Status = DocumentSaveStatus.Failed, Message = e.Message }; }
    }
}
