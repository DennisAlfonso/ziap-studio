using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.Services.Tests;

public sealed class AsepriteLookTests
{
    private static readonly AppearanceWeapon Common = new(13, "Spada", "sword", false, false, 1);
    private static readonly AppearanceWeapon Special = new(11, "Distrutta", "sword", false, false, 0);
    private static readonly AppearanceWeapon Axe = new(53, "Ascia", "axe", true, false);
    private static readonly AppearanceShield Shield = new(11, "Scudo");

    private static LayerRule Weapon(string group, int[] slots, string[] subtypes, int[] items, params string[] when) =>
        new(LayerUse.Weapon) { Group = group, Slots = slots, Subtypes = subtypes, Items = items, When = when };

    private static readonly RuledLayer[] Drawn =
    [
        new("shield-back", 0, 0, new LayerRule(LayerUse.Shield) { When = ["non-usabile"] }),
        new("stowed-1", 0, 1, Weapon("back", [1], [], [], "riposta")),
        new("stowed-2", 0, 2, Weapon("back", [2], [], [], "riposta")),
        new("special-ready", 0, 3, Weapon("back", [], [], [11], "estraibile")),
        new("strap", 0, 4, Weapon("", [], ["sword"], [], "riposta")),
        new("hand", 0, 5, Weapon("hand", [], ["sword"], [], "mano")),
        new("hand-special", 0, 6, Weapon("hand", [], [], [11], "mano")),
        new("shield", 0, 7, new LayerRule(LayerUse.Shield) { When = ["imbracciato"] }),
        new("cape", 0, 8, new LayerRule(LayerUse.Always)),
    ];

    private static string[] Ids(AppearanceSelection selection) =>
        LayerRules.Compose(Drawn, selection).Layers.Select(l => l.Id).ToArray();

    [Fact]
    public void RulesDecideByStateSlotTypeAndWeapon()
    {
        Assert.Equal(["stowed-1", "stowed-2", "strap", "cape"], Ids(new(Common, Common, Holstered: true)));
        Assert.Equal(["stowed-2", "strap", "hand", "cape"], Ids(new(Common, Common)));
        // A named weapon beats the type; "ready to draw" beats plain stowed, for the selected one only.
        Assert.Equal(["stowed-2", "strap", "hand-special", "cape"], Ids(new(Special, Common)));
        Assert.Equal(["stowed-2", "special-ready", "strap", "cape"], Ids(new(Special, Common, Holstered: true)));
        Assert.Equal(["stowed-1", "stowed-2", "strap", "cape"], Ids(new(Common, Special, Holstered: true)));
    }

    [Fact]
    public void CoverageIgnoresAccessoriesAndFlagsGenericLegendaries()
    {
        AppearanceWeapon[] weapons = [new(1, "Spada", "sword", false, false), new(2, "Lama", "sword", false, false, 3), new(3, "Daga", "dagger", false, false)];
        RuledLayer[] layers =
        [
            new("0|strap", 0, 0, Weapon("", [], [], [], "riposta") with { Accessory = true }),
            new("0|sword-back", 0, 1, Weapon("back", [1], ["sword"], [], "riposta")),
        ];
        var report = AppearanceCoverage.Build(layers, weapons, [Shield]);

        var sword = report.Rows.Single(r => r.Id == 1);
        Assert.Equal(["in mano", "riposta II"], sword.Missing);
        Assert.Equal(["sword-back"], sword.Stowed);
        // The strap alone does not make the dagger drawn.
        Assert.Equal(3, report.Rows.Single(r => r.Id == 3).Missing.Count);
        Assert.True(report.Rows.Single(r => r.Id == 2).Generic);
        Assert.Equal(["imbracciato"], report.Rows.Single(r => r.Shield).Missing);
        Assert.Equal((2, 2, 0, 2), (report.Types[1].Total, report.Types[1].Hand, report.Types[1].Stowed1, report.Types[1].Stowed2));
    }

