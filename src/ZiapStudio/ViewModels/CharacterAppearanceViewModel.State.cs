using System.Text.Json.Nodes;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Services.Editing;

namespace ZiapStudio.ViewModels;

/// <summary>What the editor page receives and sends.</summary>
public sealed partial class CharacterAppearanceViewModel
{
    private const int DrawingOffsetY = 18;
    private string _mode = "layers";
    private (bool Ok, string Text)? _message;

    public void SetMode(string mode)
    {
        if (mode is "layers" or "game" or "coverage" or "attacks") _mode = mode;
        _message = null;
    }

    public void Report(bool ok, string text) => _message = (ok, text);

    public void Select(JsonObject selection)
    {
        AppearanceWeapon? Weapon(string key) => Number(selection[key]) is { } id ? Catalog.Weapons.FirstOrDefault(w => w.Id == id) : null;
        Selection = new(Weapon("first"), Weapon("second"),
            selection["secondSelected"]?.GetValue<bool>() == true, selection["holstered"]?.GetValue<bool>() == true,
            Number(selection["shield"]) is { } shield ? Catalog.Shields.FirstOrDefault(s => s.Id == shield) : null);
        _message = null;
    }

    public void SetRule(string source, string layer, JsonObject rule)
    {
        var parsed = LayerRule.Read(rule) ?? throw new InvalidOperationException("Regola non valida.");
        SetRule(source, layer, parsed with { Group = LayerRules.Slug(parsed.Group) });
        _message = null;
    }

    public async Task SaveFromUiAsync()
    {
        var result = await SaveAsync();
        Report(result.Status == DocumentSaveStatus.Saved, result.Message ?? "File degli aspetti salvato.");
    }

    /// <summary>The whole page state; sheets (PNG data URLs) only when the artwork may have changed.</summary>
    public object State(bool sheets)
    {
        var parts = SourceLayers();
        var export = Export;
        var body = parts.FirstOrDefault(part => part.Rule.Use == LayerUse.Body);
        var game = export.Layers.Select(layer => new
        {
            key = "g:" + layer.Id, source = "", path = layer.Id, rule = Rule(layer.Rule), below = layer.Below,
            missing = !File.Exists(SheetPath(layer.Id)),
        }).ToArray();
        var drawings = parts.Select(part => new
        {
            key = Key(part.Source, part.Layer.Path), source = _sources[part.Source].Path, path = part.Layer.Path,
            file = Path.GetFileName(_sources[part.Source].Path), visible = part.Layer.Visible, rule = Rule(part.Rule),
            slug = LayerRules.Slug(part.Layer.Path),
            below = body is not null && (part.Source, part.Layer.Order).CompareTo((body.Source, body.Layer.Order)) < 0,
        }).ToArray();

        var composition = _mode == "game"
            ? LayerRules.Compose(export.Ruled(), Selection)
            : LayerRules.Compose(Drawings(), Selection);
        var shown = composition.Layers.Select(layer => _mode == "game" ? "g:" + layer.Id : "d:" + layer.Id).ToArray();
        var notes = composition.Notes.ToList();
        if (_mode == "layers" && parts.Count > 0 && body is null)
            notes.Add("Nessun livello è il corpo: nell'anteprima c'è quello del gioco.");

        return new
        {
            mode = _mode,
            profile = Catalog.Character.Profile,
            frameMs = Catalog.Character.FrameSpeed * 1000 / 60,
            selection = new
            {
                first = Selection.First?.Id, second = Selection.Second?.Id, secondSelected = Selection.SecondSelected,
                holstered = Selection.Holstered, shield = Selection.Shield?.Id,
            },
            weapons = Catalog.Weapons.Select(w => new { id = w.Id, name = w.Name, subtype = w.Subtype }),
            shields = Catalog.Shields.Select(s => new { id = s.Id, name = s.Name }),
            subtypes = Catalog.Weapons.Select(w => w.Subtype).Where(s => s.Length > 0).Distinct().Order(StringComparer.Ordinal),
            sources = _sources.Select(s => new
            {
                path = s.Path, name = Path.GetFileName(s.Path), error = s.Error, warnings = s.File?.Warnings ?? [],
            }),
            layers = drawings,
            game,
            body = body is null ? null : Key(body.Source, body.Layer.Path),
            shown,
            notes,
            groups = Groups(),
            warnings = LoadError is { } error ? Catalog.Warnings.Append(error) : Catalog.Warnings,
            message = _message is { } message ? new { ok = message.Ok, text = message.Text } : null,
            dirty = IsDirty,
            canEdit = LoadError is null,
            coverage = _mode == "coverage" ? Coverage() : null,
            attacks = _mode == "attacks" ? Attacks() : null,
            clips = Clips().Select(c => new
            {
                key = c.Clip.Key, file = Path.GetFileName(c.Clip.Source), tag = c.Clip.Tag, frames = c.Clip.Frames,
                updates = c.Clip.Updates, width = c.File.Width, height = c.File.Height,
                layers = c.File.Layers.Select(l => l.Path),
            }),
            animations = _manifest.Animations.Select(a => new
            {
                key = a.Key, moves = a.Moves, legs = a.Legs, roles = a.Layers,
            }),
            attackSources = _attackSources.Select(s => new
            {
                path = s.Path, name = Path.GetFileName(s.Path), error = s.Error, warnings = s.File?.Warnings ?? [],
            }),
            sheets = sheets ? Sheets(parts, export) : null,
        };
    }

