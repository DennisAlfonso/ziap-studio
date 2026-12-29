using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Fusion.Combat;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Tests;

/// <summary>
/// Prove sul progetto Fusion vero (sola lettura). Si cercano accanto al repository di Studio o in
/// FHD_PROJECT; senza, risultano saltate e non superate.
/// </summary>
public sealed class FusionProjectFactAttribute : FactAttribute
{
    public static readonly string? ProjectPath = Find();

    public FusionProjectFactAttribute()
    {
        if (ProjectPath is null) Skip = "Progetto Fusion non trovato (variabile FHD_PROJECT).";
    }

    private static string? Find()
    {
        var configured = Environment.GetEnvironmentVariable("FHD_PROJECT");
        if (!string.IsNullOrWhiteSpace(configured)) return Directory.Exists(configured) ? configured : null;
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "Fusion-Hexella-Dive");
            if (File.Exists(Path.Combine(candidate, CombatContract.RelativePath))) return candidate;
        }
        return null;
    }
}

public sealed partial class CombatWorkspaceTests
{
    // ---- Progetto sintetico: contratto assente, incompatibile, incompleto ---------------------------

    [Fact]
    public async Task Workspace_WithoutContract_ShowsDataWithoutInterpretingIt()
    {
        using var project = Fixture();

        var workspace = await LoadAsync(project.RootPath);

        Assert.Equal("Missing", workspace.ContractStatus);
        Assert.Contains(workspace.Diagnostics, entry => entry.Code == "contract.missing");
        var ability = Assert.Single(Assert.Single(workspace.Classes).Abilities);
        var tag = Field(ability, "<FHD_DOT_DURATION>");
        Assert.Equal(CombatProvenance.Unverified, tag.Provenance);
        Assert.Equal("15", tag.Value);
        Assert.Equal(CombatNextPhase.ReadOnly, tag.NextPhase);
        Assert.DoesNotContain(ability.Effects.SelectMany(effect => effect.Fields), field => field.Precedence.Count > 0);
    }

    [Theory]
    [InlineData("""{ "schema": "fhd.combat-authoring", "schemaVersion": 2, "tags": [], "precedence": [] }""", "Incompatible")]
    [InlineData("""{ "schema": "altro", "schemaVersion": 1 }""", "Incompatible")]
    [InlineData("""{ "schema": """, "Invalid")]
    public async Task Workspace_WithUnusableContract_SaysSoAndInterpretsNothing(string contract, string status)
    {
        using var project = Fixture();
        project.WriteFile(CombatContract.RelativePath, contract);

        var workspace = await LoadAsync(project.RootPath);

        Assert.Equal(status, workspace.ContractStatus);
        Assert.Contains(workspace.Diagnostics, entry => entry.Code == "contract." + status.ToLowerInvariant());
        Assert.Single(Assert.Single(workspace.Classes).Abilities);
    }

    [Fact]
    public async Task Workspace_WithIncompleteContract_MarksUndeclaredTagsAsUnverified()
    {
        using var project = Fixture();
        project.WriteFile(CombatContract.RelativePath, """
            { "schema": "fhd.combat-authoring", "schemaVersion": 1, "contractVersion": "0.1.0",
              "scope": { "classIds": [1], "abilitySkillIds": [31], "stateIds": [101] },
              "tags": [], "absKeys": [], "precedence": [] }
            """);

        var workspace = await LoadAsync(project.RootPath);

        Assert.Equal("Loaded", workspace.ContractStatus);
        Assert.Contains(workspace.Diagnostics, entry => entry.Code == "contract.tag-unverified" && entry.SkillId == 31);
        Assert.Equal(CombatProvenance.Unverified, Field(workspace.Classes[0].Abilities[0], "<FHD_DOT_DURATION>").Provenance);
    }