    [Fact]
    public void ShieldLayersFollowWhetherItCanBeUsed()
    {
        Assert.Equal(["stowed-2", "strap", "hand", "shield", "cape"], Ids(new(Common, Common, Shield: Shield)));
        Assert.Equal(["shield-back", "stowed-1", "strap", "cape"],
            Ids(new(Common, Axe, SecondSelected: true, Shield: Shield)));
    }

    [Fact]
    public void WeaponsWithoutALayerAreReportedAndNamesBecomeFolders()
    {
        var composition = LayerRules.Compose(Drawn, new(Axe, null));
        Assert.Equal(["cape"], composition.Layers.Select(l => l.Id));
        Assert.Contains(composition.Notes, note => note.Contains("Ascia"));
        Assert.Equal("scudo-d-oro-citta", LayerRules.Slug("Scudo d'oro  Città!"));
    }

    [Fact]
    public async Task ManifestRoundTripsKeepingUnknownFieldsAndRefusesStaleWrites()
    {
        using var workspace = new TestWorkspace();
        var files = new FileSystemService();
        var store = new CharacterLayerStore(files, new AtomicJsonFileWriter(files));
        workspace.WriteFile("data/placeholder.json", "{}");
        var (manifest, snapshot) = await store.LoadAsync(workspace.RootPath);
        Assert.Null(snapshot);
        manifest.Sources.Add("art/a.aseprite");
        manifest.Layers[CharacterLayerManifest.Key("art/a.aseprite", "Layer 4")] = Weapon("back", [1], ["sword"], [1, 11], "riposta");
        var (first, created) = await store.SaveAsync(workspace.RootPath, manifest, null);
        Assert.Equal(DocumentSaveStatus.Saved, first.Status);

        var path = Path.Combine(workspace.RootPath, "data", "FHD_CharacterLayers.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["note"] = "mantieni";
        File.WriteAllText(path, root.ToJsonString());
        var (stale, _) = await store.SaveAsync(workspace.RootPath, manifest, created);
        Assert.Equal(DocumentSaveStatus.ExternalModification, stale.Status);

        var (reloaded, _) = await store.LoadAsync(workspace.RootPath);
        var rule = reloaded.Layers.Single().Value;
        Assert.Equal([1, 11], rule.Items);
        Assert.Equal(["riposta"], rule.When);
        Assert.Equal("back", rule.Group);
        Assert.Equal("mantieni", reloaded.ToJson()["note"]!.GetValue<string>());
    }

    [Fact]
    public async Task ExportWritesSheetsBodyAndListThenDropsUnlinkedArtwork()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteFile("data/placeholder.json", "{}");
        var files = new FileSystemService();
        var store = new CharacterLayerStore(files, new AtomicJsonFileWriter(files));
        static SourceLayer Drawing(string name, int order, int x, int y, LayerRule rule)
        {
            var pixels = new byte[480 * 384 * 4];
            var at = (y * 480 + x) * 4;
            (pixels[at + 2], pixels[at + 3]) = (255, 255);
            return new(0, new(name, order, true, new(pixels, 480, 384)), rule);
        }
        var manifest = new CharacterLayerManifest();
        SourceLayer[] parts =
        [
            Drawing("Layer 1", 0, 1, 1, new(LayerUse.Always) { Name = "Cintura" }),
            Drawing("body", 1, 30, 30, new(LayerUse.Body)),
            Drawing("Layer 2", 2, 2, 2, Weapon("hand", [], [], [210], "mano")),
        ];

        var (result, snapshot) = await store.ExportAsync(workspace.RootPath, manifest, parts, null);

        Assert.Equal(DocumentSaveStatus.Saved, result.Status);
        var export = (await store.LoadAsync(workspace.RootPath)).Manifest.Export;
        Assert.Equal(["cintura", "layer-2"], export.Layers.Select(l => l.Id));
        Assert.Equal([true, false], export.Layers.Select(l => l.Below));
        Assert.Equal([210], export.Layers[1].Rule.Items);
        Assert.True(File.Exists(CharacterLayerStore.SheetPath(workspace.RootPath, "layer-2")));
        Assert.True(File.Exists(Path.Combine(workspace.RootPath, "img", "charactersAA", "Yato", "Move.png")));

        var (again, saved) = await store.ExportAsync(workspace.RootPath, manifest, [parts[0]], snapshot);
        Assert.Equal(DocumentSaveStatus.Saved, again.Status);
        Assert.False(Directory.Exists(Path.GetDirectoryName(CharacterLayerStore.SheetPath(workspace.RootPath, "layer-2"))));

        var outside = Drawing("body", 1, 0, 0, new(LayerUse.Body));
        var (refused, _) = await store.ExportAsync(workspace.RootPath, manifest, [parts[0], outside], saved);
        Assert.Equal(DocumentSaveStatus.Failed, refused.Status);
        var (never, _) = await store.ExportAsync(workspace.RootPath, manifest,
            [Drawing("Layer 3", 0, 1, 1, new(LayerUse.Weapon))], saved);
        Assert.Equal(DocumentSaveStatus.Failed, never.Status);
    }

