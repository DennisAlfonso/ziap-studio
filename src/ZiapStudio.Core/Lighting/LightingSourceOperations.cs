using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Lighting;

public sealed record LightingSourceActions(bool CanDelete, string DeleteReason);
public sealed record LightingLightCopy(int MapId, int EventId, string Tag, IReadOnlyList<LightingCondition> Conditions, int Direction = 2);

public sealed partial class LightingMapSession
{
    private const string LightOwnerMarker = "ZIAP_LIGHT_SOURCE_V1";
    private static JsonArray OwnedLightList() => new(Command(108, new JsonArray(LightOwnerMarker)), Command(0, []));
    private static bool IsOwnedLightList(JsonNode? list) => JsonNode.DeepEquals(list, OwnedLightList());
    private static bool IsEmptyLightList(JsonNode? list) => IsOwnedLightList(list) || JsonNode.DeepEquals(list, new JsonArray(Command(0, [])));

    public LightingSourceActions GetSourceActions(string key)
    {
        const string protectedEvent = "Eliminabile solo una fonte ZIAP dedicata, senza grafica, movimento, altre pagine, note o comandi aggiunti. Puoi copiare la sola luce.";
        var source = GetSources().SingleOrDefault(s => s.Key == key);
        if (source is null || source.PageIndex is not null) return new(false, protectedEvent);
        var index = int.Parse(key.Split(':')[0]);
        var ev = WorkingState["events"]![index]!.AsObject();
        if (index != source.EventId || WorkingState["events"]!.AsArray().OfType<JsonObject>().Count(e => e["id"]?.GetValue<int>() == source.EventId) != 1 ||
            GetSources().Count(s => s.EventId == source.EventId) != 1 || !IsDedicatedShape(ev) || !HasOnlyStandardFields(ev) ||
            (ev["note"]?.GetValue<string>() ?? "").Trim() != Wrap(source.Tag)) return new(false, protectedEvent);
        var page = ev["pages"]![0]!;
        // Older ZIAP lights predate the ownership comment. Their name is accepted only
        // together with the complete empty dedicated-event shape, never on its own.
        var emptyOwned = page["trigger"]?.GetValue<int>() == 0 && IsEmptyLightList(page["list"]) &&
            (IsOwnedLightList(page["list"]) || ev["name"]?.GetValue<string>() == "ZIAP · Luce");
        var controlledOwned = ReadManaged(ev) is not null && GetWhen(key).Supported;
        return emptyOwned || controlledOwned ? new(true, "Elimina l’intero evento luce. Puoi annullare con Ctrl+Z.") : new(false, protectedEvent);
    }

    private static bool HasOnlyStandardFields(JsonObject ev)
    {
        var prototype = CreateEvent(1, "", "", 0, 0, 0, new JsonArray(Command(0, [])));
        var page = ev["pages"]![0]!.AsObject(); var standardPage = prototype["pages"]![0]!.AsObject();
        static bool SameKeys(JsonObject actual, JsonObject standard) => actual.Count == standard.Count && actual.All(p => standard.ContainsKey(p.Key));
        return SameKeys(ev, prototype) && SameKeys(page, standardPage) &&
            new[] { "conditions", "image", "moveRoute" }.All(key => page[key] is JsonObject obj && SameKeys(obj, standardPage[key]!.AsObject())) &&
            JsonNode.DeepEquals(page["moveRoute"]!["list"], standardPage["moveRoute"]!["list"]);
    }

    public void DeleteLight(string key)
    {
        RequireEditable();
        var actions = GetSourceActions(key);
        if (!actions.CanDelete) throw new InvalidOperationException(actions.DeleteReason);
        // Preserve the slot: neither event IDs nor existing references may shift or be reused.
        Set($"/events/{int.Parse(key.Split(':')[0])}", null);
    }

    public LightingLightCopy CaptureLightCopy(string key, int? direction = null)
    {
        var source = GetSources().SingleOrDefault(s => s.Key == key) ?? throw new InvalidOperationException("La sorgente luce non esiste più.");
        var when = GetWhen(key);
        var tag = when.LightId is null ? source.Tag : source.Tag[..^(when.LightId.Length + 1)];
        // An existing gameplay event contributes only its light tag, never its pages,
        // graphics, movements, or other commands. Validated ZIAP conditions are portable.
        var pages = WorkingState["events"]![int.Parse(key.Split(':')[0])]!["pages"] as JsonArray;
        var pageIndex = source.PageIndex ?? 0;
        direction ??= pages is not null && pageIndex < pages.Count ? pages[pageIndex]?["image"]?["direction"]?.GetValue<int>() ?? 2 : 2;
        if (direction is not (2 or 4 or 6 or 8)) throw new InvalidOperationException("Direzione dell’evento non valida.");
        return new(MapId, source.EventId, tag, when.Supported ? when.Conditions.ToArray() : [], direction.Value);
    }

    public string PasteLight(LightingLightCopy copy, int x, int y, string killSwitch = "None", bool killSwitchAuto = false)
    {
        RequireEditable();
        if (copy.MapId != MapId) throw new InvalidOperationException("La copia appartiene a un’altra mappa. Copia nuovamente la luce nella mappa corrente.");
        if (copy.Direction is not (2 or 4 or 6 or 8)) throw new InvalidOperationException("Direzione della copia non valida.");
        var width = WorkingState["width"]!.GetValue<int>(); var height = WorkingState["height"]!.GetValue<int>();
        if (x < 0 || y < 0 || x >= width || y >= height) throw new InvalidOperationException("Posizione fuori dalla mappa.");
        var events = (JsonArray)WorkingState["events"]!.DeepClone(); var id = events.Count;
        events.Add(CreateEvent(id, "ZIAP · Luce", Wrap("light 150 #ffe599 B25"), x, y, 0, OwnedLightList()));
        events[id]!["pages"]![0]!["image"]!["direction"] = copy.Direction;
        // Staging needs event data only; do not clone the map's potentially huge tile layers.
        var draft = new JsonObject { ["width"] = width, ["height"] = height, ["events"] = events };
        var staged = new LightingMapSession(MapId, draft, SourceSnapshot, NoteKey);
        var key = $"{id}:note";
        staged.SetTag(key, copy.Tag);
        if (copy.Conditions.Count > 0)
            staged.SetWhen(key, copy.Conditions.Select(c => c.Kind == "selfSwitch" && c.TargetId == copy.EventId ? c with { TargetId = id } : c).ToArray(), killSwitch, killSwitchAuto);
        // Commit creation + ID regeneration + conditions in one undoable operation.
        Set("/events", staged.WorkingState["events"]);
        return key;
    }
}