    [Fact]
    public async Task Workspace_AbilityProfiles_ShowTheEffectiveValueAndBlockTheTag()
    {
        using var project = Fixture();
        var profile = JsonSerializer.Serialize(new[] { JsonSerializer.Serialize(new { skillId = "31", classId = "1", slot = "7", cost = "9", unlockItemId = "0" }) });
        project.WriteFile("js/plugins.js", "var $plugins =\n" + JsonSerializer.Serialize(new[]
        {
            new { name = "zenkaiDevPlugins/FHD_ClassData", status = true, description = "", parameters = new { abilityProfiles = profile } },
        }) + ";\n");

        var workspace = await LoadAsync(project.RootPath);

        var ability = workspace.Classes[0].Abilities[0];
        Assert.Equal(7, ability.Slot);
        var cost = Field(ability, "abilityProfiles", "Costo di sblocco");
        Assert.Equal(("9", CombatProvenance.Param, CombatNextPhase.ReadOnly), (cost.Value, cost.Provenance, cost.NextPhase));
        Assert.Contains(workspace.Diagnostics, entry => entry.Code == "plugin.ability-profiles");
    }

    [Theory]
    [InlineData("Math.max(Number(a.atk || 0) * 0.7, 1)", 0.7, "atk")]
    [InlineData("Math.max(Number(a.mhp || 0) * 0.15, 1)", 0.15, "mhp")]
    [InlineData("Math.max((Number(a.mhp || 0) + Number(a.msh || (a.customParam && a.customParam(1)) || 0)) * 0.1, 1)", 0.1, "mhp,msh")]
    public void Formulas_ReadM0CoefficientsWithoutRunningThem(string formula, double coefficient, string stats)
    {
        var parsed = CombatDamageFormulas.RecognizeM0(formula);

        Assert.NotNull(parsed);
        Assert.Equal((coefficient, stats), (parsed.Coefficient, string.Join(",", parsed.Stats)));
    }

    [Theory]
    [InlineData("a.atk * 4 - b.def * 2")]
    [InlineData("Math.max(Number(a.atk || 0) * 0.7, 1) + 5")]
    public void Formulas_LeaveAnythingElseUnrecognized(string formula) => Assert.Null(CombatDamageFormulas.RecognizeM0(formula));

    // ---- Progetto vero ------------------------------------------------------------------------------

    [FusionProjectFact]
    public void Contract_ResolverMatchesTheSharedConformanceCases()
    {
        var contract = RealContract();

        Assert.NotEmpty(contract.Conformance);
        foreach (var entry in contract.Conformance)
        {
            var stateId = entry.Rule == "ressawSelfState.duration" ? 113 : 115;
            var skill = entry.Skill.ToDictionary(pair => pair.Key.Replace("{state}", stateId.ToString()), pair => pair.Value);
            int? maxTurns = entry.State.TryGetValue("maxTurns", out var turns) ? turns.GetInt32() : null;

            var resolved = CombatPrecedenceResolver.Resolve(contract.Rule(entry.Rule)!,
                name => skill.GetValueOrDefault(name),
                name => entry.State.TryGetValue(name, out var value) ? value.ToString() : null,
                maxTurns, stateId);

            var expected = entry.Expect.ValueKind == JsonValueKind.String ? entry.Expect.GetString() : entry.Expect.GetRawText();
            Assert.True(expected == resolved.Value, $"{entry.Id}: atteso {expected}, risolto {resolved.Value}");
        }
    }

