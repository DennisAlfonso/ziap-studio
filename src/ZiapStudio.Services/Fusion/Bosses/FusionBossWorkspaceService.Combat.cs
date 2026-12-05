using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Bosses;
using ZiapStudio.Core.Models;

namespace ZiapStudio.Services.Fusion.Bosses;

// Dati di boss e nemici: il database di RPG Maker, i nomi per mostrare gli ID e i
// collegamenti tra scontri e nemici.
public sealed partial class FusionBossWorkspaceService
{
    /// <summary>Enemies.json come lo vede il workspace: radice modificabile e istantanea per i conflitti.</summary>
    private sealed record EnemyDatabaseSource(JsonArray Root, DocumentSourceSnapshot Snapshot);

    private async Task<EnemyDatabaseSource?> LoadEnemyDatabaseAsync(
        ZiapProject project,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(project.Path, "data", "Enemies.json");
        if (!_fileSystem.FileExists(path))
        {
            return null;
        }
        try
        {
            var bytes = await _fileSystem.ReadAllBytesAsync(path, cancellationToken);
            if (JsonNode.Parse(bytes) is not JsonArray root)
            {
                return null;
            }
            return new EnemyDatabaseSource(
                root,
                new DocumentSourceSnapshot
                {
                    SourcePath = path,
                    LoadedAtUtc = DateTimeOffset.UtcNow,
                    LastWriteTimeUtc = _fileSystem.GetLastWriteTimeUtc(path),
                    Length = bytes.LongLength,
                    ContentHash = Convert.ToHexString(SHA256.HashData(bytes)),
                });
        }
        catch (JsonException)
        {
            // Un Enemies.json illeggibile non deve impedire di aprire lo scontro: si lavora senza.
            return null;
        }
    }

    private async Task<FusionBossLookups> LoadLookupsAsync(
        ZiapProject project,
        JsonArray? enemies,
        CancellationToken cancellationToken)
    {
        var items = await LoadNamesAsync(project, "Items.json", cancellationToken);
        var weapons = await LoadNamesAsync(project, "Weapons.json", cancellationToken);
        var armors = await LoadNamesAsync(project, "Armors.json", cancellationToken);
        var enemyNames = new Dictionary<int, string>();
        if (enemies is not null)
        {
            foreach (var node in enemies)
            {
                if (node is JsonObject record &&
                    FusionBossJson.AsNumber(record["id"]) is { } id &&
                    FusionBossJson.AsString(record["name"]) is { } name)
                {
                    enemyNames[(int)id] = name;
                }
            }
        }
        return new FusionBossLookups
        {
            Items = items,
            Weapons = weapons,
            Armors = armors,
            Enemies = enemyNames,
        };
    }

    private async Task<IReadOnlyDictionary<int, string>> LoadNamesAsync(
        ZiapProject project,
        string fileName,
        CancellationToken cancellationToken)
    {
        var records = await LoadIndexedArrayAsync(
            Path.Combine(project.Path, "data", fileName),
            cancellationToken);
        return records.ToDictionary(
            pair => pair.Key,
            pair => ReadString(pair.Value, "name") ?? string.Empty);
    }

    /// <summary>
    /// Quali nemici partecipano a ciascuno scontro: il boss, quelli legati all'arena (scudo
    /// compreso) e quelli richiamati dalle ondate. Un nemico compare una volta sola, con il
    /// ruolo più importante (boss, poi scudo, poi aiuto).
    /// </summary>
    private static IReadOnlyList<FusionBossEncounterEntityLink> BuildEncounterEntityLinks(
        IReadOnlyDictionary<string, JsonElement> encounters,
        IReadOnlyDictionary<string, JsonElement> arenas,
        IReadOnlyDictionary<string, JsonElement> bosses,
        IReadOnlyDictionary<string, JsonElement> entities)
    {
        var result = new List<FusionBossEncounterEntityLink>();
        foreach (var (encounterId, encounter) in encounters)
        {
            var links = new List<FusionBossEncounterEntityLink>();
            void Add(string? entityId, FusionBossEntityRole role, string origin)
            {
                if (string.IsNullOrWhiteSpace(entityId) || !entities.ContainsKey(entityId))
                {
                    return;
                }
                var existingIndex = links.FindIndex(link =>
                    link.EntityId.Equals(entityId, StringComparison.OrdinalIgnoreCase));
                if (existingIndex >= 0)
                {
                    // Vince il ruolo più importante; l'origine resta quella della prima scoperta.
                    if (role < links[existingIndex].Role)
                    {
                        links[existingIndex] = links[existingIndex] with { Role = role };
                    }
                    return;
                }
                links.Add(new FusionBossEncounterEntityLink
                {
                    EncounterId = encounterId,
                    EntityId = entityId,
                    Role = role,
                    Origin = origin,
                });
            }

            var bossEntityId = ReadString(encounter, "boss") is { } bossId &&
                bosses.TryGetValue(bossId, out var boss)
                    ? ReadString(boss, "enemy")
                    : null;
            Add(bossEntityId, FusionBossEntityRole.Boss, "Boss dello scontro");

            foreach (var (_, arena) in arenas)
            {
                if (!string.Equals(ReadString(arena, "encounterId"), encounterId, StringComparison.OrdinalIgnoreCase) ||
                    !TryGetObject(arena, "bindings", out var bindings))
                {
                    continue;
                }
                var arenaName = ReadString(arena, "displayName") ?? "arena";
                foreach (var binding in bindings.EnumerateObject())
                {
                    var entityId = ReadString(binding.Value, "entityId");
                    var role = ReadString(binding.Value, "role");
                    var kind = entityId is not null && entityId.Equals(bossEntityId, StringComparison.OrdinalIgnoreCase)
                        ? FusionBossEntityRole.Boss
                        : string.Equals(role, "shield", StringComparison.OrdinalIgnoreCase)
                            ? FusionBossEntityRole.Shield
                            : FusionBossEntityRole.Support;
                    Add(entityId, kind, $"Arena «{arenaName}»");
                }
            }

            CollectEntityReferences(encounter, null, (entityId, origin) =>
                Add(entityId, FusionBossEntityRole.Support, origin));

            result.AddRange(links.OrderBy(link => link.Role));
        }
        return result;
    }

    /// <summary>Cerca, a qualunque profondità, le proprietà <c>enemyId</c>/<c>entityId</c> di uno scontro.</summary>
    private static void CollectEntityReferences(
        JsonElement element,
        string? waveName,
        Action<string, string> report)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String &&
                        (property.Name is "enemyId" or "entityId"))
                    {
                        if (property.Value.GetString() is { } entityId)
                        {
                            report(
                                entityId,
                                waveName is null ? "Richiamato durante lo scontro" : $"Ondata «{waveName}»");
                        }
                    }
                    else if (property.Name == "waveProfiles" && property.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var wave in property.Value.EnumerateObject())
                        {
                            CollectEntityReferences(wave.Value, wave.Name, report);
                        }
                    }
                    else
                    {
                        CollectEntityReferences(property.Value, waveName, report);
                    }
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectEntityReferences(item, waveName, report);
                }
                break;
        }
    }
}
