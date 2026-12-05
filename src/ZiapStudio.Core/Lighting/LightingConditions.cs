using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ZiapStudio.Core.Lighting;

public sealed record LightingCondition(string Kind, int TargetId, string Operator, int Value = 0, string Letter = "A");
public sealed record LightingWhenState(bool Supported, string Reason, string? LightId, IReadOnlyList<LightingCondition> Conditions);

public sealed partial class LightingMapSession
{
    private const string ConditionsMarker = "ZIAP_LIGHT_CONDITIONS_V1 ";
    private static readonly JsonSerializerOptions ConditionsJson = new(JsonSerializerDefaults.Web);
    private sealed record ManagedConditions(string LightId, LightingCondition[] Conditions);

    public LightingWhenState GetWhen(string key)
    {
        var source = GetSources().SingleOrDefault(s => s.Key == key);
        const string dedicatedOnly = "Disponibili solo per eventi dedicati alla luce: una pagina senza grafica, movimento, condizioni pagina o altri comandi. Gli eventi di gioco restano invariati.";
        if (source is null || source.PageIndex is not null) return new(false, dedicatedOnly, null, []);
        var ev = WorkingState["events"]![int.Parse(key.Split(':')[0])]!.AsObject();
        if (source.EventId != int.Parse(key.Split(':')[0]) || WorkingState["events"]!.AsArray().OfType<JsonObject>().Count(e => e["id"]?.GetValue<int>() == source.EventId) != 1 || GetSources().Count(s => s.EventId == source.EventId) != 1 || !IsDedicatedShape(ev))
            return new(false, dedicatedOnly, null, []);
        // Unknown note tags can belong to other plugins, even on an otherwise empty event.
        if ((ev["note"]?.GetValue<string>() ?? "").Trim() != Wrap(source.Tag))
            return new(false, "La nota contiene altri contenuti. Usa un evento luce dedicato creato da ZIAP.", null, []);
        var page = ev["pages"]![0]!;
        var managed = ReadManaged(ev);
        if (managed is not null && page["trigger"]?.GetValue<int>() == 4 &&
            IsPlainTag(source.Tag, managed.LightId) && JsonNode.DeepEquals(page["list"], BuildConditionsList(managed)))
            return new(true, "Tutte le condizioni devono essere vere. Giorno/notte e il Kill Switch del plugin continuano ad applicarsi.", managed.LightId, managed.Conditions);
        if (page["trigger"]?.GetValue<int>() == 0 && IsEmptyLightList(page["list"]) && IsPlainTag(source.Tag))
            return new(true, "Tutte le condizioni devono essere vere. ZIAP gestirà solo questo evento luce tramite i comandi originali di Community Lighting.", null, []);
        return new(false, "L’evento contiene comandi o un ID luce personalizzato. Le condizioni aggiuntive richiedono una luce dedicata gestita da ZIAP.", null, []);
    }

    public void SetWhen(string key, IReadOnlyList<LightingCondition> conditions, string killSwitch = "None", bool killSwitchAuto = false)
    {
        RequireEditable();
        var state = GetWhen(key);
        if (!state.Supported) throw new InvalidOperationException(state.Reason);
        if (conditions.Count > 8) throw new InvalidOperationException("Sono consentite al massimo 8 condizioni per luce.");
        var source = GetSources().Single(s => s.Key == key);
        foreach (var condition in conditions)
        {
            if (condition is null || condition.TargetId <= 0 || condition.Kind is not ("switch" or "variable" or "selfSwitch") ||
                (condition.Kind == "variable" ? condition.Operator is not ("eq" or "ne" or "ge" or "gt" or "le" or "lt") : condition.Operator is not ("on" or "off")) ||
                (condition.Kind == "selfSwitch" && (condition.Letter is not ("A" or "B" or "C" or "D") ||
                    WorkingState["events"]!.AsArray().OfType<JsonObject>().Count(e => e["id"]?.GetValue<int>() == condition.TargetId) != 1)))
                throw new InvalidOperationException("Condizione luce non valida o evento di riferimento inesistente.");
            if (killSwitchAuto && condition.Kind == "selfSwitch" && condition.TargetId == source.EventId && condition.Letter == killSwitch)
                throw new InvalidOperationException($"Il Self Switch {killSwitch} di questa luce è gestito da Kill Switch Auto. Seleziona un altro Self Switch o un altro evento.");
        }
        var index = int.Parse(key.Split(':')[0]);
        var ev = (JsonObject)WorkingState["events"]![index]!.DeepClone();
        var page = ev["pages"]![0]!;
        var tag = state.LightId is null ? source.Tag : source.Tag[..^(state.LightId.Length + 1)];
        if (conditions.Count == 0)
        {
            var owned = state.LightId is not null || IsOwnedLightList(page["list"]);
            ev["note"] = Wrap(tag); page["trigger"] = 0; page["list"] = owned ? OwnedLightList() : new JsonArray(Command(0, []));
        }
        else
        {
            // A dedicated opaque ID avoids coupling other maps or existing conditional lights.
            var id = state.LightId ?? $"ziap_{MapId}_{source.EventId}_{Guid.NewGuid():N}";
            ev["note"] = Wrap(tag + " " + id); page["trigger"] = 4;
            page["list"] = BuildConditionsList(new(id, conditions.ToArray()));
        }
        Set($"/events/{index}", ev);
    }