    [FusionProjectFact]
    public async Task RealProject_EveryParameterInScopeIsInterpretedOrDeclaredUncertain()
    {
        var workspace = await LoadAsync(FusionProjectFactAttribute.ProjectPath!);

        Assert.Equal("Loaded", workspace.ContractStatus);
        Assert.Equal([1, 2, 3, 4], workspace.Classes.Select(entry => entry.Id));
        Assert.Equal([31, 32, 33, 34, 35, 36, 37, 38], workspace.Classes[0].Abilities.Select(ability => ability.Id));
        Assert.Equal([41, 42, 43, 44, 45, 46, 47, 48], workspace.Classes[1].Abilities.Select(ability => ability.Id));
        Assert.Equal([52, 51, 53, 54, 55, 56, 57, 58], workspace.Classes[2].Abilities.Select(ability => ability.Id));
        Assert.All(workspace.Classes.Skip(3), entry =>
        {
            Assert.Empty(entry.Abilities);
            Assert.NotEmpty(entry.Placeholders);
        });
        Assert.Equal(Enumerable.Range(101, 23).Concat(Enumerable.Range(259, 6)), workspace.States.Select(state => state.Id));
        Assert.DoesNotContain(workspace.Diagnostics, entry => entry.Severity == "error");
        Assert.DoesNotContain(workspace.Diagnostics, entry => entry.Code.StartsWith("contract.", StringComparison.Ordinal) || entry.Code == "note.inline-tag");
        // L'unico parametro in ambito di cui non si conosce il consumatore nel combattimento.
        var uncertain = workspace.States.SelectMany(state => state.Fields.Where(field => field.Provenance == CombatProvenance.Unverified)
            .Select(field => $"{state.Id} {field.Label}")).ToArray();
        Assert.Equal(["118 Marchio del tifone"], uncertain);
        Assert.Empty(workspace.Classes.SelectMany(entry => entry.Abilities).SelectMany(ability => ability.Sections)
            .SelectMany(section => section.Fields).Where(field => field.Provenance == CombatProvenance.Unverified));
    }

    [FusionProjectFact]
    public async Task RealProject_ReuefMatchesTheAppliedBaselines()
    {
        var table = Path.Combine(FusionProjectFactAttribute.ProjectPath!, "docs", "FHD_PlayerAbilityBalance_CurrentState.md");
        var rows = AppliedRow().Matches(await File.ReadAllTextAsync(table)).ToDictionary(match => int.Parse(match.Groups["id"].Value));
        var reuef = (await LoadAsync(FusionProjectFactAttribute.ProjectPath!)).Classes[0];

        Assert.Equal(8, reuef.Abilities.Count);
        foreach (var ability in reuef.Abilities)
        {
            var row = rows[ability.Id];
            Assert.NotEqual(string.Empty, ability.Baseline);
            Assert.Equal(row.Groups["cost"].Value.Trim(), ability.CostSummary);
            Assert.Equal(row.Groups["cooldown"].Value.Trim(), ability.CooldownSummary);
            var duration = row.Groups["dot"].Value.Trim();
            if (duration == "—") Assert.Equal("—", ability.DotSummary);
            else Assert.EndsWith("per " + duration, ability.DotSummary);
        }

        AbilityShows(reuef, 31, "B2", "B2 500% · Maestria Hex", "B2 160%/s · Maestria Hex per 15 s", "1 impatto");
        AbilityShows(reuef, 32, "M0", "70% di Potere attuale per impatto (colpo M0; la Combustione è B2)", "B2 60%/s · Maestria Hex per 20 s", "5 ripetizioni");
        AbilityShows(reuef, 33, "None", "Nessun danno diretto", "—", "Nessun colpo offensivo");
        AbilityShows(reuef, 34, "M0", "40% di Potere attuale per impatto (colpo M0; la Combustione è B2)", "B2 30%/s · Maestria Hex per 13 s", "4 ripetizioni");
        AbilityShows(reuef, 35, "B2", "B2 300% · Maestria Hex", "B2 40%/s · Maestria Hex per 18 s", "1 impatto");
        AbilityShows(reuef, 36, "M0", "15% di PS massimi attuale (colpo M0; la Combustione è B2)", "B2 20%/s · Maestria Hex per 15 s", "1 impatto");
        AbilityShows(reuef, 37, "M0", "75% di Potere attuale per impatto", "—", "2 cerchi");
        AbilityShows(reuef, 38, "B2", "B2 40% · Maestria Hex per impatto", "B2 30%/s · Maestria Hex per 30 s", "30 impatti totali in 1 ondata");

        // Il 10% dello stato 101 è un ripiego dichiarato, non il valore di Torrente.
        var torrent = reuef.Abilities[0].Effects.Single(effect => effect.StateId == 101);
        var fallback = torrent.Fields.Single(field => field.Label == "Ripiego dello stato");
        Assert.Equal(("10%", true), (fallback.Value, fallback.Unused));
        // La correzione della mira di Ustione presente nel repository.
        Assert.Contains(reuef.Abilities[1].Sections.SelectMany(section => section.Fields), field => field.Label == "Mira · portata" && field.Value == "10 caselle");
        Assert.Contains(reuef.Abilities[1].Sections.SelectMany(section => section.Fields), field => field.Label == "Mira · cono" && field.Value == "90°");
        // D4 rivista: all'apertura nessuna protezione è attiva, quindi i campi con un collegamento sono modificabili, mai «protetti».
        Assert.DoesNotContain(reuef.Abilities.SelectMany(ability => ability.Sections).SelectMany(section => section.Fields),
            field => field.NextPhase == CombatNextPhase.Protected);
        Assert.Contains(reuef.Abilities.SelectMany(ability => ability.Sections).SelectMany(section => section.Fields),
            field => field.NextPhase == CombatNextPhase.Editable);
    }

