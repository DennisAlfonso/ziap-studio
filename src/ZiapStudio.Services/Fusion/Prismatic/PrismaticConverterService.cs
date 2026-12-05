using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Prismatic;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Fusion.Prismatic;

public sealed class PrismaticConverterService(FileSystemService fileSystem, AtomicJsonFileWriter writer)
{
    public async Task<PrismaticConverterDocument> LoadAsync(ZiapProject project, DocumentDescriptor descriptor, CancellationToken ct = default)
    {
        var path = Path.Combine(project.Path, "data", "FHD_PrismaticConverter.json");
        var bytes = await fileSystem.ReadAllBytesAsync(path, ct);
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("Il catalogo deve essere un oggetto JSON.");
        var options = new List<PrismaticItemOption>();
        var resolver = new CompositeLocalizationTextResolver(new LocalizationService([new FusionLocalizationProvider(fileSystem)]));
        foreach (var (kind, file) in new[] { ("item", "Items"), ("weapon", "Weapons"), ("armor", "Armors") })
        {
            var dbPath = Path.Combine(project.Path, "data", file + ".json");
            if (!fileSystem.FileExists(dbPath)) continue;
            var rows = JsonNode.Parse(await fileSystem.ReadAllTextAsync(dbPath, ct)) as JsonArray ?? [];
            foreach (var row in rows.OfType<JsonObject>())
            {
                var id = PrismaticConverterValidator.Integer(row["id"]); var name = PrismaticConverterValidator.Text(row["name"]);
                if (id > 0 && !string.IsNullOrWhiteSpace(name)) options.Add(new(kind, id, (await resolver.ResolveAsync(project.Path, name, cancellationToken: ct)).DisplayText));
            }
        }
        var registry = await new RpgMakerPluginRegistryService(fileSystem).LoadAsync(project, ct);
        var warnings = new List<string>();
        bool Active(string name) => registry.Any(p => p.IsActive && RpgMakerPluginRegistryService.PluginNameEquals(p.Name, name));
        if (!Active("FHD_PrismaticConverter")) warnings.Add("FHD_PrismaticConverter non è attivo: il catalogo resta modificabile, ma il menu non si apre nel gioco.");
        foreach (var name in new[] { "VisuMZ_2_ItemCraftingSys", "VisuMZ_1_ItemsEquipsCore" }) if (Active(name)) warnings.Add(name + " è attivo: verificare la convivenza con lo stack YEP/FHD.");
        var usable = new HashSet<int>();
        var tablesPlugin = registry.FirstOrDefault(p => p.IsActive && RpgMakerPluginRegistryService.PluginNameEquals(p.Name, "CGMZ_DropTables"));
        var inventory = registry.FirstOrDefault(p => p.IsActive && RpgMakerPluginRegistryService.PluginNameEquals(p.Name, "FHD_InventoryCore"));
        try
        {
            if (fileSystem.FileExists(Path.Combine(project.Path, "data", "FHD_DropTables.json")))
            {
                var drops = await new ZiapStudio.Services.Fusion.Drops.DropTablesService(fileSystem, writer).LoadAsync(project, new DocumentDescriptor(), ct);
                var analysis = ZiapStudio.Core.Fusion.Drops.DropTablesCatalog.Analyze(drops.Catalog, drops.Items);
                if (drops.PluginActive) foreach (var binding in (drops.Catalog["synthChests"] as JsonArray ?? []).OfType<JsonObject>())
                    if (analysis.UsableTableIds.Contains(ZiapStudio.Core.Fusion.Drops.DropTablesCatalog.Text(binding["tableId"]))) usable.Add(ZiapStudio.Core.Fusion.Drops.DropTablesCatalog.Int(binding["itemId"]));
            }
            else
            {
                // Older projects may still use CGMZ parameters. A central catalog,
                // when present, always owns the data and never merges the two.
                var ids = ParseStructs(tablesPlugin?.Parameters.GetValueOrDefault("Drop Tables")).Select(t => PrismaticConverterValidator.Text(t["Id"])).ToHashSet(StringComparer.Ordinal);
                foreach (var mapping in ParseStructs(inventory?.Parameters.GetValueOrDefault("synthChestMappings")))
                    if (ids.Contains(PrismaticConverterValidator.Text(mapping["dropTableId"])) && int.TryParse(PrismaticConverterValidator.Text(mapping["itemId"]), out var id)) usable.Add(id);
            }
        }
        catch (JsonException) { warnings.Add("I parametri delle tabelle premi o dell'inventario non sono leggibili."); }
        JsonObject? system = null;
        var systemPath = Path.Combine(project.Path, "data", "System.json");
        if (fileSystem.FileExists(systemPath)) system = JsonNode.Parse(await fileSystem.ReadAllTextAsync(systemPath, ct)) as JsonObject;
        return new PrismaticConverterDocument { Descriptor = descriptor, Catalog = root, Items = options, UsableSynthChests = usable, CompatibilityWarnings = warnings,
            SwitchCount = (system?["switches"] as JsonArray)?.Count ?? 0, VariableCount = (system?["variables"] as JsonArray)?.Count ?? 0,
            Snapshot = new DocumentSourceSnapshot { SourcePath = path, ContentHash = Convert.ToHexString(SHA256.HashData(bytes)), Length = bytes.Length, LoadedAtUtc = DateTimeOffset.UtcNow, LastWriteTimeUtc = fileSystem.GetLastWriteTimeUtc(path) } };
    }
    private static IEnumerable<JsonObject> ParseStructs(string? text) => (JsonNode.Parse(text ?? "[]") as JsonArray ?? []).Select(n => JsonNode.Parse(PrismaticConverterValidator.Text(n))).OfType<JsonObject>();

    public async Task<DocumentSaveResult> SaveAsync(PrismaticConverterDocument document, JsonObject root, CancellationToken ct = default)
    {
        var errors = PrismaticConverterValidator.Validate(root, document).Where(d => d.IsError).ToArray();
        if (errors.Length > 0) return new DocumentSaveResult { Status = DocumentSaveStatus.ValidationFailed, Message = string.Join("\n", errors.Select(e => e.Path + ": " + e.Message)) };
        var bytes = Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        try
        {
            await writer.WriteAsync(document.Snapshot.SourcePath, bytes, document.Snapshot.ContentHash, ct);
            return new DocumentSaveResult { Status = DocumentSaveStatus.Saved, Message = "Catalogo del Convertitore Prismatico salvato." };
        }
        catch (ExternalDocumentModificationException e) { return new DocumentSaveResult { Status = DocumentSaveStatus.ExternalModification, Message = e.Message }; }
        catch (ZiapStudio.Services.ProjectSafety.ProjectWriteException e) { return new DocumentSaveResult { Status = e.Failure == ZiapStudio.Services.ProjectSafety.ProjectWriteFailure.ExternalModification ? DocumentSaveStatus.ExternalModification : DocumentSaveStatus.Failed, Message = e.Message }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new DocumentSaveResult { Status = DocumentSaveStatus.Failed, Message = e.Message }; }
    }
}
