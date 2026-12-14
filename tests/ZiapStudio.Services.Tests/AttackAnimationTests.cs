using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.Services.Tests;

public sealed class AttackAnimationTests
{
    /// <summary>2×2 canvas, two tags of one frame per direction; each layer paints its own channel.</summary>
    private static AsepriteFile File()
    {
        static AsepriteLayer Layer(string name, int order, int channel)
        {
            var frames = Enumerable.Range(0, 9).Select(_ =>
            {
                var pixels = new byte[2 * 2 * 4];
                (pixels[channel], pixels[3]) = (200, 255);
                return pixels;
            }).ToArray();
            return new(name, order, true, new([], 0, 0)) { Frames = frames };
        }
        return new(2, 2, 9, [Layer("busto", 0, 0), Layer("gambe", 1, 1)], [])
        {
            Tags = [new("leggero", 0, 3), new("pesante", 4, 7), new("monco", 8, 8)],
            DurationsMs = [100, 100, 100, 100, 50, 50, 50, 50, 10],
        };
    }

    [Fact]
    public void TagsSplittingIntoFourDirectionsBecomeClipsWithGameTiming()
    {
        var clips = AttackClip.Of("a.aseprite", File());
        Assert.Equal(["leggero", "pesante"], clips.Select(c => c.Tag));
        Assert.Equal((1, 0, 6), (clips[0].Frames, clips[0].From, clips[0].Updates.Single()));
        Assert.Equal(3, clips[1].Updates.Single());
    }

    [Fact]
    public async Task ExportWritesOneSheetPerRoleAndRemovesUnassignedAnimations()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteFile("data/placeholder.json", "{}");
        var files = new FileSystemService();
        var store = new CharacterLayerStore(files, new AtomicJsonFileWriter(files));
        var manifest = new CharacterLayerManifest();
        manifest.AttackSources.Add("art/spada.aseprite");
        manifest.Animations.Add(new("art/spada.aseprite", "pesante")
        {
            Moves = ["sword/pesante"], Legs = 12,
            Layers = new Dictionary<string, string> { ["gambe"] = AttackAnimation.StandingOnly },
        });
        var pixels = new byte[480 * 384 * 4];
        pixels[3] = 255;
        SourceLayer[] parts = [new(0, new("Layer 1", 0, true, new(pixels, 480, 384)), new(LayerUse.Always) { Name = "cintura" })];
        AsepriteSource[] attacks = [new("art/spada.aseprite", File(), null)];

        var (result, snapshot) = await store.ExportAsync(workspace.RootPath, manifest, parts, null, attackSources: attacks);

        Assert.Equal(DocumentSaveStatus.Saved, result.Status);
        var reloaded = (await store.LoadAsync(workspace.RootPath)).Manifest;
        var attack = Assert.Single(reloaded.Export.Attacks);
        Assert.Equal(("spada-pesante", 12, 1, true), (attack.Id, attack.Legs, attack.Frames, attack.Standing));
        Assert.Equal(["sword/pesante"], attack.Moves);
        Assert.Equal(AttackAnimation.StandingOnly, reloaded.Animations.Single().Role("gambe"));
        var moving = CharacterLayerStore.AttackPath(workspace.RootPath, attack.Id, "busto");
        Assert.True(System.IO.File.Exists(moving) && System.IO.File.Exists(CharacterLayerStore.AttackPath(workspace.RootPath, attack.Id, "fermo")));

        var sheet = manifest.Animations[0].Sheet(File(), AttackClip.Of("art/spada.aseprite", File())[1], AttackAnimation.Always)!;
        Assert.Equal((2, 8, (byte)200, (byte)0), (sheet.Width, sheet.Height, sheet.Pixels[0], sheet.Pixels[1]));

        manifest.Animations.Clear();
        var (again, _) = await store.ExportAsync(workspace.RootPath, manifest, parts, snapshot, attackSources: attacks);
        Assert.Equal(DocumentSaveStatus.Saved, again.Status);
        Assert.False(System.IO.File.Exists(moving));
    }
}