    private static IEnumerable<CombatField> AllFields(CombatWorkspace workspace) =>
        workspace.Classes.SelectMany(entry => entry.Abilities).SelectMany(ability =>
                ability.Sections.SelectMany(section => section.Fields).Concat(ability.Effects.SelectMany(effect => effect.Fields)).Concat(ability.Sustain.Select(item => item.Field)))
            .Concat(workspace.States.SelectMany(state => state.Fields));

    [FusionProjectFact]
    public async Task RealProject_PluginCalculatedAbilitiesShowRuntimeCoefficients()
    {
        var workspace = await LoadAsync(FusionProjectFactAttribute.ProjectPath!);
        var ressaw = workspace.Classes[1];

        foreach (var (id, tags) in new (int, string[])[] { (47, ["FHD_DAMAGE_MHP_RATE", "FHD_CONVERGENCE_BURST_MSH_RATE"]) })
        {
            var ability = ressaw.Abilities.Single(entry => entry.Id == id);
            Assert.Equal("Plugin", ability.DamageModel);
            Assert.DoesNotContain("FHD_", ability.DamageSummary, StringComparison.Ordinal);
            Assert.Contains("10%", ability.DamageSummary, StringComparison.Ordinal);
            var damage = ability.Sections.Single(section => section.Title == "Danno").Fields;
            var formula = damage.Single(field => field.Label == "Formula di RPG Maker");
            Assert.True(formula.Unused);
            Assert.Equal(CombatNextPhase.ReadOnly, formula.NextPhase);
            Assert.All(tags, tag => Assert.Contains(damage, field => field.Source.EndsWith($"<{tag}>", StringComparison.Ordinal)));
        }
        // PAB.6.16a: Punto Zero non è più calcolato dal plugin con la Resistenza: è un colpo B2 sul Potere, con il critico garantito.
        var zero = ressaw.Abilities.Single(entry => entry.Id == 48);
        Assert.Equal("B2", zero.DamageModel);
        Assert.DoesNotContain("FHD_", zero.DamageSummary, StringComparison.Ordinal);
        Assert.Contains("Potere", zero.DamageSummary, StringComparison.Ordinal);
        var zeroDamage = zero.Sections.Single(section => section.Title == "Danno").Fields;
        Assert.All(new[] { "FHD_B2_INITIAL", "FHD_B2_WEIGHT", "FHD_B2_STAT" },
            tag => Assert.Contains(zeroDamage, field => field.Source.EndsWith($"<{tag}>", StringComparison.Ordinal)));
        Assert.Contains(AllFields(workspace), field => field.Source.StartsWith("Skills.json #48", StringComparison.Ordinal) && field.Source.EndsWith("<FHD_GUARANTEED_CRITICAL>", StringComparison.Ordinal));
        Assert.DoesNotContain(AllFields(workspace), field => field.Source.StartsWith("Skills.json #48", StringComparison.Ordinal)
            && (field.Source.EndsWith("<FHD_DAMAGE_ATK_RATE>", StringComparison.Ordinal) || field.Source.EndsWith("<FHD_DEFENSE_IGNORE_RATE>", StringComparison.Ordinal)));
        Assert.Equal("ATTIVA", zero.Formulas.Single(application => application.ModelId == "b2").Classification);
        foreach (var stateId in new[] { 120, 121 })
            Assert.Contains(AllFields(workspace), field => field.Source.StartsWith($"States.json #{stateId}", StringComparison.Ordinal) && field.Source.EndsWith("<FHD_CLASS_BOUND>", StringComparison.Ordinal));
        var drowned = workspace.States.Single(state => state.Id == 101);
        Assert.NotEmpty(drowned.Baselines);
        Assert.Contains(drowned.UsedBy, use => use.Kind == "Abilità" && use.Id == 37 && use.Relation == "consuma");
        Assert.DoesNotContain(drowned.Fields, field => field.NextPhase == CombatNextPhase.Protected);
        Assert.Contains(drowned.Fields, field => field.NextPhase == CombatNextPhase.Editable);
    }

