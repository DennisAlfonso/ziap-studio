using System.Text.Json;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.Services.Tests;

public sealed class CharacterAttackTests
{
    [Fact]
    public async Task ReadsCombosDefaultsStaffSequenceAndTimings()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteFile("js/plugins.js", "var $plugins = " + JsonSerializer.Serialize(new[] { new
        {
            name = "zenkaiDevPlugins/FHD_MeleeComboBridge", status = true,
            parameters = new Dictionary<string, string> { ["comboSkillIds"] = "[\"4\",\"5\"]", ["heavySkillId"] = "7" },
        } }) + ";");
        workspace.WriteFile("js/plugins/zenkaiDevPlugins/FHD_StaffCombat.js",
            "Staff.skillIds = Object.freeze([344,345]);\nStaff.heavySkillId = 348;");
        static object Row(int id, int wtype, string note, int attack) =>
            new { id, wtypeId = wtype, note, traits = new[] { new { code = 35, dataId = attack } } };
        workspace.WriteFile("data/Weapons.json", JsonSerializer.Serialize(new object?[]
        {
            null, Row(1, 1, "", 3), Row(2, 1, "", 3), Row(3, 1, "<meleeComboSkills:9,9>\n<meleeHeavySkill:10>", 9),
            Row(4, 1, "", 344), Row(5, 3, "", 343),
        }));
        workspace.WriteFile("data/Skills.json", JsonSerializer.Serialize(new object?[]
        {
            null,
            new { id = 3, name = "Normale", note = "<ABS>\nreloadTime:0.5\nactionStartDelay:10\n</ABS>" },
            new { id = 7, name = "Pesante", note = "<ABS>\nreloadTime:a.atk\nrepeatOnUse:15\nrepeatDelay:80\n</ABS>" },
        }));
        var project = new ZiapProject { Id = "a", Name = "a", Path = workspace.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz };
        AppearanceWeapon Weapon(int id, string subtype, bool firearm = false) => new(id, "W" + id, subtype, false, firearm);

        var types = await new CharacterAttackReader(new FileSystemService()).ReadAsync(project,
            [Weapon(1, "sword"), Weapon(2, "sword"), Weapon(3, "sword"), Weapon(4, "staff"), Weapon(5, "pistol", true)]);

        Assert.Equal(["pistol", "staff", "sword"], types.Select(t => t.Subtype));
        Assert.Equal("colpo", Assert.Single(types[0].Moves).Id);
        Assert.Equal([344, 345, 348], types[1].Moves.Select(m => m.SkillId));
        var sword = types[2];
        Assert.Equal(["leggero-1", "leggero-2", "leggero-3", "pesante"], sword.Moves.Select(m => m.Id));
        Assert.Equal([3, 4, 5, 7], sword.Moves.Select(m => m.SkillId));
        Assert.Equal("W3", Assert.Single(sword.Different).Name);
        Assert.Equal((0.5, 10), (sword.Moves[0].Skill!.PauseSeconds, sword.Moves[0].Skill!.ImpactUpdates));
        // A formula stays unknown rather than being guessed.
        Assert.Equal((null, 15, 80), (sword.Moves[3].Skill!.PauseSeconds, sword.Moves[3].Skill!.Repeats, sword.Moves[3].Skill!.RepeatDelayMs));
        Assert.Null(sword.Moves[1].Skill);
    }
}