    private static bool IsDedicatedShape(JsonObject ev)
    {
        if (ev["pages"] is not JsonArray { Count: 1 } pages || pages[0] is not JsonObject page ||
            page["image"] is not JsonObject image || image["tileId"]?.GetValue<int>() != 0 ||
            image["characterName"]?.GetValue<string>() != "" || page["moveType"]?.GetValue<int>() != 0 ||
            page["through"]?.GetValue<bool>() != true || page["priorityType"]?.GetValue<int>() != 0 ||
            page["conditions"] is not JsonObject conditions ||
            new[] { "actorValid", "itemValid", "selfSwitchValid", "switch1Valid", "switch2Valid", "variableValid" }.Any(k => conditions[k]?.GetValue<bool>() != false) ||
            page["moveRoute"]?["list"] is not JsonArray { Count: 1 } route || route[0]?["code"]?.GetValue<int>() != 0)
            return false;
        return true;
    }

    private static ManagedConditions? ReadManaged(JsonObject ev)
    {
        if (ev["pages"]?[0]?["list"] is not JsonArray list || list.Count == 0 || list[0]?["code"]?.GetValue<int>() != 108 ||
            list[0]?["parameters"]?[0]?.GetValue<string>() is not { } text || !text.StartsWith(ConditionsMarker, StringComparison.Ordinal)) return null;
        try
        {
            var value = JsonSerializer.Deserialize<ManagedConditions>(text[ConditionsMarker.Length..], ConditionsJson);
            return value is { Conditions.Length: > 0 and <= 8 } && Regex.IsMatch(value.LightId ?? "", @"^ziap_[0-9]+_[0-9]+_[a-f0-9]{32}$") &&
                value.Conditions.All(c => c is not null && c.TargetId > 0 && (c.Kind switch
                {
                    "switch" => c.Operator is "on" or "off",
                    "variable" => c.Operator is "eq" or "ne" or "ge" or "gt" or "le" or "lt",
                    "selfSwitch" => c.Operator is "on" or "off" && c.Letter is "A" or "B" or "C" or "D",
                    _ => false
                })) ? value : null;
        }
        catch (JsonException) { return null; }
    }

    private JsonArray BuildConditionsList(ManagedConditions managed)
    {
        var list = new JsonArray(Command(108, new JsonArray(ConditionsMarker + JsonSerializer.Serialize(managed, ConditionsJson))));
        Branch(0);
        list.Add(Command(230, new JsonArray(1))); list.Add(Command(0, []));
        return list;
        void Add(int code, JsonArray parameters, int indent) { var c = Command(code, parameters); c["indent"] = indent; list.Add(c); }
        void Activate(bool enabled, int indent) => Add(357, new JsonArray("Community_Lighting_MZ", "activateById", "Activate light by ID", new JsonObject { ["id"] = managed.LightId, ["enabled"] = enabled ? "true" : "false" }), indent);
        void Branch(int depth)
        {
            if (depth == managed.Conditions.Length) { Activate(true, depth); return; }
            var c = managed.Conditions[depth];
            var parameters = c.Kind switch
            {
                "switch" => new JsonArray(0, c.TargetId, c.Operator == "on" ? 0 : 1),
                "variable" => new JsonArray(1, c.TargetId, 0, c.Value, c.Operator switch { "eq" => 0, "ge" => 1, "le" => 2, "gt" => 3, "lt" => 4, "ne" => 5, _ => -1 }),
                // MZ page conditions only address an event's own Self Switch. A native script
                // branch is needed for another event; its expression is generated, never user code.
                "selfSwitch" => new JsonArray(12, $"$gameSelfSwitches.value([{MapId},{c.TargetId},\"{c.Letter}\"]) === {(c.Operator == "on" ? "true" : "false")}"),
                _ => throw new InvalidOperationException("Tipo di condizione non riconosciuto.")
            };
            Add(111, parameters, depth); Branch(depth + 1); Add(411, [], depth); Activate(false, depth + 1); Add(412, [], depth);
        }
    }

    private void ValidateManagedTag(LightingSource source, string tag)
    {
        var ev = WorkingState["events"]![int.Parse(source.Key.Split(':')[0])]!.AsObject();
        if (ReadManaged(ev) is { } managed && !IsPlainTag(tag, managed.LightId))
            throw new InvalidOperationException("L’ID luce è riservato alle condizioni Quando. Rimuovi prima le condizioni per cambiarlo.");
    }

    // Conservative authoring grammar: custom/shared IDs and ambiguous duplicate tokens must
    // never be silently replaced. Rendering and condition evaluation stay with MZ and CL.
    private static bool IsPlainTag(string tag, string? ownedId = null)
    {
        if (ownedId is not null)
        {
            if (!tag.EndsWith(" " + ownedId, StringComparison.Ordinal)) return false;
            tag = tag[..^(ownedId.Length + 1)];
        }
        const string number = @"-?(?:\d+(?:\.\d+)?|\.\d+)";
        const string color = @"#[a-f0-9]{3}(?:[a-f0-9]{3})?";
        var pattern = @"^(?:(?:light|fire) " + number + @"|flashlight [lL]" + number + @" [wW]" + number + @") (?:" + color + @"|cycle(?: " + color + @" \d+)+)(?: (?:[bdxy]" + number + @"|day|night|on|off))*$";
        if (!Regex.IsMatch(tag, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
        var tokens = tag.ToLowerInvariant().Split(' ');
        var flashlight = tokens[0] == "flashlight";
        if (tokens.Count(t => t is "day" or "night") > 1 || tokens.Count(t => t is "on" or "off") > (flashlight ? 1 : 0) ||
            flashlight && tokens.Skip(1).Any(t => t.StartsWith('b'))) return false;
        var seen = new HashSet<char>();
        foreach (var token in tag.Split(' ').Skip(1))
            if (Regex.IsMatch(token, "^[bdxy]" + number + "$", RegexOptions.IgnoreCase) && !seen.Add(char.ToLowerInvariant(token[0]))) return false;
        return true;
    }
}