    [FusionProjectFact]
    public async Task RealProject_DeclaredBaselineRecordsMatchWhatStudioComputes_AndAreAligned()
    {
        var root = FusionProjectFactAttribute.ProjectPath!;
        var service = new CombatBaselineService();
        service.Refresh(true, File.ReadAllText(Path.Combine(root, CombatContract.RelativePath)),
            File.ReadAllText(Path.Combine(root, "data", "Skills.json")), File.ReadAllText(Path.Combine(root, "data", "States.json")),
            File.ReadAllText(Path.Combine(root, "data", "fusion", "combat-baseline-v1.json")));

        Assert.True(service.Scope.Available, service.Scope.Message);
        Assert.Empty(service.Scope.Unresolved);
        var declared = service.Contract!.BaselineRecords.ToDictionary(record => $"{record.File}:{record.Id}", record => record.Baselines.Order().ToArray());
        var computed = service.Scope.Records.ToDictionary(pair => pair.Key, pair => pair.Value.Order().ToArray());
        Assert.Equal(declared.Keys.Order(), computed.Keys.Order());
        Assert.All(declared, pair => Assert.Equal(pair.Value, computed[pair.Key]));
        Assert.All(service.Statuses([], enforced: true), status =>
        {
            Assert.True(status.FingerprintsKnown);
            Assert.False(status.Misaligned, status.Name);
        });
    }

    [FusionProjectFact]
    public async Task RealProject_ShowsB2AsAReferenceMultiplierAndTheStateFallbackAsUnused()
    {
        var workspace = await LoadAsync(FusionProjectFactAttribute.ProjectPath!);
        var burn = workspace.Classes[0].Abilities.Single(ability => ability.Id == 32);

        var spirit = burn.Effects.Single(effect => effect.StateId == 102);
        Assert.Contains(spirit.Fields, field => field.Label == "Esplosione" && field.Value.StartsWith("B2 50%"));
        Assert.Contains(spirit.Fields, field => field.Label == "Ripiego dello stato (danno)" && field is { Unused: true, Value: "10%" });
        var tick = burn.Effects.Single(effect => effect.StateId == 101).Fields.Single(field => field.Label == "Tick");
        Assert.Contains("non è una percentuale della statistica attuale", tick.Note);
        Assert.Contains("ogni impatto", burn.Sections.Single(section => section.Title == "Danno").Fields.Single(field => field.Label == "Il coefficiente vale per").Value);
        var torrent = workspace.Classes[0].Abilities.Single(ability => ability.Id == 31);
        Assert.Equal("un colpo singolo", torrent.Sections.Single(section => section.Title == "Danno").Fields.Single(field => field.Label == "Il coefficiente vale per").Value);
        // Senza store la protezione è solo informativa, e il workspace lo dice.
        Assert.All(workspace.Baselines, status => Assert.False(status.Enforced));
    }

