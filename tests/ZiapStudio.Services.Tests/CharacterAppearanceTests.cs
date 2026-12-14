using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.Services.Tests;

public sealed class CharacterAppearanceTests
{
    [Fact]
    public async Task LoadsNestedPluginParametersWeaponsAndReportsUnregisteredArt()
    {
        using var workspace = new TestWorkspace();
        static string Json(object value) => JsonSerializer.Serialize(value);
        var move = Json(new Dictionary<string, string> { ["frames:i"] = "5", ["speed:i"] = "15" });
        var profile = Json(new Dictionary<string, string> { ["id"] = "Yato", ["base:s"] = Json(new Dictionary<string, string> { ["move:s"] = move }) });
        workspace.WriteFile("js/plugins.js", "var $plugins = " + Json(new[] { new { name = "PKD_AnimaX_MZ", status = true,
            parameters = new Dictionary<string, string> { ["xAnimations:structA"] = Json(new[] { profile }) } } }) + ";");
        workspace.WriteFile("js/plugins/zenkaiDevPlugins/FHD_PlayerEquipmentVisuals.js", "const api = { version: \"9.9.9\" };");
        workspace.WriteFile("data/Weapons.json", """[null,{"id":1,"name":"Spada","wtypeId":1,"note":""},{"id":2,"name":"Ascia","wtypeId":1,"note":"<weaponSubtype:axe>"},{"id":3,"name":"-- Titolo --","note":""}]""");
        workspace.WriteFile("data/Armors.json", """[null,{"id":1,"name":"Scudo","etypeId":2,"atypeId":4},{"id":2,"name":"Bonus di set","etypeId":2,"atypeId":0}]""");
        WritePngHeader(workspace, "img/charactersAA/Yato/Move.png", 250, 240);
        var project = new ZiapProject { Id = "look", Name = "Look", Path = workspace.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz };

        var catalog = (await new CharacterAppearanceService(new FileSystemService()).LoadAsync(project, new DocumentDescriptor())).Catalog;

        Assert.Equal((250, 240, 5, 15), (catalog.Character.Body.Width, catalog.Character.Body.Height, catalog.Character.BodyColumns, catalog.Character.FrameSpeed));
        Assert.Equal(["sword", "axe"], catalog.Weapons.Select(w => w.Subtype));
        Assert.True(catalog.Weapons[1].TwoHanded);
        Assert.Equal("Scudo", Assert.Single(catalog.Shields).Name);
        Assert.Contains(catalog.Warnings, w => w.Contains("9.9.9"));
    }

    private static void WritePngHeader(TestWorkspace workspace, string relative, int width, int height)
    {
        workspace.WriteFile(relative, "");
        var bytes = new byte[24];
        "\u0089PNG"u8.CopyTo(bytes);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        File.WriteAllBytes(Path.Combine(workspace.RootPath, relative.Replace('/', Path.DirectorySeparatorChar)), bytes);
    }
}