    private Dictionary<string, object> Sheets(IReadOnlyList<Services.Fusion.Appearance.SourceLayer> parts, CharacterLayerExport export)
    {
        static object Sheet(byte[] png, int dy) => new { url = "data:image/png;base64," + Convert.ToBase64String(png), dy };
        var result = new Dictionary<string, object>();
        if (File.Exists(Catalog.Character.Body.FullPath))
            result["body"] = Sheet(File.ReadAllBytes(Catalog.Character.Body.FullPath), 0);
        foreach (var part in parts)
            result[Key(part.Source, part.Layer.Path)] = Sheet(PngWriter.Write(part.Layer.Sheet), DrawingOffsetY);
        foreach (var layer in export.Layers)
        {
            var path = SheetPath(layer.Id);
            if (File.Exists(path)) result["g:" + layer.Id] = Sheet(File.ReadAllBytes(path), DrawingOffsetY);
        }
        // Attack sheets are flattened with the current layer roles, so the preview is what gets exported.
        foreach (var (clip, file) in Clips())
        {
            var animation = _manifest.Animations.FirstOrDefault(a => a.Key == clip.Key)
                ?? new AttackAnimation(clip.Source, clip.Tag);
            foreach (var (prefix, role) in new[] { ("att:", AttackAnimation.Always), ("still:", AttackAnimation.StandingOnly) })
                if (animation.Sheet(file, clip, role) is { } sheet) result[prefix + clip.Key] = Sheet(PngWriter.Write(sheet), DrawingOffsetY);
        }
        return result;
    }

    /// <summary>Moves per weapon type; times in game updates, 60 per second.</summary>
    private object Attacks() => Catalog.Attacks.Select(type => new
    {
        subtype = type.Subtype, weaponCount = type.WeaponCount,
        different = type.Different.Select(w => w.ToString()),
        moves = type.Moves.Select(move => new
        {
            id = move.Id, label = move.Label, heavy = move.Heavy, skillId = move.SkillId, skill = move.Skill?.Name,
            pause = move.Skill?.PauseSeconds is { } seconds ? (int?)Math.Round(seconds * 60) : null,
            impact = move.Skill?.ImpactUpdates, repeats = move.Skill?.Repeats ?? 1,
            repeatDelayMs = move.Skill?.RepeatDelayMs ?? 0, weapons = move.Weapons.Count,
        }),
    });

    private object Coverage()
    {
        var layers = Drawings();
        IReadOnlyList<RuledLayer> Used(AppearanceWeapon weapon, int slot, string state) =>
            LayerRules.Pick(layers, weapon, slot, [state]);
        var summary = Catalog.Weapons.Where(w => w.Subtype.Length > 0).GroupBy(w => w.Subtype)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(group =>
            {
                string Count(int slot, string state)
                {
                    var drawn = group.Count(w => Used(w, slot, state).Count > 0);
                    return drawn == 0 ? "nessuna" : drawn == group.Count() ? "tutte" : $"{drawn} su {group.Count()}";
                }
                return new[] { group.Key, group.Count().ToString(), Count(1, LayerStates.InHand),
                    Count(1, LayerStates.Stowed), Count(2, LayerStates.Stowed) };
            }).ToArray();
        var weapons = Catalog.Weapons.Select(weapon =>
        {
            var hand = Used(weapon, 1, LayerStates.InHand);
            var stowed = Used(weapon, 1, LayerStates.Stowed);
            static string[] Names(IReadOnlyList<RuledLayer> shown) =>
                shown.Select(l => l.Id[(l.Id.IndexOf('|') + 1)..]).ToArray();
            return new
            {
                name = weapon.ToString(), subtype = weapon.Subtype, hand = Names(hand), stowed = Names(stowed),
                // Rarity 3 and above is meant to have its own look: flag the ones drawn only generically.
                flag = weapon.Rarity >= 3 && hand.Concat(stowed).All(l => l.Rule.Items.Count == 0)
                    ? "leggendaria senza aspetto proprio" : "",
            };
        }).ToArray();
        return new { summary, weapons };
    }

    private static string Key(int source, string path) => $"d:{source}|{path}";

    private static object Rule(LayerRule rule) => new
    {
        use = rule.Use.ToString().ToLowerInvariant(), name = rule.Name, when = rule.When, slots = rule.Slots,
        subtypes = rule.Subtypes, items = rule.Items, group = rule.Group,
    };

    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
}