    [FusionProjectFact]
    public async Task RealProject_ReadingChangesNoFile()
    {
        var root = FusionProjectFactAttribute.ProjectPath!;
        string[] files =
        [
            "data/Skills.json", "data/States.json", "data/Classes.json", "data/Weapons.json", "data/Enemies.json",
            "data/FHD_BalanceReference.json", "data/FusionCombat.json", "js/plugins.js", CombatContract.RelativePath,
        ];
        string Hash(string relative) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, relative))));
        var before = files.Select(Hash).ToArray();

        await LoadAsync(root);

        Assert.Equal(before, files.Select(Hash).ToArray());
    }

    // ---- Supporto -----------------------------------------------------------------------------------

    [GeneratedRegex(@"^\| (?<id>\d+) \| [^|]+ \| [^|]+ \| (?<cost>[^|]+) \| (?<cooldown>[^|]+) \| (?<dot>[^|]+) \|", RegexOptions.Multiline)]
    private static partial Regex AppliedRow();

    private static CombatContract RealContract() => CombatContract.Parse(
        File.ReadAllText(Path.Combine(FusionProjectFactAttribute.ProjectPath!, CombatContract.RelativePath))).Contract!;

    private static void AbilityShows(CombatClass entry, int id, string model, string damage, string periodic, string impacts)
    {
        var ability = entry.Abilities.Single(candidate => candidate.Id == id);
        Assert.Equal((model, damage, periodic, impacts), (ability.DamageModel, ability.DamageSummary, ability.DotSummary, ability.ImpactSummary));
    }

    private static CombatField Field(CombatAbility ability, string source, string? label = null) =>
        ability.Sections.SelectMany(section => section.Fields)
            .Single(field => field.Source.EndsWith(source, StringComparison.Ordinal) && (label is null || field.Label == label));

    private static async Task<CombatWorkspace> LoadAsync(string root) =>
        (await new CombatWorkspaceService(new FileSystemService(),
                new CompositeLocalizationTextResolver(new LocalizationService([new FusionLocalizationProvider(new FileSystemService())])))
            .LoadAsync(
                new ZiapProject { Id = "test", Name = "test", Path = root, ProjectType = KnownProjectTypes.RpgMakerMz },
                new DocumentDescriptor
                {
                    Id = new DocumentId("test:classes"),
                    DisplayName = "Classi",
                    Kind = DocumentKind.RpgMakerDatabase,
                    ResourceId = new Uri(CombatWorkspaceService.ResourceUri),
                })).Workspace;

    private static TestWorkspace Fixture()
    {
        var project = new TestWorkspace();
        project.WriteFile("js/plugins/zenkaiDevPlugins/FHD_ClassData.js", "// test");
        project.WriteFile("js/plugins.js", "var $plugins =\n[];\n");
        project.WriteFile("data/Classes.json", """[null, { "id": 1, "name": "Reuef", "note": "<fhd_class_element:2>", "learnings": [], "params": [[0, 10]] }]""");
        project.WriteFile("data/Skills.json", """
            [null, { "id": 31, "name": "Torrente", "stypeId": 3, "mpCost": 0, "effects": [{ "code": 21, "dataId": 101, "value1": 1 }],
              "damage": { "type": 1, "formula": "a.atk", "elementId": 2 },
              "note": "<fhd_class:1>\n<fhd_class_slot:1>\n<tpu_cost: 10000>\n<FHD_DOT_DURATION:15>" }]
            """);
        project.WriteFile("data/States.json", """[null, { "id": 101, "name": "Combustione", "maxTurns": 15, "note": "<FHD_DOT:Redux>", "traits": [] }]""");
        return project;
    }
}
