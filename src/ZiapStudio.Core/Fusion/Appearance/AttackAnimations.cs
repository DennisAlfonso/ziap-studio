using System.Text.Json.Nodes;

namespace ZiapStudio.Core.Fusion.Appearance;

/// <summary>A drawable stretch of a file: one tag, or the whole file when it has none.</summary>
public sealed record AttackClip(string Source, string Tag, int From, int Frames, IReadOnlyList<int> Updates)
{
    public const int Directions = 4;
    public string Key => Source + "|" + Tag;

    /// <summary>Tags first; a file without tags is one clip. Frame count must split into four directions.</summary>
    public static IReadOnlyList<AttackClip> Of(string source, AsepriteFile file) =>
        (file.Tags.Count > 0 ? file.Tags : [new AsepriteTag("", 0, file.FrameCount - 1)])
        .Where(tag => tag.From >= 0 && tag.To < file.FrameCount && tag.To >= tag.From && (tag.To - tag.From + 1) % Directions == 0)
        .Select(tag =>
        {
            var count = (tag.To - tag.From + 1) / Directions;
            // The first direction sets the timing: the four views move together.
            var updates = file.DurationsMs.Skip(tag.From).Take(count).Select(ms => Math.Max(1, (int)Math.Round(ms * 60 / 1000d))).ToArray();
            return new AttackClip(source, tag.Name, tag.From, count, updates);
        }).ToArray();
}

/// <summary>How a clip is used: by which moves, how much of the walking legs stays, and each layer's role.</summary>
public sealed record AttackAnimation(string Source, string Tag)
{
    public const string Always = "sempre";
    public const string StandingOnly = "fermo";
    public const string Ignored = "ignora";

    /// <summary>"tipo/mossa", for example "sword/leggero-1".</summary>
    public IReadOnlyList<string> Moves { get; init; } = [];
    /// <summary>Height in pixels, from the feet, of the body that keeps walking under the attack.</summary>
    public int Legs { get; init; } = 15;
    public IReadOnlyDictionary<string, string> Layers { get; init; } = new Dictionary<string, string>();

    public string Key => Source + "|" + Tag;
    public string Role(string layer) => Layers.GetValueOrDefault(layer, Always);

    public JsonObject ToJson() => new()
    {
        ["source"] = Source, ["tag"] = Tag, ["legs"] = Legs,
        ["moves"] = new JsonArray(Moves.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray()),
        ["layers"] = new JsonObject(Layers.Select(l => KeyValuePair.Create(l.Key, (JsonNode?)JsonValue.Create(l.Value)))),
    };

    public static AttackAnimation Read(JsonObject row) => new(LayerRule.Text(row["source"]), LayerRule.Text(row["tag"]))
    {
        Legs = row["legs"] is JsonValue legs && legs.TryGetValue<int>(out var height) ? height : 15,
        Moves = (row["moves"] as JsonArray ?? []).Select(LayerRule.Text).Where(m => m.Length > 0).ToArray(),
        Layers = (row["layers"] as JsonObject ?? []).ToDictionary(l => l.Key, l => LayerRule.Text(l.Value)),
    };

    /// <summary>
    /// Flattens the frames of a clip for one role into the sheet the game loads: one row per direction,
    /// one column per frame, at the canvas size of the file. Null when the role has no layer.
    /// </summary>
    public AppearanceBitmap? Sheet(AsepriteFile file, AttackClip clip, string role)
    {
        var layers = file.Layers.Where(layer => Role(layer.Path) == role).OrderBy(layer => layer.Order).ToArray();
        if (layers.Length == 0) return null;
        int width = file.Width * clip.Frames, height = file.Height * AttackClip.Directions;
        var pixels = new byte[width * height * 4];
        foreach (var layer in layers)
        for (var index = 0; index < clip.Frames * AttackClip.Directions; index++)
        {
            var source = layer.Frames[clip.From + index];
            int originX = index % clip.Frames * file.Width, originY = index / clip.Frames * file.Height;
            for (var y = 0; y < file.Height; y++)
            for (var x = 0; x < file.Width; x++)
            {
                var from = (y * file.Width + x) * 4;
                var alpha = source[from + 3];
                if (alpha == 0) continue;
                var to = ((originY + y) * width + originX + x) * 4;
                for (var channel = 0; channel < 4; channel++)
                    pixels[to + channel] = (byte)(source[from + channel] + pixels[to + channel] * (255 - alpha) / 255);
            }
        }
        return new(pixels, width, height);
    }
}

/// <summary>An animation as the game loads it, under img/charactersAA/Yato/Attacks/&lt;id&gt;.</summary>
public sealed record ExportedAttack(
    string Id, IReadOnlyList<string> Moves, int Legs, int Frames, IReadOnlyList<int> Updates, bool Standing)
{
    public JsonObject ToJson() => new()
    {
        ["id"] = Id, ["legs"] = Legs, ["frames"] = Frames, ["standing"] = Standing,
        ["moves"] = new JsonArray(Moves.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray()),
        ["updates"] = new JsonArray(Updates.Select(u => (JsonNode?)JsonValue.Create(u)).ToArray()),
    };

    public static ExportedAttack Read(JsonObject row) => new(LayerRule.Text(row["id"]),
        (row["moves"] as JsonArray ?? []).Select(LayerRule.Text).ToArray(), LayerRule.Number(row["legs"]),
        LayerRule.Number(row["frames"]), (row["updates"] as JsonArray ?? []).Select(LayerRule.Number).ToArray(),
        row["standing"] is JsonValue standing && standing.TryGetValue<bool>(out var value) && value);
}