    [Fact]
    public void ReadsGroupsCompressedAndLinkedCels()
    {
        // 2x2 canvas, 20 frames: a group "spada", a layer "mano" inside it with one red pixel in frame 0
        // that frame 5 (first of the second row) links to.
        var frames = new List<byte[]>
        {
            Frame(Chunk(0x2004, Layer(1, 0, "spada")), Chunk(0x2004, Layer(0, 1, "mano")), Chunk(0x2005, Cel(1, 2, Compressed()))),
        };
        for (var i = 1; i < 20; i++) frames.Add(i == 5 ? Frame(Chunk(0x2005, Cel(1, 1, Words(0)))) : Frame());
        var header = new byte[128];
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 0xA5E0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), 32);
        var data = frames.Aggregate(header.AsEnumerable(), (all, frame) => all.Concat(frame)).ToArray();

        var file = AsepriteReader.Read(data);

        var layer = Assert.Single(file.Layers);
        Assert.Equal("spada/mano", layer.Path);
        Assert.Equal((10, 8), (layer.Sheet.Width, layer.Sheet.Height));
        Assert.Equal([0, 0, 255, 255], layer.Sheet.Pixels[..4]);
        Assert.Equal([0, 0, 255, 255], layer.Sheet.Pixels.AsSpan(2 * 10 * 4, 4).ToArray());
        Assert.Throws<InvalidDataException>(() => AsepriteReader.Read(data[..200]));
        Assert.Throws<InvalidDataException>(() => AsepriteReader.Read([1, 2, 3]));
    }

    private static byte[] Words(params int[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), (ushort)values[i]);
        return bytes;
    }

    private static byte[] Layer(int type, int level, string name) =>
        [.. Words(1, type, level, 0, 0, 0), 255, 0, 0, 0, .. Words(name.Length), .. Encoding.UTF8.GetBytes(name)];

    private static byte[] Cel(int layer, int type, byte[] content) =>
        [.. Words(layer, 0, 0), 255, .. Words(type, 0), 0, 0, 0, 0, 0, .. content];

    private static byte[] Compressed()
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionMode.Compress, leaveOpen: true)) zlib.Write([255, 0, 0, 255]);
        return [.. Words(1, 1), .. output.ToArray()];
    }

    private static byte[] Chunk(int type, byte[] body)
    {
        var chunk = new byte[6 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(chunk, (uint)chunk.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(4), (ushort)type);
        body.CopyTo(chunk, 6);
        return chunk;
    }

    private static byte[] Frame(params byte[][] chunks)
    {
        var frame = new byte[16 + chunks.Sum(c => c.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)frame.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), 0xF1FA);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(12), (uint)chunks.Length);
        var at = 16;
        foreach (var chunk in chunks) { chunk.CopyTo(frame, at); at += chunk.Length; }
        return frame;
    }
}
