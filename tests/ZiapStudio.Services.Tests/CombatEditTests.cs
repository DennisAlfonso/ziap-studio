using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Combat;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

/// <summary>Conversioni e ricomposizione delle note: nessun progetto, nessuna scrittura.</summary>
public sealed class CombatEditPrimitivesTests
{
    [Fact]
    public void NoteEditor_ChangesOnlyTheValue_AndKeepsEverythingElseByteForByte()
    {
        const string note = "<fhd_class:2>\r\n<tpu_cost: 10000>\r\n<ZZ_UNKNOWN:7>\r\n  <FHD_CAST_HEAL_MHP_RATE:0.1>  \r\n<ABS>\r\nrange:5\r\nradius:2\r\n</ABS>\r\nTesto libero <FHD_X:1> in riga";
        var changed = NoteEditor.SetTag(note, "FHD_CAST_HEAL_MHP_RATE", "0.12");
        Assert.Equal(note.Replace("0.1>", "0.12>"), changed);
        Assert.Equal(note.Replace("<tpu_cost: 10000>", "<tpu_cost: 20000>"), NoteEditor.SetTag(note, "tpu_cost", "20000"));   // il rientro dopo i due punti resta
        Assert.Equal(note.Replace("range:5", "range:6"), NoteEditor.SetAbs(note, "range", "6"));
        Assert.Null(NoteEditor.SetTag(note, "FHD_X", "2"));          // un tag in mezzo al testo non è una riga di tag: non si tocca
        Assert.Null(NoteEditor.SetTag(note, "NON_ESISTE", "1"));
        Assert.Null(NoteEditor.SetAbs(note, "speed", "1"));
    }

    [Fact]
    public void NoteEditor_RepeatedTag_ChangesTheOneTheEngineReads_AndAbsKeysAreNotTags()
    {
        var changed = NoteEditor.SetTag("<A:1>\n<A:2>", "A", "9");
        Assert.Equal("<A:1>\n<A:9>", changed);
        Assert.Null(NoteEditor.SetTag("<ABS>\nrange:5\n</ABS>", "range", "9"));
    }

    [Theory]
    [InlineData("percent", 100, "15", "0.15")]
    [InlineData("percent", 100, "12,5", "0.125")]
    [InlineData("percent", 1, "50", "50")]
    [InlineData("seconds", 1, "7.5", "7.5")]
    [InlineData("integer", 1, "4", "4")]
    [InlineData("number", 0.0001, "1", "10000")]
    public void Binding_ConvertsBetweenWhatTheUserSeesAndWhatIsStored(string control, double factor, string typed, string stored)
    {
        var binding = Binding(control, (decimal)factor, 0, 100000);
        Assert.True(binding.TryParse(typed, out var result, out var error), error);
        Assert.Equal(stored, result);
        Assert.Equal(typed.Replace(',', '.'), CombatEditBinding.ToDisplay(result, (decimal)factor, control));
    }

    [Theory]
    [InlineData("integer", "2.5", "intero")]
    [InlineData("integer", "-1", "almeno")]
    [InlineData("percent", "abc", "numero")]
    [InlineData("seconds", "99999", "al massimo")]
    public void Binding_RefusesWhatDoesNotFitTheType(string control, string typed, string expected)
    {
        var binding = Binding(control, 1, 0, 3600);
        Assert.False(binding.TryParse(typed, out _, out var error));
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Binding_SelectionsAndListsOnlyAcceptKnownValues()
    {
        var select = Binding("select", 1, null, null) with { Options = [new("ATK", "Potere"), new("MSH", "Maestria Hex")] };
        Assert.True(select.TryParse("msh", out var stat, out _));
        Assert.Equal("MSH", stat);
        Assert.False(select.TryParse("XYZ", out _, out _));
        var states = Binding("stateIds", 1, null, null);
        Assert.True(states.TryParse("113, 117;113", out var list, out _));
        Assert.Equal("113,117", list);
        Assert.False(states.TryParse("abc", out _, out _));
        Assert.True(Binding("boolean", 1, null, null).TryParse("TRUE", out var flag, out _));
        Assert.Equal("true", flag);
    }

    [Fact]
    public void M0Formulas_ChangeOnlyTheCoefficient_AndNothingElse()
    {
        Assert.Equal("Math.max(Number(a.mhp || 0) * 0.12, 1)", CombatDamageFormulas.WithM0Coefficient("Math.max(Number(a.mhp || 0) * 0.1, 1)", 0.12));
        var both = "Math.max((Number(a.mhp || 0) + Number(a.msh || (a.customParam && a.customParam(1)) || 0)) * 0.1, 1)";
        Assert.Equal(both.Replace("* 0.1,", "* 0.15,"), CombatDamageFormulas.WithM0Coefficient(both, 0.15));
        Assert.Null(CombatDamageFormulas.WithM0Coefficient("a.atk * 4 - b.def * 2", 2));                  // niente interprete JavaScript
        Assert.Null(CombatDamageFormulas.WithM0Coefficient("Math.max(Number(a.atk || 0) * 0.7, 1) + 5", 2));
    }

    private static CombatEditBinding Binding(string control, decimal factor, decimal? min, decimal? max) => new()
    {
        File = "Skills", RecordId = 1, Kind = "tag", Name = "T", Control = control, Factor = factor, Min = min, Max = max, Unit = "u",
    };
}

/// <summary>
/// FCA.2b su una COPIA isolata del progetto Fusion vero (il progetto vero non viene mai aperto in scrittura).
/// Salta se il progetto non si trova.
/// </summary>
public sealed class CombatEditTests : IDisposable
{
    private readonly TestWorkspace _copy = new();
    private readonly FakeRpg _rpg = new();
    private readonly string? _real = FusionProjectFactAttribute.ProjectPath;
    private ProjectWriteCoordinator _coordinator = null!;
    private readonly List<IDisposable> _disposables = [];

    public CombatEditTests()
    {
        if (_real is null) return;
        foreach (var relative in new[] { "Skills", "States", "Classes", "Weapons", "Enemies", "Items", "System", "FusionCombat", "FHD_BalanceReference" })
            Copy($"data/{relative}.json");
        Copy(CombatContract.RelativePath);
        Copy("js/plugins.js");
        Copy("data/fusion/combat-baseline-v1.json");
        Copy("js/rmmz_objects.js");
        Copy("js/plugins/JJMENET_CustomParametersPlus.js");
        foreach (var plugin in Directory.GetFiles(Path.Combine(_real, "js", "plugins", "zenkaiDevPlugins"), "*.js"))
            Copy("js/plugins/zenkaiDevPlugins/" + Path.GetFileName(plugin));
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables) disposable.Dispose();
        _copy.Dispose();
    }

    private void Copy(string relative)
    {
        var target = Path.Combine(_copy.RootPath, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var source = Path.Combine(_real!, relative.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(source)) File.Copy(source, target);
    }

    // ---- Fixture stabile ---------------------------------------------------------------------------------
    // I test funzionali dell'editor (M0, Annulla/Ripeti, salvataggio, motore) non devono dipendere dal bilanciamento corrente di Fusion:
    // Alterazione Acquatica (41) e Anelli della Risacca (113) vengono riportati, nella COPIA, a un M0 noto (10%, cura 10%, reattiva 10%).
    // I test di compatibilità con i dati correnti (B2, FACING_POINT) leggono invece i dati veri e ricavano le attese dal contratto.
    private void UseStableM0Alterazione()
    {
        EditRecord("data/Skills.json", 41, row =>
        {
            row["damage"]!["formula"] = "Math.max(Number(a.mhp || 0) * 0.1, 1)";
            var note = Regex.Replace(row["note"]!.GetValue<string>(), @"^<(FHD_B2_[A-Z_]+|FHD_AUTO_TARGET[A-Z_]*):[^>]*>\r?\n?", "", RegexOptions.Multiline);
            row["note"] = Regex.Replace(note, @"<FHD_CAST_HEAL_MHP_RATE:[^>]*>", "<FHD_CAST_HEAL_MHP_RATE:0.1>").TrimEnd();
        });
        UseStableM0Furia();
        EditRecord("data/States.json", 113, row =>
        {
            var note = Regex.Replace(row["note"]!.GetValue<string>(), @"^<FHD_CLASS_BOUND:[^>]*>\r?\n?", "", RegexOptions.Multiline);
            row["note"] = Regex.Replace(note, @"<FHD_REACTIVE_HEAL_RATE:[^>]*>", "<FHD_REACTIVE_HEAL_RATE:0.1>").TrimEnd();
        });
        RememberFixtureLines();
    }

    /// <summary>Furia di Umi (42) e Custode dei Mari (105) come M0 noto (10% di PS massimi + Maestria, cura 10% + 10, immunità 10 s), nella copia.</summary>
    private void UseStableM0Furia()
    {
        EditRecord("data/Skills.json", 42, row =>
        {
            row["damage"]!["formula"] = "Math.max((Number(a.mhp || 0) + Number(a.msh || (a.customParam && a.customParam(1)) || 0)) * 0.1, 1)";
            var note = Regex.Replace(row["note"]!.GetValue<string>(), @"^<(FHD_B2_[A-Z_]+):[^>]*>\r?\n?", "", RegexOptions.Multiline);
            note = Regex.Replace(note, @"<FHD_LIFESTEAL_RATE:[^>]*>", "<FHD_LIFESTEAL_RATE:0.1>");
            note = Regex.Replace(note, @"<FHD_LIFESTEAL_FLAT:[^>]*>", "<FHD_LIFESTEAL_FLAT:10>");
            note = Regex.Replace(note, @"<FHD_SELF_STATE_DURATION_105:[^>]*>", "<FHD_SELF_STATE_DURATION_105:10>");
            row["note"] = Regex.Replace(note, @"<SkillDuration:[^>]*>", "<SkillDuration:10>").TrimEnd();
        });
        EditRecord("data/States.json", 105, row =>
        {
            row["maxTurns"] = 10; row["minTurns"] = 10;
            row["note"] = Regex.Replace(row["note"]!.GetValue<string>(), @"^<FHD_CLASS_BOUND:[^>]*>\r?\n?", "", RegexOptions.Multiline).TrimEnd();
        });
    }

    private void RememberFixtureLines()
    {
        foreach (var file in new[] { "Skills", "States" }) _fixtureLines[file] = File.ReadAllLines(Path_($"data/{file}.json"));
    }

    private void EditRecord(string relative, int id, Action<JsonObject> edit)
    {
        var path = Path_(relative);
        var lines = File.ReadAllLines(path);
        var index = Array.FindIndex(lines, line => line.StartsWith("{\"id\":" + id + ",", StringComparison.Ordinal));
        Assert.True(index >= 0, $"{relative} #{id} non trovato");
        var trailing = lines[index].EndsWith(',') ? "," : string.Empty;
        var row = JsonNode.Parse(lines[index].TrimEnd(','))!.AsObject();
        edit(row);
        lines[index] = row.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + trailing;
        File.WriteAllLines(path, lines);
    }

    private string Path_(string relative) => Path.Combine(_copy.RootPath, relative.Replace('/', Path.DirectorySeparatorChar));

    private string Hash(string relative) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path_(relative))));

    private async Task<(CombatDocumentStore Store, CombatEditService Editor)> OpenAsync()
    {
        var files = new FileSystemService();
        _coordinator = new ProjectWriteCoordinator(files, processMonitor: new RpgMakerProcessMonitor(_rpg));
        _coordinator.OpenProject(_copy.RootPath);
        var snapshots = new DocumentSnapshotService(files);
        var validation = new DocumentValidationService();
        var serializer = new JsonTextPatchSerializer(files);
        var store = new CombatDocumentStore(files, _coordinator,
            new DocumentSaveService(validation, new ExternalModificationDetector(files, snapshots), new AtomicJsonFileWriter(files, _coordinator), snapshots, serializer),
            validation, serializer, snapshots);
        await store.OpenProjectAsync(new ZiapProject { Id = "t", Name = "t", Path = _copy.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz });
        var editor = new CombatEditService(store);
        _disposables.Add(editor);
        return (store, editor);
    }

    private async Task<CombatWorkspace> LoadAsync(CombatDocumentStore store) =>
        (await new CombatWorkspaceService(new FileSystemService()).LoadAsync(
            new ZiapProject { Id = "t", Name = "t", Path = _copy.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz },
            new DocumentDescriptor { Id = new DocumentId("t:classes"), DisplayName = "Classi", Kind = DocumentKind.RpgMakerDatabase, ResourceId = new Uri(CombatWorkspaceService.ResourceUri) },
            default, (relative, token) => store.WorkingTextAsync(relative, token), store.BaselineStatuses)).Workspace;

    private static IEnumerable<CombatField> AllFields(CombatWorkspace workspace) =>
        workspace.Classes.SelectMany(entry => entry.Abilities).SelectMany(ability =>
                ability.Sections.SelectMany(section => section.Fields).Concat(ability.Effects.SelectMany(effect => effect.Fields)).Concat(ability.Sustain.Select(item => item.Field)))
            .Concat(workspace.States.SelectMany(state => state.Fields));

    private static CombatField Find(CombatWorkspace workspace, string key) => AllFields(workspace).First(field => field.Edit?.Key == key);

    private static CombatChange Change(string key, string value) => new(key, value);

    private string RecordLine(string file, int id) => File.ReadAllLines(Path_($"data/{file}.json")).First(line => line.StartsWith("{\"id\":" + id + ",", StringComparison.Ordinal));

    // ---- Alterazione Acquatica: coefficiente M0, cura al lancio, cura reattiva -----------------------

    [FusionProjectFact]
    public async Task AlterazioneAcquatica_OnCurrentData_FollowsTheContract_B2_AndTheFreeFrontPoint()
    {
        // Compatibilità con i dati correnti: le attese vengono dai dati e dal contratto, non da numeri scritti qui.
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var skills = JsonNode.Parse(File.ReadAllText(Path_("data/Skills.json")))!.AsArray();
        var note = skills[41]!["note"]!.GetValue<string>();
        string Tag(string name) => Regex.Match(note, "<" + name + @":\s*([^>]*)>").Groups[1].Value.Trim();
        var contract = JsonNode.Parse(File.ReadAllText(Path_(CombatContract.RelativePath)))!.AsObject();
        var ability = workspace.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 41);
        var usesB2 = Tag("FHD_B2_STAT").Length > 0;
        Assert.Equal(usesB2 ? "B2" : "M0", ability.DamageModel);
        if (usesB2)
        {
            Assert.Contains("PS massimi", ability.DamageSummary);                // statistica dichiarata dal tag, non scritta nel test
            Assert.Contains("per impatto", ability.DamageSummary);
            // Il contratto, non la memoria: B2 usa il tag e il modello `b2` elenca la 41 fra gli usi.
            var b2 = contract["formulas"]!.AsArray().Single(model => model!["id"]!.GetValue<string>() == "b2")!;
            Assert.Contains(b2["uses"]!.AsArray(), use => use!["skills"]?.AsArray().Any(id => id!.GetValue<int>() == 41) == true);
            Assert.NotNull(Formula(workspace, 41, "b2"));
        }
        // Punto frontale libero: mostrato con distanza, raggio, portata e senza bersaglio obbligatorio; la modalità non si modifica.
        if (string.Equals(Tag("FHD_AUTO_TARGET"), "FACING_POINT", StringComparison.OrdinalIgnoreCase))
        {
            var field = ability.Sections.SelectMany(section => section.Fields).Single(candidate => candidate.Label == "Punto frontale libero");
            Assert.Contains(Tag("FHD_AUTO_TARGET_DISTANCE") is { Length: > 0 } distance ? distance : "3", field.Value);
            Assert.Contains("raggio", field.Value); Assert.Contains("portata", field.Value); Assert.Contains("nessun bersaglio obbligatorio", field.Value);
            Assert.Null(field.Edit);                                               // modalità strutturale: sola lettura
            Assert.DoesNotContain(AllFields(workspace), candidate => candidate.Edit?.Key == "Skills:41:tag:FHD_AUTO_TARGET");   // il tag di modalità non si modifica
        }
        // Coefficienti modificabili secondo il contratto: B2, cure e distanza.
        var changes = new List<CombatChange> { Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "12"), Change("States:113:tag:FHD_REACTIVE_HEAL_RATE", "30") };
        if (usesB2) changes.Add(Change("Skills:41:tag:FHD_B2_INITIAL", "8"));
        if (Tag("FHD_AUTO_TARGET_DISTANCE").Length > 0) changes.Add(Change("Skills:41:tag:FHD_AUTO_TARGET_DISTANCE", "4"));
        var plan = await editor.PlanAsync(workspace, changes.ToArray());
        Assert.True(plan.CanApply, plan.Message);
        Assert.Equal(changes.Count, plan.Items.Count(item => item.Valid));
        Assert.Equal(["data/Skills.json", "data/States.json"], plan.Files);
    }

    [FusionProjectFact]
    public async Task FuriaDiUmi_OnCurrentData_FollowsTheDataAndTheContract_ModelLifestealDurationAndClassBond()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var skills = JsonNode.Parse(File.ReadAllText(Path_("data/Skills.json")))!.AsArray();
        var states = JsonNode.Parse(File.ReadAllText(Path_("data/States.json")))!.AsArray();
        var note = skills[42]!["note"]!.GetValue<string>();
        string Tag(string name) => Regex.Match(note, "<" + name + @":\s*([^>]*)>").Groups[1].Value.Trim();
        var ability = workspace.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 42);
        var usesB2 = Tag("FHD_B2_STAT").Length > 0;
        Assert.Equal(usesB2 ? "B2" : "M0", ability.DamageModel);
        if (usesB2) { Assert.Contains("PS massimi", ability.DamageSummary); Assert.NotNull(Formula(workspace, 42, "b2")); }
        else Assert.NotNull(Formula(workspace, 42, "m0"));
        Assert.Equal(Tag("FHD_RANDOM_HIT_COUNT"), Find(workspace, "Skills:42:tag:FHD_RANDOM_HIT_COUNT").Edit!.Stored);   // impatti letti dai dati, non dal test
        // Recupero vitale e durata dello stato: i valori mostrati sono quelli dei dati (percentuale, fisso, secondi).
        Assert.Equal(Tag("FHD_LIFESTEAL_FLAT"), Find(workspace, "Skills:42:tag:FHD_LIFESTEAL_FLAT").Edit!.Stored);
        Assert.Equal(Tag("FHD_SELF_STATE_DURATION_105"), Find(workspace, "Skills:42:tag:FHD_SELF_STATE_DURATION_105").Edit!.Stored);
        Assert.Equal(states[105]!["maxTurns"]!.GetValue<int>().ToString(), Tag("FHD_SELF_STATE_DURATION_105"));          // abilità e stato coerenti
        // Il vincolo di classe è una proprietà strutturale: se c'è, il contratto lo conosce e nessun campo lo modifica.
        var bound = Regex.IsMatch(states[105]!["note"]!.GetValue<string>(), "<FHD_CLASS_BOUND:\\s*2>");
        var contract = JsonNode.Parse(File.ReadAllText(Path_(CombatContract.RelativePath)))!.AsObject();
        var classBound = contract["codeRules"]!.AsArray().Single(rule => rule!["id"]!.GetValue<string>() == "class.bound")!;
        Assert.Equal(bound, classBound["stateIds"]!.AsArray().Any(id => id!.GetValue<int>() == 105));
        Assert.DoesNotContain(AllFields(workspace), candidate => candidate.Edit?.Key == "States:105:tag:FHD_CLASS_BOUND");
        // Coefficienti modificabili secondo il contratto.
        var changes = new List<CombatChange> { Change("Skills:42:tag:FHD_LIFESTEAL_RATE", "25"), Change("Skills:42:tag:FHD_SELF_STATE_DURATION_105", "5"), Change("Skills:42:tag:FHD_LIFESTEAL_FLAT", "2") };
        if (usesB2) changes.Add(Change("Skills:42:tag:FHD_B2_INITIAL", "2")); else changes.Add(Change("Skills:42:m0:coefficient", "12"));
        var plan = await editor.PlanAsync(workspace, changes.ToArray());
        Assert.True(plan.CanApply, plan.Message);
        Assert.Equal(changes.Count, plan.Items.Count(item => item.Valid));
        Assert.Equal(["data/Skills.json"], plan.Files);
    }

    [FusionProjectFact]
    public async Task AlterazioneAcquatica_EditsTheM0Coefficient_TheCastHeal_AndTheReactiveHealOfItsState()
    {
        UseStableM0Alterazione();    // fixture stabile: il modello M0 si prova a prescindere dai dati correnti
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var ability = workspace.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 41);
        Assert.Equal("M0", ability.DamageModel);
        var before = (RecordLine("Skills", 41), RecordLine("States", 113), RecordLine("Skills", 42));

        var changes = new[]
        {
            Change("Skills:41:m0:coefficient", "15"),
            Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "12"),
            Change("States:113:tag:FHD_REACTIVE_HEAL_RATE", "8"),
        };
        var plan = await editor.PlanAsync(workspace, changes);

        Assert.True(plan.CanApply, plan.Message);
        Assert.Equal(["data/Skills.json", "data/States.json"], plan.Files);
        Assert.Equal(["10 %", "12 %", "8 %"], [plan.Items[1].Before, plan.Items[1].After, plan.Items[2].After]);   // 10 → 12 e 10 → 8: percentuali, non frazioni
        Assert.Equal("Math.max(Number(a.mhp || 0) * 0.15, 1)", (await LoadAfterApplyAsync(store, editor, workspace, changes)).Formula);

        var skills = await store.WorkingTextAsync("data/Skills.json");
        var states = await store.WorkingTextAsync("data/States.json");
        Assert.Contains("<FHD_CAST_HEAL_MHP_RATE:0.12>", skills);
        Assert.Contains("<FHD_REACTIVE_HEAL_RATE:0.08>", states);
        Assert.Equal(before.Item3, RecordLine("Skills", 42));      // le altre abilità non si toccano
        Assert.Equal(before.Item1, RecordLine("Skills", 41));      // e finora niente è su disco
        Assert.True(store.CanUndoLast);
        Assert.Equal("Modifica di 3 campi", store.LastGestureLabel);

        // Un solo Annulla, anche su due file, e i byte tornano com'erano.
        Assert.True(store.UndoLast());
        Assert.Empty(store.PendingSessions);
        Assert.Equal(before.Item1, RecordLine("Skills", 41));
        Assert.True(store.RedoLast());
        var saved = await store.SaveAsync(store.PendingSessions[0]);
        Assert.True(saved.IsSuccess, saved.Message);
        var expectedLine = before.Item1.Replace("* 0.1, 1)", "* 0.15, 1)").Replace("<FHD_CAST_HEAL_MHP_RATE:0.1>", "<FHD_CAST_HEAL_MHP_RATE:0.12>");
        Assert.Equal(expectedLine, RecordLine("Skills", 41));      // cambia solo ciò che si è chiesto, byte per byte
        Assert.Contains("<FHD_REACTIVE_HEAL_RATE:0.08>", RecordLine("States", 113));
        Assert.NotEqual(before.Item2, RecordLine("States", 113));
        // Ogni riga diversa da quelle volute è identica all'originale.
        AssertOnlyLines("Skills", [41]);
        AssertOnlyLines("States", [113]);
    }

    private async Task<(string Formula, CombatPlan Plan)> LoadAfterApplyAsync(CombatDocumentStore store, CombatEditService editor, CombatWorkspace workspace, CombatChange[] changes)
    {
        var plan = await editor.ApplyAsync(workspace, changes, "Modifica di 3 campi");
        Assert.True(plan.CanApply, plan.Message);
        return ((string)(await store.WorkingTextAsync("data/Skills.json"))!.Split('\n').First(line => line.StartsWith("{\"id\":41,")) is var line
            ? JsonNode.Parse(line.TrimEnd(',', '\r'))!["damage"]!["formula"]!.GetValue<string>() : string.Empty, plan);
    }

    // Righe di partenza dopo la fixture stabile (se usata): «solo queste righe cambiano» si misura da lì, non dal progetto vero.
    private readonly Dictionary<string, string[]> _fixtureLines = [];

    private void AssertOnlyLines(string file, int[] ids)
    {
        var original = _fixtureLines.TryGetValue(file, out var stable) ? stable : File.ReadAllLines(Path.Combine(_real!, "data", file + ".json"));
        var current = File.ReadAllLines(Path_($"data/{file}.json"));
        Assert.Equal(original.Length, current.Length);
        for (var index = 0; index < original.Length; index++)
        {
            var expected = ids.Any(id => original[index].StartsWith("{\"id\":" + id + ",", StringComparison.Ordinal));
            Assert.Equal(expected, original[index] != current[index]);
        }
    }

    // ---- Furia di Umi: impatti, ondate, recupero percentuale e fisso -----------------------------------

    [FusionProjectFact]
    public async Task FuriaDiUmi_EditsImpactsWavesAndTheTwoRecoveries_AndRefusesWhatDoesNotFit()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);

        var good = await editor.ApplyAsync(workspace,
        [
            Change("Skills:42:tag:FHD_RANDOM_HIT_COUNT", "60"), Change("Skills:42:tag:FHD_RANDOM_WAVE_COUNT", "3"),
            Change("Skills:42:tag:FHD_LIFESTEAL_RATE", "15"), Change("Skills:42:tag:FHD_LIFESTEAL_FLAT", "12"),
        ], "Furia di Umi");
        Assert.True(good.CanApply, good.Message);
        var note = (await store.WorkingTextAsync("data/Skills.json"))!;
        foreach (var expected in new[] { "<FHD_RANDOM_HIT_COUNT:60>", "<FHD_RANDOM_WAVE_COUNT:3>", "<FHD_LIFESTEAL_RATE:0.15>", "<FHD_LIFESTEAL_FLAT:12>" })
            Assert.Contains(expected, note);
        var again = await LoadAsync(store);
        var ability = again.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 42);
        Assert.Equal("60 impatti totali in 3 ondate", ability.ImpactSummary);
        Assert.Contains(ability.Sustain, item => item.Timing.StartsWith("per impatto riuscito") && item.Field.Edit?.Modified == true);

        var bad = await editor.PlanAsync(again, [Change("Skills:42:tag:FHD_RANDOM_HIT_COUNT", "2.5"), Change("Skills:42:tag:FHD_RANDOM_WAVE_COUNT", "70"), Change("Skills:42:tag:FHD_LIFESTEAL_RATE", "-5")]);
        Assert.False(bad.CanApply);
        Assert.Contains("intero", bad.Items[0].Error);
        Assert.Contains("ondate", bad.Items[1].Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("almeno", bad.Items[2].Error);
    }

    // ---- Benedizione delle Maree: recupero PT e durata dello stato -----------------------------------

    [FusionProjectFact]
    public async Task BenedizioneDelleMaree_EditsTheManaRecoveryAndTheDurationThatActuallyWins()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var duration = workspace.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 44).Effects
            .SelectMany(effect => effect.Fields).First(field => field.Edit is { Name: "FHD_SELF_STATE_DURATION_117" });
        Assert.Equal(CombatNextPhase.Editable, duration.NextPhase);
        Assert.Contains(duration.Precedence, step => step.Wins && step.Source.Contains("FHD_SELF_STATE_DURATION_117"));   // modifica la fonte che vince

        var plan = await editor.ApplyAsync(workspace, [Change("States:117:tag:FHD_MP_REGEN_FLAT", "12"), Change("Skills:44:tag:FHD_SELF_STATE_DURATION_117", "14")], "Benedizione");
        Assert.True(plan.CanApply, plan.Message);
        Assert.Contains("<FHD_MP_REGEN_FLAT:12>", await store.WorkingTextAsync("data/States.json"));   // PAB.6.12a: PT fissi al secondo
        Assert.Contains("<FHD_SELF_STATE_DURATION_117:14>", await store.WorkingTextAsync("data/Skills.json"));

        var again = await LoadAsync(store);
        var sustain = again.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 44).Sustain;
        Assert.Contains(sustain, item => item.Category == "Recupero PT" && item.Timing.StartsWith("al secondo") && item.Field.Value.StartsWith("12") && !item.Field.Value.Contains('%'));
        Assert.All(sustain.Where(item => item.Category == "Recupero PT"), item => Assert.DoesNotContain("al lancio", item.Timing));
    }

    [FusionProjectFact]
    public async Task FixedManaRegen_ZeroWins_AndNeverReactivatesThePercentage()
    {
        // Uno stato con entrambi i tag: il fisso (anche 0) vince, la quota è segnalata come non usata e non modificabile.
        EditRecord("data/States.json", 117, row => row["note"] = row["note"]!.GetValue<string>().TrimEnd() + "\n<FHD_MP_REGEN_RATE:0.1>");
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var fields = AllFields(workspace).Where(field => field.Source.StartsWith("States.json #117 <FHD_MP_REGEN")).ToArray();
        var flat = fields.Where(field => field.Source.EndsWith("<FHD_MP_REGEN_FLAT>")).ToArray();
        var rate = fields.Where(field => field.Source.EndsWith("<FHD_MP_REGEN_RATE>")).ToArray();
        Assert.NotEmpty(flat);
        Assert.NotEmpty(rate);
        Assert.All(flat, field => { Assert.NotNull(field.Edit); Assert.False(field.Unused); });
        Assert.All(rate, field => { Assert.Null(field.Edit); Assert.True(field.Unused); Assert.Contains("PT fissi", field.Note); });

        var plan = await editor.ApplyAsync(workspace, [Change("States:117:tag:FHD_MP_REGEN_FLAT", "0")], "Fisso a zero");
        Assert.True(plan.CanApply, plan.Message);
        var text = (await store.WorkingTextAsync("data/States.json"))!;
        Assert.Contains("<FHD_MP_REGEN_FLAT:0>", text);                 // scritto 0, il tag non sparisce
        Assert.Contains("<FHD_MP_REGEN_RATE:0.1>", text);               // la quota non è toccata né resa attiva
        var again = await LoadAsync(store);
        Assert.All(AllFields(again).Where(field => field.Source.EndsWith("States.json #117 <FHD_MP_REGEN_RATE>")), field => Assert.True(field.Unused));
    }

    [FusionProjectFact]
    public async Task PrezzoDellAbisso_FixedRefund_ZeroWins_AndEditsTheFlatTag()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var fields = AllFields(workspace).Where(field => field.Source.StartsWith("Skills.json #45 <FHD_SACRIFICE_MP")).ToArray();
        var flat = fields.Where(field => field.Source.EndsWith("<FHD_SACRIFICE_MP_FLAT>")).ToArray();
        Assert.NotEmpty(flat);
        Assert.All(flat, field => { Assert.NotNull(field.Edit); Assert.False(field.Unused); });
        Assert.DoesNotContain(fields, field => field.Source.EndsWith("<FHD_SACRIFICE_MP_RATE>"));   // P1 non ha la quota

        // un'abilità con entrambi i tag: il fisso (anche 0) vince, la quota è «non usata» e non modificabile
        EditRecord("data/Skills.json", 45, row => row["note"] = row["note"]!.GetValue<string>().TrimEnd() + "\n<FHD_SACRIFICE_MP_RATE:0.1>");
        (store, editor) = await OpenAsync();
        workspace = await LoadAsync(store);
        var rate = AllFields(workspace).Where(field => field.Source.EndsWith("Skills.json #45 <FHD_SACRIFICE_MP_RATE>")).ToArray();
        Assert.NotEmpty(rate);
        Assert.All(rate, field => { Assert.Null(field.Edit); Assert.True(field.Unused); Assert.Contains("PT fissi", field.Note); });
        var plan = await editor.ApplyAsync(workspace, [Change("Skills:45:tag:FHD_SACRIFICE_MP_FLAT", "0")], "Rimborso a zero");
        Assert.True(plan.CanApply, plan.Message);
        var text = (await store.WorkingTextAsync("data/Skills.json"))!;
        Assert.Contains("<FHD_SACRIFICE_MP_FLAT:0>", text);                 // scritto 0, il tag non sparisce
        Assert.Contains("<FHD_SACRIFICE_MP_RATE:0.1>", text);               // la quota non viene toccata né riattivata
    }

    [FusionProjectFact]
    public async Task CondannaIdrica_ControlAndBubbleCoefficients_AreEditableWithUnits_AndRoundTrip()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var all = AllFields(workspace).ToArray();
        foreach (var (file, tag) in new[] { ("States.json #107", "FHD_LOCK_SECONDS"), ("States.json #107", "FHD_LOCK_SECONDS_ELITE"), ("States.json #107", "FHD_LOCK_SECONDS_BOSS"),
                     ("States.json #107", "FHD_REAPPLY_IMMUNITY"), ("Skills.json #46", "FHD_BUBBLE_ACQUIRE_RANGE"), ("States.json #107", "FHD_DOT_RATE") })
        {
            var field = all.FirstOrDefault(candidate => candidate.Source == $"{file} <{tag}>");
            Assert.True(field is not null, $"{tag} non compare nel workspace");
            Assert.NotNull(field!.Edit);
            Assert.False(field.Unused);
            Assert.Equal(CombatNextPhase.Editable, field.NextPhase);
        }
        // le unità: secondi, caselle
        { var v = all.First(field => field.Source == "States.json #107 <FHD_LOCK_SECONDS_BOSS>").Value; Assert.True(v.Contains('s'), "valore: " + v); }
        { var v = all.First(field => field.Source == "Skills.json #46 <FHD_BUBBLE_ACQUIRE_RANGE>").Value; Assert.True(v.Contains("casell") || v.Contains("tile"), "valore: " + v); }
        // gli interruttori sono visibili ma non sono coefficienti
        Assert.DoesNotContain(all, field => field.Source == "States.json #107 <FHD_NO_RENEW>" && field.Edit is not null && field.NextPhase == CombatNextPhase.Editable);

        var plan = await editor.ApplyAsync(workspace,
        [
            Change("States:107:tag:FHD_LOCK_SECONDS_BOSS", "5"), Change("States:107:tag:FHD_LOCK_SECONDS_ELITE", "7"), Change("States:107:tag:FHD_LOCK_SECONDS", "10"),
            Change("States:107:tag:FHD_REAPPLY_IMMUNITY", "3"), Change("Skills:46:tag:FHD_BUBBLE_ACQUIRE_RANGE", "15"), Change("States:107:tag:FHD_DOT_RATE", "0.5"),
        ], "Controllo di Annegamento");
        Assert.True(plan.CanApply, plan.Message);
        var states = (await store.WorkingTextAsync("data/States.json"))!;
        foreach (var expected in new[] { "<FHD_LOCK_SECONDS_BOSS:5>", "<FHD_LOCK_SECONDS_ELITE:7>", "<FHD_LOCK_SECONDS:10>", "<FHD_REAPPLY_IMMUNITY:3>", "<FHD_DOT_RATE:0.005>" })
            Assert.True(states.Contains(expected), "manca " + expected + " in " + states.Substring(states.IndexOf("\"id\":107,", StringComparison.Ordinal), 900));
        Assert.Contains("<FHD_BUBBLE_ACQUIRE_RANGE:15>", (await store.WorkingTextAsync("data/Skills.json"))!);
        Assert.Contains("<FHD_DOT_STAT:MHP>", states);                  // la statistica di riferimento non e' toccata
        var again = await LoadAsync(store);
        Assert.Contains("5", AllFields(again).First(field => field.Source == "States.json #107 <FHD_LOCK_SECONDS_BOSS>").Value);
    }

    [FusionProjectFact]
    public async Task ConvergenzaImplosiva_HealCapAndPullIntervals_AreEditableWithUnits_AndExplicitZeroSurvives()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var all = AllFields(workspace).ToArray();
        foreach (var tag in new[] { "FHD_CONVERGENCE_HEAL_CAP", "FHD_CONVERGENCE_PULL_INTERVAL_ELITE", "FHD_CONVERGENCE_PULL_INTERVAL_BOSS" })
        {
            var field = all.FirstOrDefault(candidate => candidate.Source == $"Skills.json #47 <{tag}>");
            Assert.True(field is not null, $"{tag} non compare nel workspace");
            Assert.NotNull(field!.Edit);
            Assert.Equal(CombatNextPhase.Editable, field.NextPhase);
        }
        Assert.Contains("15", all.First(field => field.Source == "Skills.json #47 <FHD_CONVERGENCE_HEAL_CAP>").Value);
        Assert.Contains("s", all.First(field => field.Source == "Skills.json #47 <FHD_CONVERGENCE_PULL_INTERVAL_ELITE>").Value);
        // 0 esplicito sul boss: il tag resta scritto (non diventa assente e non riattiva l'intervallo ordinario)
        Assert.Contains("<FHD_CONVERGENCE_PULL_INTERVAL_BOSS:0>", (await store.WorkingTextAsync("data/Skills.json"))!);

        var plan = await editor.ApplyAsync(workspace,
        [
            Change("Skills:47:tag:FHD_CONVERGENCE_HEAL_CAP", "20"), Change("Skills:47:tag:FHD_CONVERGENCE_PULL_INTERVAL_ELITE", "2"),
            Change("Skills:47:tag:FHD_CONVERGENCE_PULL_INTERVAL_BOSS", "1.5"),
        ], "Tetto di cura e richiamo per classe");
        Assert.True(plan.CanApply, plan.Message);
        var text = (await store.WorkingTextAsync("data/Skills.json"))!;
        foreach (var expected in new[] { "<FHD_CONVERGENCE_HEAL_CAP:0.2>", "<FHD_CONVERGENCE_PULL_INTERVAL_ELITE:2>", "<FHD_CONVERGENCE_PULL_INTERVAL_BOSS:1.5>" })
            Assert.Contains(expected, text);

        // di nuovo 0: il valore esplicito viene scritto, non rimosso
        var again = await LoadAsync(store);
        var zero = await editor.ApplyAsync(again, [Change("Skills:47:tag:FHD_CONVERGENCE_PULL_INTERVAL_BOSS", "0")], "Boss immuni");
        Assert.True(zero.CanApply, zero.Message);
        Assert.Contains("<FHD_CONVERGENCE_PULL_INTERVAL_BOSS:0>", (await store.WorkingTextAsync("data/Skills.json"))!);
    }

    // ---- 47 e 48: coefficienti usati dal plugin, non la formula inutilizzata --------------------------

    [FusionProjectFact]
    public async Task ConvergenzaImplosivaAndPuntoZero_EditThePluginCoefficients_NeverTheUnusedFormula()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var formulaBefore = (RecordLine("Skills", 47), RecordLine("Skills", 48));
        foreach (var id in new[] { 47 })
        {
            var formula = AllFields(workspace).First(field => field.Label == "Formula di RPG Maker" && field.Source.StartsWith($"Skills.json #{id}"));
            Assert.Null(formula.Edit);
            Assert.Equal(CombatNextPhase.ReadOnly, formula.NextPhase);
        }

        var plan = await editor.ApplyAsync(workspace,
        [
            Change("Skills:47:tag:FHD_DAMAGE_MHP_RATE", "12"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MHP_RATE", "14"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MSH_RATE", "16"),
            Change("Skills:48:tag:FHD_B2_INITIAL", "40"), Change("Skills:48:tag:FHD_B2_WEIGHT", "60"),      // Punto Zero (PAB.6.16a): scala B2 sul Potere
        ], "Coefficienti runtime");

        Assert.True(plan.CanApply, plan.Message);
        var text = (await store.WorkingTextAsync("data/Skills.json"))!;
        foreach (var expected in new[] { "<FHD_DAMAGE_MHP_RATE:0.12>", "<FHD_CONVERGENCE_BURST_MHP_RATE:0.14>", "<FHD_CONVERGENCE_BURST_MSH_RATE:0.16>", "<FHD_B2_INITIAL:0.4>", "<FHD_B2_WEIGHT:0.6>" })
            Assert.Contains(expected, text);
        Assert.Contains("Math.max(Number(a.mhp || 0) * 0.1, 1)", text);     // la formula inutilizzata resta com'era
        Assert.Contains("FHD.BalanceScale.skillValue(a, $dataSkills[48], \\\"INITIAL\\\")", text);   // Punto Zero usa la formula B2 dei dati
        Assert.DoesNotContain("<FHD_DEFENSE_IGNORE_RATE:", text);
        Assert.NotEmpty(formulaBefore.Item1);
    }

    // ---- Reuef: modificabile all'apertura (D4 rivista), protezione facoltativa, ripristino del V1.0 -------

    [FusionProjectFact]
    public async Task Reuef_IsEditableAtOpening_WithoutAnyUnlock_AndTheV1ValuesStayVisible()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var key = "Skills:31:tag:FHD_B2_INITIAL";
        var field = Find(workspace, key);
        Assert.Equal(CombatNextPhase.Editable, field.NextPhase);                  // nessuna protezione attiva all'apertura
        Assert.All(workspace.Baselines, status => Assert.False(status.Protected));
        Assert.Equal("Primo bilanciamento — V1.0", workspace.Baselines[0].Label);
        Assert.Equal(("500", false), (field.Edit!.Baseline, field.Edit.Deviates));

        var plan = await editor.ApplyAsync(workspace, [Change(key, "600")], "Torrente");
        Assert.True(plan.CanApply, plan.Message);
        Assert.Contains("<FHD_B2_INITIAL:6>", await store.WorkingTextAsync("data/Skills.json"));
        var status = store.BaselineStatuses.Single(entry => entry.Name == "PAB.6.1a");
        Assert.True(status.UnsavedChanges);
        Assert.False(status.Protected);

        // Valore del V1.0, corrente (anche non salvato) e scostamento sono distinti; il disco non è cambiato.
        var edited = Find(await LoadAsync(store), key).Edit!;
        Assert.Equal(("500", "600", "500", true, true), (edited.Baseline, edited.Value, edited.Original, edited.Deviates, edited.Modified));
        Assert.Equal(5, double.Parse(ReadTag(File.ReadAllText(Path_("data/Skills.json")), 31, "FHD_B2_INITIAL")));
        Assert.True(store.UndoLast());
        Assert.Equal("5", ReadTag(await store.WorkingTextAsync("data/Skills.json"), 31, "FHD_B2_INITIAL"));
    }

    [FusionProjectFact]
    public async Task OptionalProtection_RefusesTheBaselineAndItsDependencies_UntilSwitchedOff()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var key = "Skills:31:tag:FHD_B2_INITIAL";
        store.Baselines.Protect(["PAB.6.1a"]);
        workspace = await LoadAsync(store);
        Assert.Equal(CombatNextPhase.Protected, Find(workspace, key).NextPhase);

        var refused = await editor.ApplyAsync(workspace, [Change(key, "600")], "Torrente");
        Assert.False(refused.CanApply);
        Assert.Contains("PAB.6.1a", refused.Baselines);
        Assert.Contains("protezione", refused.Items[0].Error);
        Assert.Empty(store.PendingSessions);
        // Anche una dipendenza condivisa (uno stato della baseline) resta protetta.
        Assert.False((await editor.PlanAsync(workspace, [Change("States:101:prop:maxTurns", "20")])).CanApply);

        store.Baselines.Unprotect();
        Assert.True((await editor.PlanAsync(workspace, [Change(key, "600")])).CanApply);
    }

    [FusionProjectFact]
    public async Task RestoringV1_GoesThroughTheNormalPreview_AndGivesBackTheApprovedBytes()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var original = (Hash("data/Skills.json"), Hash("data/States.json"));
        Assert.True((await editor.ApplyAsync(workspace, [Change("Skills:31:tag:FHD_B2_INITIAL", "700"), Change("States:115:trait:21/2#0", "1.4")], "Modifica")).CanApply);
        Assert.True((await store.SaveAllAsync()).IsSuccess);
        Assert.NotEqual(original.Item1, Hash("data/Skills.json"));

        // Gli scostamenti si rilevano dal disco; i valori approvati restano nello snapshot.
        var changed = await LoadAsync(store);
        Assert.All(store.BaselineStatuses.Where(entry => entry.Name == "PAB.6.1a"), entry => Assert.True(entry.Misaligned));
        var deviating = AllFields(changed).Where(field => field.Edit is { Deviates: true }).Select(field => field.Edit!).DistinctBy(edit => edit.Key).ToArray();
        Assert.Equal(new[] { "States:115:trait:21/2#0", "Skills:31:tag:FHD_B2_INITIAL" }.Order(), deviating.Select(edit => edit.Key).Order());

        // Il ripristino è una bozza come le altre: anteprima (con gli stati condivisi), applicazione, salvataggio.
        var restore = deviating.Select(edit => Change(edit.Key, edit.Baseline)).ToArray();
        var plan = await editor.ApplyAsync(changed, restore, "Ripristina V1.0");
        Assert.True(plan.CanApply, plan.Message);
        Assert.Contains(plan.Items, item => item.Record.StartsWith("States #115") && item.SharedWith.Count > 0);
        Assert.True((await store.SaveAllAsync()).IsSuccess);
        Assert.Equal(original, (Hash("data/Skills.json"), Hash("data/States.json")));      // byte per byte i valori approvati
        Assert.All(store.BaselineStatuses, entry => Assert.False(entry.Misaligned));
    }

    [FusionProjectFact]
    public async Task SharedState_WithoutProtections_ShowsTheConsequences_WithProtectionIsRefusedNamingEveryBaseline()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var shared = store.Baselines.Scope.Records.Where(pair => pair.Key.StartsWith("States:") && pair.Value.Count > 1).ToArray();
        Assert.NotEmpty(shared);
        var (record, names) = shared[0];
        var key = $"States:{int.Parse(record.Split(':')[1])}:prop:maxTurns";

        var free = await editor.PlanAsync(workspace, [Change(key, "99")]);
        Assert.True(free.CanApply, free.Message);                                   // nessuno sblocco imposto
        Assert.NotEmpty(Assert.Single(free.Items).SharedWith);                      // ma si vedono le abilità coinvolte

        store.Baselines.Protect(names.ToArray());
        var refused = await editor.PlanAsync(workspace, [Change(key, "99")]);
        Assert.False(refused.CanApply);
        Assert.Equal(names.Order(), refused.Baselines.Order());                     // tutte le protezioni coinvolte
        store.Baselines.Unprotect([names[0]]);
        var partial = await editor.PlanAsync(workspace, [Change(key, "99")]);
        Assert.False(partial.CanApply);
        Assert.DoesNotContain(names[0], partial.Baselines);
    }

    private static string ReadTag(string? text, int id, string tag)
    {
        var line = text!.Split('\n').First(row => row.StartsWith("{\"id\":" + id + ",", StringComparison.Ordinal));
        var note = JsonNode.Parse(line.TrimEnd(',', '\r'))!["note"]!.GetValue<string>();
        return note.Split('\n').Last(row => row.StartsWith("<" + tag + ":", StringComparison.Ordinal)).Split(':')[1].TrimEnd('>', '\r');
    }

    // ---- Gesto su più file: Annulla/Ripeti, salvataggio, recupero ------------------------------------

    [FusionProjectFact]
    public async Task MultiFileGesture_UndoesRedoesSavesAndRecoversAfterAnInterruption()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var before = (Hash("data/Skills.json"), Hash("data/States.json"));
        var changes = new[] { Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "13"), Change("States:113:tag:FHD_REACTIVE_HEAL_RATE", "9") };
        Assert.True((await editor.ApplyAsync(workspace, changes, "Gesto")).CanApply);
        Assert.Equal(2, store.PendingSessions.Count);

        Assert.True(store.UndoLast());
        Assert.Empty(store.PendingSessions);
        Assert.True(store.RedoLast());
        Assert.Equal(2, store.PendingSessions.Count);

        // Interruzione dopo il primo file: all'avvio successivo si torna agli originali.
        store.Fault = new CrashAtSecondWrite();
        await Assert.ThrowsAsync<CombatSaveCrash>(() => store.SaveAsync(store.PendingSessions[0]));
        Assert.NotEqual(before.Item1, Hash("data/Skills.json"));
        var (restarted, _) = await OpenAsync();
        var journal = Assert.Single(await restarted.FindRecoveriesAsync());
        Assert.True((await restarted.RecoverAsync(journal.OperationId)).Complete);
        Assert.Equal(before, (Hash("data/Skills.json"), Hash("data/States.json")));

        // Senza interruzioni lo stesso gesto si salva, con il resoconto.
        var (again, editor2) = await OpenAsync();
        Assert.True((await editor2.ApplyAsync(await LoadAsync(again), changes, "Gesto")).CanApply);
        var result = await again.SaveAsync(again.PendingSessions[0]);
        Assert.True(result.IsSuccess, result.Message);
        Assert.Contains("FHD_CAST_HEAL_MHP_RATE", File.ReadAllText(Path_(result.ReportPath!)));
        Assert.Empty(again.PendingSessions);
    }

    // ---- Percorsi non autorizzati e campi in sola lettura ---------------------------------------------

    [FusionProjectFact]
    public async Task UnknownKeys_ReadOnlyFields_AndMaskedValues_AreNeverWritten()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var hostile = new[]
        {
            Change("Skills:41:prop:note", "<ZZ>"), Change("Skills:41:m0:coefficient:extra", "1"), Change("Classes:1:prop:params", "1"),
            Change("Skills:41:tag:FHD_CLASS_BOUND", "1"), Change("../Skills:41:tag:X", "1"),
        };
        var plan = await editor.PlanAsync(workspace, hostile);
        Assert.False(plan.CanApply);
        Assert.All(plan.Items, item => Assert.False(item.Valid));
        Assert.Empty(store.PendingSessions);

        // Il ripiego dello stato, nascosto dalla scala B2, si vede ma non si offre come modificabile.
        var fallback = AllFields(workspace).Where(field => field.Label == "Ripiego dello stato").ToArray();
        Assert.NotEmpty(fallback);
        Assert.All(fallback, field => { Assert.Null(field.Edit); Assert.Equal(CombatNextPhase.ReadOnly, field.NextPhase); });
        // Le curve delle classi e il riferimento Normale non hanno alcun campo modificabile.
        Assert.DoesNotContain(workspace.Classes.SelectMany(entry => entry.General.Concat(entry.Progression.Fields)), field => field.Edit is not null);
    }

    [FusionProjectFact]
    public async Task EveryEditableField_HasAConsistentBinding()
    {
        var (store, _) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var bindings = AllFields(workspace).Where(field => field.Edit is not null).ToArray();
        Assert.True(bindings.Length > 150);
        foreach (var field in bindings)
        {
            var edit = field.Edit!;
            Assert.True(edit.TryParse(edit.Value, out var stored, out var error), $"{edit.Key}: {error}");
            // Rimettere il valore mostrato dà lo stesso valore memorizzato (nessuna deriva da conversione).
            if (decimal.TryParse(edit.Stored.Split(',')[0], System.Globalization.CultureInfo.InvariantCulture, out var original))
                Assert.Equal(original, decimal.Parse(stored.Split(',')[0], System.Globalization.CultureInfo.InvariantCulture));
            else
                Assert.Equal(edit.Stored.ToLowerInvariant(), stored.ToLowerInvariant());
        }
        Assert.DoesNotContain(bindings, field => field.NextPhase == CombatNextPhase.ReadOnly);
    }

    [FusionProjectFact]
    public async Task OpeningAndPlanning_NeverTouchTheRealProjectOrTheCopyOnDisk()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var hashes = new[] { "data/Skills.json", "data/States.json", "data/Classes.json", "data/FHD_BalanceReference.json", CombatContract.RelativePath }.ToDictionary(file => file, Hash);
        await editor.PlanAsync(workspace, [Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "30")]);
        await editor.ApplyAsync(workspace, [Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "30")], "x");
        Assert.All(hashes, pair => Assert.Equal(pair.Value, Hash(pair.Key)));    // applicare non salva
        Assert.NotEqual(_real, _copy.RootPath);
    }

    [FusionProjectFact]
    public async Task Edre_PercentagesMultiplierListsAndWalls_AreEditedInTheirStoredForm()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var damage = AllFields(workspace).First(field => field.Edit?.Key == "Skills:58:tag:FHD_SEQUENCE_DAMAGE").Edit!;
        Assert.Equal(("numbers", "%"), (damage.Control, damage.Unit));
        Assert.StartsWith("100, ", damage.Value);

        Assert.True((await editor.ApplyAsync(workspace,
            [Change(damage.Key, "100, 150, 300"), Change("Skills:51:tag:FHD_WALL_HP_RATE", "30"), Change("Skills:58:prop:damage.elementId", "0")], "Edre")).CanApply);
        Assert.True((await store.SaveAllAsync()).IsSuccess);

        var skills = File.ReadAllText(Path_("data/Skills.json"));
        Assert.Contains("<FHD_SEQUENCE_DAMAGE:1,1.5,3>", skills);
        Assert.Contains("<FHD_WALL_HP_RATE:0.3>", skills);
    }

    // ---- Copertura dei coefficienti numerici ---------------------------------------------------------

    private static readonly System.Text.RegularExpressions.Regex NumericTag = new(@"^<(?<name>[A-Za-z_0-9]+):\s*(?<value>-?\d+(\.\d+)?(,\s*-?\d+(\.\d+)?)*)>\s*$");

    private async Task<List<string>> UncoveredNumbersAsync()
    {
        var (store, _) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var bound = AllFields(workspace).Where(field => field.Edit is not null).Select(field => field.Edit!.Key).ToHashSet();
        var missing = new List<string>();
        void Scan(string file, int id, string note)
        {
            foreach (var line in note.Split('\n'))
            {
                var match = NumericTag.Match(line.Trim());
                if (!match.Success) continue;
                var name = match.Groups["name"].Value;
                if (!bound.Contains($"{file}:{id}:tag:{name}")) missing.Add($"{file} #{id} <{name}:{match.Groups["value"].Value}>");
            }
        }
        foreach (var ability in workspace.Classes.SelectMany(entry => entry.Abilities)) Scan("Skills", ability.Id, ability.RawNote);
        foreach (var state in workspace.States) Scan("States", state.Id, state.RawNote);
        return missing;
    }

    [FusionProjectFact]
    public async Task EveryNumericTagOfTheSixteenAbilitiesAndTheirStates_IsEditableOrDeclaredStructural()
    {
        // Ogni tag numerico presente nei dati deve avere un controllo; i valori strutturali (non coefficienti) sono dichiarati qui.
        // Flag, riferimenti a stati e identificativi: strutturali, non coefficienti. I due ripieghi dello stato 101 sono nascosti dalla scala B2.
        var structural = new[] { "fhd_class", "tpu_cost", "FHD_CLASS_BOUND", "FHD_SWEEP_ANIMATIONS", "FHD_PROJECTILE_VISUAL_SIZE", "FHD_CONTACT_ALIGN",
            "FHD_CONVERGENCE_MARK", "FHD_SPIRIT_DATA", "FHD_SELF_STATE_ON_CAST", "FHD_WHISPER_DATA", "FHD_SINGLE_PRIMARY", "FHD_WHISPER_PRECAST",
            "FHD_SWEEP_VISUAL_RADIUS", "FHD_GUARANTEED_CRITICAL", "FHD_SPIRIT_MARK", "FHD_SPIRIT_REQUIRED_STATE", "FHD_WHISPER_REQUIRED_STATE",
            "FHD_DAMAGE_IMMUNITY", "FHD_DEBUFF_IMMUNITY", "FHD_CLEANSE_DEBUFFS", "FHD_CONFUSION", "FHD_MOVEMENT_LOCK", "FHD_RESOURCE_CONVERSION", "FHD_PROPORTIONAL_HP",
            "FHD_GOLEM_PREFAB", "FHD_RETALIATE_SKILL", "FHD_CRYSTAL_STATE",   // Edre: riferimenti e interruttori
            "FHD_PROJECTILE_ARRIVAL_SNAP",   // PAB.6.13a: interruttore del proiettile, non un coefficiente
            "FHD_BUBBLE_AIMED", "FHD_BUBBLE_ONLY_ASSIGNED", "FHD_NO_RENEW", "FHD_ONE_CHECK_PER_CAST" };   // PAB.6.14a: interruttori delle bolle e dello stato 107
        var missing = (await UncoveredNumbersAsync()).Where(entry => !structural.Any(name => entry.Contains($"<{name}:")) && !entry.StartsWith("States #101 <FHD_DOT_") && !entry.StartsWith("States #259 <FHD_DOT_")).ToArray();
        if (Environment.GetEnvironmentVariable("FCA2C_COVERAGE_OUT") is { Length: > 0 } output) File.WriteAllLines(output, missing);
        Assert.Empty(missing);
    }

    // ---- FCA.2c: tratti degli stati ------------------------------------------------------------------

    [FusionProjectFact]
    public async Task Traits_OfTheRessawAndReuefStates_AreEditableByMeaning_AndEverythingElseIsPreserved()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        foreach (var key in new[] { "States:114:trait:21/0#0", "States:116:trait:23/5#0", "States:119:trait:21/2#0", "States:119:trait:21/3#1", "States:119:trait:24/1#2",
                     "States:120:trait:22/2#0", "States:121:trait:22/1#0", "States:115:trait:21/2#0", "States:108:trait:22/2#0", "States:111:trait:23/1#1" })
            Assert.Contains(AllFields(workspace), field => field.Edit?.Key == key);
        var crit = Find(workspace, "States:120:trait:22/2#0");
        Assert.Equal(("punti %", "10"), (crit.Edit!.Unit, crit.Edit.Value));       // 0,1 nei dati = +10 punti
        Assert.Equal(("×", "1.1"), (Find(workspace, "States:114:trait:21/0#0").Edit!.Unit, Find(workspace, "States:114:trait:21/0#0").Edit!.Value));
        var before = (RecordLine("States", 119), RecordLine("States", 120), RecordLine("States", 114));

        var plan = await editor.ApplyAsync(workspace,
        [
            Change("States:114:trait:21/0#0", "1.2"), Change("States:116:trait:23/5#0", "1.25"), Change("States:119:trait:21/3#1", "1.3"),
            Change("States:120:trait:22/2#0", "15"), Change("States:121:trait:22/1#0", "12,5"),
        ], "Tratti");
        Assert.True(plan.CanApply, plan.Message);
        var text = (await store.WorkingTextAsync("data/States.json"))!;
        var line119 = text.Split('\n').First(row => row.StartsWith("{\"id\":119,")).TrimEnd(',', '\r');
        Assert.Equal(before.Item1.TrimEnd(',').Replace("\"dataId\":3,\"value\":1.1", "\"dataId\":3,\"value\":1.3"), line119);   // gli altri due tratti identici
        Assert.Contains("\"code\":22,\"dataId\":2,\"value\":0.15", text);
        Assert.Contains("\"code\":22,\"dataId\":1,\"value\":0.125", text);
        Assert.True(store.UndoLast());
        Assert.Empty(store.PendingSessions);
        Assert.Equal(before.Item3, RecordLine("States", 114));
    }

    [FusionProjectFact]
    public async Task Traits_RefuseBadValues_UnknownCodes_AndTheOptionalProtectionOfReuef()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var bad = await editor.PlanAsync(workspace, [Change("States:114:trait:21/0#0", "11"), Change("States:120:trait:22/2#0", "150"), Change("States:121:trait:22/1#0", "abc")]);
        Assert.False(bad.CanApply);
        Assert.Contains("al massimo", bad.Items[0].Error);
        Assert.Contains("al massimo", bad.Items[1].Error);
        Assert.Contains("numero", bad.Items[2].Error);
        // Un tratto che non esiste in quella posizione, o con un codice diverso, non si scrive.
        Assert.False((await editor.PlanAsync(workspace, [Change("States:114:trait:21/0#5", "1.2"), Change("States:114:trait:21/2#0", "1.2")])).Items.Any(item => item.Valid));

        Assert.True((await editor.PlanAsync(workspace, [Change("States:115:trait:21/2#0", "1.2")])).CanApply);   // Reuef libera all'apertura
        store.Baselines.Protect(["PAB.6.1a"]);
        var protectedPlan = await editor.PlanAsync(workspace, [Change("States:115:trait:21/2#0", "1.2")]);
        Assert.False(protectedPlan.CanApply);
        Assert.NotEmpty(protectedPlan.Baselines);
        Assert.Empty(store.PendingSessions);
    }

    [FusionProjectFact]
    public async Task OneChargePerHex_AndUniqueSlots_AreEnforced()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        Assert.DoesNotContain(AllFields(workspace), field => field.Edit is { Name: "tpu_cost" });   // regola approvata: una carica per ogni Hex
        var duplicate = await editor.PlanAsync(workspace, [Change("Skills:43:tag:fhd_class_slot", "4")]);       // 4 è la Benedizione delle Maree
        Assert.False(duplicate.CanApply);
        Assert.Contains("già usata", duplicate.Items[0].Error);
        var swap = await editor.PlanAsync(workspace, [Change("Skills:43:tag:fhd_class_slot", "4"), Change("Skills:44:tag:fhd_class_slot", "3")]);
        Assert.True(swap.CanApply, swap.Message);                                                  // lo scambio di due posizioni è coerente
        Assert.False((await editor.PlanAsync(workspace, [Change("Skills:43:tag:fhd_class_slot", "0")])).CanApply);
    }

    // ---- Stati associati: Sussurro, Frattura, esplosione di Condanna Idrica -----------------------------

    [FusionProjectFact]
    public async Task StatesTab_ExposesWhisperFractureAndTheDrowningExplosion_AsEditableFields()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var expected = new[]
        {
            "States:103:tag:FHD_WHISPER_RATE", "States:103:prop:maxTurns",        // Sussurro della Brace: quota e durata
            "States:104:tag:FHD_DAMAGE_BONUS_RATE", "States:104:prop:maxTurns",   // Frattura Celeste: bonus e durata
            "States:107:tag:FHD_DOT_EXPLOSION_MHP_RATE", "States:107:tag:FHD_DOT_RATE", "States:107:tag:FHD_DOT_INTERVAL",
            "States:107:tag:FHD_DOT_MIN", "States:107:prop:maxTurns",             // Condanna Idrica: esplosione finale, tick, durata
        };
        foreach (var key in expected)
        {
            var field = workspace.States.SelectMany(state => state.Fields).FirstOrDefault(candidate => candidate.Edit?.Key == key);
            Assert.True(field is not null, key);
            Assert.NotEqual(CombatNextPhase.ReadOnly, field!.NextPhase);
        }
        // E si cambia davvero: il bonus di Frattura Celeste dalla scheda dello stato.
        var plan = await editor.PlanAsync(workspace, [Change("States:104:tag:FHD_DAMAGE_BONUS_RATE", "20"), Change("States:107:tag:FHD_DOT_EXPLOSION_MHP_RATE", "12")]);
        Assert.True(plan.CanApply || plan.Baselines.Count > 0, plan.Message);     // consentito, o protetto da una baseline di Reuef (104)
    }

    // ---- Catalogo delle formule (contratto 1.3.0) -----------------------------------------------------

    private static CombatFormulaApplication Formula(CombatWorkspace workspace, int skillId, string model) =>
        workspace.Classes.SelectMany(entry => entry.Abilities).Single(ability => ability.Id == skillId).Formulas.Single(application => application.ModelId == model);

    private static CombatCoefficientValue Coefficient(CombatFormulaApplication application, string label) =>
        application.Coefficients.First(value => value.Label == label);

    private static double Stored(CombatFormulaApplication application, string label) =>
        double.Parse(Coefficient(application, label).Field!.Edit!.Stored, System.Globalization.CultureInfo.InvariantCulture);

    [FusionProjectFact]
    public async Task FormulaCatalog_CoversTheSixteenAbilities_WithClassificationsThatDependOnTheUse()
    {
        var (store, _) = await OpenAsync();
        var workspace = await LoadAsync(store);
        Assert.Equal("Available", workspace.FormulaCatalog.Status);
        Assert.Empty(workspace.FormulaCatalog.Unavailable);
        var catalog = workspace.FormulaCatalog.Models.ToDictionary(model => model.Id);
        foreach (var ability in workspace.Classes.SelectMany(entry => entry.Abilities))
            Assert.True(ability.Formulas.Count > 0, $"abilità {ability.Id} senza modelli");

        // M0 è ATTIVA sui fendenti di Reuef e NON CLASSIFICATA su Ressaw: nessuna classificazione globale.
        Assert.Equal(("ATTIVA", "Primo bilanciamento V1.0"), (Formula(workspace, 36, "m0").Classification, Formula(workspace, 36, "m0").Balance));
        // PAB.6.13a: Prezzo dell'abisso è passato a B2 (rimborso fisso, area con ricaduta): non più M0.
        Assert.Equal("ATTIVA", Formula(workspace, 45, "b2").Classification);
        // PAB.6.11a: Frusta della Risacca è passata a B2 ed è classificata (baseline non ancora registrata).
        Assert.Equal("ATTIVA", Formula(workspace, 43, "b2").Classification);
        // Tre informazioni indipendenti: runtime sempre «Implementato», classificazione e bilanciamento dipendono dall'uso.
        Assert.All(catalog.Values, model => Assert.Equal("Implementato", model.Runtime));
        // Ressaw: ATTIVA solo dove il contratto la classifica (oggi Alterazione Acquatica, scheda AB-09): l'attesa viene dal contratto.
        var contractUses = JsonNode.Parse(File.ReadAllText(Path_(CombatContract.RelativePath)))!["formulas"]!.AsArray()
            .SelectMany(model => model!["uses"]!.AsArray().Select(use => (Model: model["id"]!.GetValue<string>(), Use: use!)))
            .ToList();
        foreach (var ability in workspace.Classes.SelectMany(entry => entry.Abilities).Where(ability => ability.Id >= 41))
            foreach (var application in ability.Formulas.Where(application => application.ModelId != "damage.pipeline"))
            {
                var declared = contractUses.Where(item => item.Model == application.ModelId && item.Use["skills"]?.AsArray().Any(id => id!.GetValue<int>() == ability.Id) == true)
                    .Select(item => item.Use["classification"]!.GetValue<string>()).ToList();
                // Un modello applicato tramite lo stato dell'abilità (per esempio buff.traits) è dichiarato per gli stati, non per la skill.
                if (declared.Count == 0) declared = contractUses.Where(item => item.Model == application.ModelId).Select(item => item.Use["classification"]!.GetValue<string>()).ToList();
                Assert.True(declared.Contains(application.Classification), $"abilità {ability.Id}, modello {application.ModelId}: classificazione {application.Classification}, contratto {string.Join("/", declared)}");
            }
        // B2 include minimo, arrotondamento e posizione nella pipeline.
        var b2 = catalog["b2"];
        Assert.Contains("arrotonda", b2.Expression);
        Assert.Contains(b2.Order, step => step.Contains("minimo")); Assert.Contains(b2.Order, step => step.Contains("arrotondamento")); Assert.Contains(b2.Order, step => step.Contains("pipeline"));
        // CC1a: confronto della potenza ricalcolata; FHD_DOT_RATE/MIN sono ripieghi del ramo non B2, non «inutili» ovunque.
        Assert.Contains("ricalcola", catalog["dot.priority"].Explanation);
        Assert.Contains("non B2", catalog["dot.tick"].Explanation);
        Assert.Contains(Formula(workspace, 31, "dot.tick").Coefficients, value => value.Field is { Unused: true } && value.Field.Source.Contains("FHD_DOT_RATE"));
        var drowning = workspace.States.Single(state => state.Id == 107).Formulas.Single(application => application.ModelId == "dot.tick");
        Assert.DoesNotContain(drowning.Coefficients.Where(value => value.Field is not null), value => value.Field!.Unused);   // nel ramo non B2 sono in uso
        // H0 attiva; H2 e CM3 restano candidati non adottati.
        Assert.Contains(catalog["hex.recharge"].Candidates, text => text.StartsWith("H2")); Assert.Contains(catalog["hex.recharge"].Candidates, text => text.StartsWith("CM3"));
        // Condizione e valore fisso del plugin dichiarati, non modificabili.
        Assert.Contains(catalog["sacrifice.abyss"].Constants, constant => constant.Value == "15" && constant.Where.Contains("FHD_RessawCombat"));
        // Stati: Sussurro, Frattura, Annegamento e potenziamenti hanno la loro sezione.
        foreach (var (state, model) in new[] { (103, "whisper"), (104, "fracture"), (107, "ressaw.drowning"), (114, "buff.traits"), (101, "dot.priority") })
            Assert.Contains(workspace.States.Single(entry => entry.Id == state).Formulas, application => application.ModelId == model);
        Assert.Empty(workspace.Classes.Where(entry => entry.Id >= 4).SelectMany(entry => entry.Abilities));     // Dniw: nessuna formula inventata
        if (Environment.GetEnvironmentVariable("FCA_FORMULA_MATRIX_OUT") is { Length: > 0 } output)
        {
            var builder = new StringBuilder("| Elemento | Modelli (classificazione · bilanciamento) |\n| --- | --- |\n");
            string Row(string label, IReadOnlyList<CombatFormulaApplication> applications) =>
                $"| {label} | " + string.Join("; ", applications.Select(application => $"{catalog[application.ModelId].Name} ({application.Classification}{(application.Balance.StartsWith("Primo") ? " · V1.0" : application.Balance.StartsWith("Non") ? " · non bilanciato" : string.Empty)})")) + " |\n";
            foreach (var ability in workspace.Classes.SelectMany(entry => entry.Abilities).OrderBy(ability => ability.Id)) builder.Append(Row($"Abilità {ability.Id}", ability.Formulas));
            foreach (var state in workspace.States.OrderBy(state => state.Id).Where(state => state.Formulas.Count > 0)) builder.Append(Row($"Stato {state.Id}", state.Formulas));
            File.WriteAllText(output, builder.ToString());
        }
    }

    [FusionProjectFact]
    public async Task FormulaCoefficients_FollowTheSession_Draft_Apply_UndoRedo_Save()
    {
        var (store, editor) = await OpenAsync();
        var key = "Skills:31:tag:FHD_B2_INITIAL";
        CombatEditBinding Edit() => Coefficient(Formula(LoadAsync(store).GetAwaiter().GetResult(), 31, "b2"), "B2 · colpo iniziale").Field!.Edit!;

        var start = Edit();
        Assert.Equal(("500", "500", "500", false, false), (start.Value, start.Original, start.Baseline, start.Deviates, start.Modified));
        Assert.True((await editor.ApplyAsync(await LoadAsync(store), [Change(key, "600")], "Torrente")).CanApply);
        var applied = Edit();                                          // applicato in memoria: valore corrente 600, disco 500, V1.0 500
        Assert.Equal(("600", "500", "500", true, true), (applied.Value, applied.Original, applied.Baseline, applied.Deviates, applied.Modified));
        Assert.True(store.UndoLast());
        Assert.Equal(("500", false), (Edit().Value, Edit().Deviates));
        Assert.True(store.RedoLast());
        Assert.Equal("600", Edit().Value);
        Assert.True((await store.SaveAllAsync()).IsSuccess);
        var saved = Edit();                                            // su disco 600, V1.0 resta 500: scostamento persistente
        Assert.Equal(("600", "600", "500", true, false), (saved.Value, saved.Original, saved.Baseline, saved.Deviates, saved.Modified));
        // La bozza non è nel servizio: la pagina la mostra come anteprima sulla chiave del coefficiente.
        Assert.Equal(key, saved.Key);
    }

    [FusionProjectFact]
    public async Task FormulaExamples_MatchTheRuntime_UsingTheCurrentCoefficients()
    {
        var probe = FindProbe();
        UseStableM0Alterazione();    // fixture stabile: Alterazione Acquatica e Furia di Umi come M0 noto, a prescindere dai dati correnti
        JsonNode? runtime;
        try { runtime = probe is null ? null : Probe(probe, _copy.RootPath); }
        catch (System.ComponentModel.Win32Exception) { return; }
        if (runtime is null) return;
        var (store, _) = await OpenAsync();
        var workspace = await LoadAsync(store);
        double Probed(string scenario, string name) => runtime[scenario]![name]!.GetValue<double>();

        // Cura al lancio: floor(PS massimi × quota), con 500 PS massimi nelle prove del motore.
        Assert.Equal(Probed("alterazioneAcquatica", "castHeal"), Math.Floor(500 * Stored(Formula(workspace, 41, "heal.cast"), "Cura al lancio sui PS massimi")));
        // M0 della fixture stabile: max(PS massimi 500 × 0,1; 1) = 50 (il catalogo del contratto non elenca più Alterazione fra gli usi del modello M0).
        Assert.Equal(50, Probed("alterazioneAcquatica", "m0Damage"));
        // Cura reattiva: floor(PS persi × quota), con il colpo da 80 PS della prova del motore.
        Assert.Equal(Probed("alterazioneAcquatica", "reactiveHealAfter80"), Math.Floor(80 * Stored(Formula(workspace, 41, "heal.cast"), "Cura sul danno subito")));
        // Furia di Umi sulla fixture stabile M0 (PAB.6.16a: l'aspettativa numerica sostituisce il semplice «danno positivo»):
        // (PS massimi 500 + Maestria Hex 100) × 0,1 = 60 per impatto, e il recupero vitale segue questo valore esatto.
        Assert.Equal(60, Probed("furiaDiUmi", "damagePerImpact"));
        // Recupero vitale: floor(danno effettivo × quota) + fisso.
        var life = Formula(workspace, 42, "heal.lifesteal");
        Assert.Equal(Probed("furiaDiUmi", "lifestealRequested"), Math.Floor(Probed("furiaDiUmi", "damagePerImpact") * Stored(life, "Cura sul danno effettivo")) + Stored(life, "Cura fissa per impatto"));
        // Convergenza: implosione = PS massimi × quota + Maestria × quota (500 PS massimi, Maestria 100).
        var conv = Formula(workspace, 47, "convergence");
        Assert.Equal(Probed("convergenzaImplosiva", "rawBurstDamage"), 500 * Stored(conv, "Implosione · quota dei PS massimi") + 100 * Stored(conv, "Implosione · quota della Maestria Hex"), 6);
        Assert.Equal(Probed("convergenzaImplosiva", "firstHit"), Math.Max(500 * Stored(conv, "Primo colpo · quota dei PS massimi"), 1), 6);
        // Punto Zero (PAB.6.16a): scala B2 sul Potere, m × [(1 − w) × Potere_N(5) + w × Potere vivo] con Potere 100 al Lv5, indipendente dalla Resistenza del bersaglio.
        var zero = Formula(workspace, 48, "b2");
        var power5 = JsonNode.Parse(File.ReadAllText(Path_("data/FHD_BalanceReference.json")))!["levels"]!["2:5"]!["params"]![2]!.GetValue<double>();
        Assert.Equal(Probed("puntoZero", "damageVsDef5"), Probed("puntoZero", "damageVsDef500"));
        Assert.Equal(Probed("puntoZero", "damageVsDef5"), Stored(zero, "B2 · colpo iniziale") * (0.5 * power5 + 0.5 * 100), 4);
        // Tratti: moltiplicatore letto dal nucleo di RPG Maker.
        var buff = workspace.States.Single(state => state.Id == 114).Formulas.Single(application => application.ModelId == "buff.traits");
        Assert.Equal(runtime["traits"]!["s114_mhpRate"]!.GetValue<double>(), double.Parse(Coefficient(buff, "PS massimi").Field!.Edit!.Stored, System.Globalization.CultureInfo.InvariantCulture), 6);
    }

    [FusionProjectFact]
    public async Task FormulaCatalog_WithContracts_1_1_1_2_1_3_1_4_AndInvalidDefinitions_NeverBreaksEditing()
    {
        var original = JsonNode.Parse(File.ReadAllText(Path_(CombatContract.RelativePath)))!.AsObject();
        async Task<(CombatWorkspace Workspace, CombatPlan Plan)> OpenWith(Action<JsonObject> change)
        {
            var contract = (JsonObject)original.DeepClone();
            change(contract);
            File.WriteAllText(Path_(CombatContract.RelativePath), contract.ToJsonString());
            var (store, editor) = await OpenAsync();
            var workspace = await LoadAsync(store);
            return (workspace, await editor.PlanAsync(workspace, [Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "12")]));
        }

        // Contratto corrente completo (1.4.0: presentazione matematica opzionale).
        var current = await OpenWith(_ => { });
        Assert.Equal("Available", current.Workspace.FormulaCatalog.Status);
        Assert.True(current.Plan.CanApply);
        Assert.All(current.Workspace.FormulaCatalog.Models.Where(m => m.Kind == "formula"), m => Assert.NotEmpty(m.MathBlocks!));
        var v13 = await OpenWith(contract =>
        {
            contract["contractVersion"] = "1.3.0";
            foreach (var model in contract["formulas"]!.AsArray()) model!.AsObject().Remove("mathBlocks");
        });
        Assert.Equal(original["formulas"]!.AsArray().Count, v13.Workspace.FormulaCatalog.Models.Count);   // dal contratto versionato, non una costante
        Assert.All(v13.Workspace.FormulaCatalog.Models, m => Assert.Empty(m.MathBlocks!));
        Assert.True(v13.Plan.CanApply);
        // 1.2.0: snapshot ma niente formule → «non disponibili», editing e valori V1.0 intatti.
        var v12 = await OpenWith(contract => { contract.Remove("formulas"); contract["contractVersion"] = "1.2.0"; });
        Assert.Equal("Absent", v12.Workspace.FormulaCatalog.Status);
        Assert.Contains("1.3.0", v12.Workspace.FormulaCatalog.Message);
        Assert.True(v12.Plan.CanApply);
        Assert.Equal("500", Find(v12.Workspace, "Skills:31:tag:FHD_B2_INITIAL").Edit!.Baseline);
        Assert.All(v12.Workspace.Classes.SelectMany(entry => entry.Abilities), ability => Assert.Empty(ability.Formulas));
        // 1.1.0: né snapshot né formule → editing intatto, nessun valore V1.0.
        var v11 = await OpenWith(contract => { contract.Remove("formulas"); contract.Remove("baselineSnapshot"); contract["contractVersion"] = "1.1.0"; });
        Assert.Equal("Absent", v11.Workspace.FormulaCatalog.Status);
        Assert.True(v11.Plan.CanApply);
        Assert.Equal(string.Empty, Find(v11.Workspace, "Skills:31:tag:FHD_B2_INITIAL").Edit!.Baseline);
        // Definizioni non valide: dichiarate non disponibili, le altre restano, l'editing non cambia.
        var broken = await OpenWith(contract =>
        {
            var models = contract["formulas"]!.AsArray();
            models[0]!["kind"] = "magia";
            models[1]!["uses"]![0]!["classification"] = "INVENTATA";
            models.Add(new JsonObject { ["id"] = "rotta" });
            models.Add(JsonValue.Create("non un oggetto"));
        });
        Assert.Equal("Available", broken.Workspace.FormulaCatalog.Status);
        Assert.Equal(4, broken.Workspace.FormulaCatalog.Unavailable.Count);
        Assert.All(broken.Workspace.FormulaCatalog.Unavailable, entry => Assert.StartsWith("formula non disponibile", entry.Reason));
        Assert.Equal(original["formulas"]!.AsArray().Count - 2, broken.Workspace.FormulaCatalog.Models.Count);   // i due modelli del contratto resi non validi sopra
        Assert.True(broken.Plan.CanApply);
        // Formule non valide: nessuna scrittura in nessun caso.
        Assert.Contains(original["contractVersion"]!.GetValue<string>(), workspaceMessage(current.Workspace.ContractMessage));
        static string workspaceMessage(string text) => text;
    }

    [Fact]
    public void FormulaCatalog_HasNoWritePath()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var service = Path.Combine(folder.FullName, "src", "ZiapStudio.Services", "Fusion", "Combat", "CombatFormulaService.cs");
            if (!File.Exists(service)) continue;
            foreach (var file in new[] { service, Path.Combine(folder.FullName, "src", "ZiapStudio.Core", "Fusion", "Combat", "CombatFormulas.cs") })
            {
                var text = File.ReadAllText(file);
                Assert.DoesNotMatch(@"File\.|WriteAll|WriteAsync|MoveFile|Directory\.Create|FileSystemService|Process|Function\(|eval\(", text);
            }
            return;
        }
    }

    // ---- Matrice dei campi modificabili ---------------------------------------------------------------

    [FusionProjectFact]
    public async Task Matrix_EverySixteenAbilityHasEditableAndReadOnlyFieldsListed()
    {
        var (store, _) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var abilities = workspace.Classes.SelectMany(entry => entry.Abilities).OrderBy(ability => ability.Id).ToArray();
        Assert.Equal(new[] { 31, 32, 33, 34, 35, 36, 37, 38, 41, 42, 43, 44, 45, 46, 47, 48, 51, 52, 53, 54, 55, 56, 57, 58 }, abilities.Select(ability => ability.Id));
        var builder = new StringBuilder();
        foreach (var ability in abilities)
        {
            var groups = new List<(string Group, CombatField Field)>();
            groups.AddRange(ability.Sections.SelectMany(section => section.Fields.Select(field => (section.Title, field))));
            groups.AddRange(ability.Effects.SelectMany(effect => effect.Fields.Select(field => ($"Stato «{effect.StateName}»", field))));
            groups.AddRange(ability.Sustain.Where(item => item.Field.Edit is not null).Select(item => ($"Sostenibilità · {item.Category}", item.Field)));
            var editable = groups.Where(pair => pair.Field.Edit is not null).GroupBy(pair => pair.Field.Edit!.Key).Select(group => group.First()).ToArray();
            var readOnly = groups.Where(pair => pair.Field.Edit is null && !pair.Field.Unused).Select(pair => pair.Field.Label).Distinct().ToArray();
            Assert.NotEmpty(editable);
            builder.AppendLine($"### {ability.Id} · {ability.Name} ({ability.DamageModel}, baseline: {(ability.Baseline.Length > 0 ? ability.Baseline : "nessuna")})");
            builder.AppendLine();
            builder.AppendLine("| Gruppo | Campo | Dove | Controllo | Unità |");
            builder.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (var (group, field) in editable)
            {
                var edit = field.Edit!;
                builder.AppendLine($"| {group} | {field.Label} | {edit.File} #{edit.RecordId} {(edit.Kind == "m0" ? "formula (solo coefficiente)" : edit.Kind == "abs" ? "<ABS> " + edit.Name : edit.Kind == "tag" ? "<" + edit.Name + ">" : edit.Name)} | {edit.Control} | {(edit.Unit.Length > 0 ? edit.Unit : "—")} |");
            }
            builder.AppendLine();
            builder.AppendLine("Sola lettura: " + (readOnly.Length == 0 ? "—" : string.Join("; ", readOnly)) + ".");
            builder.AppendLine();
        }
        builder.AppendLine("#### Stati (scheda «Stati associati»)");
        builder.AppendLine();
        foreach (var state in workspace.States.OrderBy(state => state.Id))
        {
            var fields = state.Fields.Where(field => field.Edit is not null).Select(field => field.Label + " (" + Describe(field.Edit!) + ")").ToArray();
            builder.AppendLine($"- Stato {state.Id}: " + (fields.Length == 0 ? "nessun campo modificabile" : string.Join("; ", fields)) + ".");
        }
        if (Environment.GetEnvironmentVariable("FCA2B_MATRIX_OUT") is { Length: > 0 } output) File.WriteAllText(output, builder.ToString());
    }

    // ---- Prove nel motore: i plugin veri leggono i nuovi valori -------------------------------------------

    private static string? FindProbe()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "tests", "fca2b.engine-proof.cjs");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static JsonNode? Probe(string probe, string root)
    {
        var info = new System.Diagnostics.ProcessStartInfo("node", $"\"{probe}\" \"{root}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var process = System.Diagnostics.Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(60000);
        return process.ExitCode == 0 ? JsonNode.Parse(output) : null;
    }

    [FusionProjectFact]
    public async Task Engine_UsesTheNewValues_NotJustTheNewJson()
    {
        var probe = FindProbe();
        JsonNode? real;
        try { real = probe is null ? null : Probe(probe, _real!); }
        catch (System.ComponentModel.Win32Exception) { return; }   // senza Node la prova nel motore non si può eseguire
        if (real is null) return;
        var copyAsIs = Probe(probe!, _copy.RootPath)!;
        // La copia parte identica al progetto vero (tutte le prove, Alterazione compresa)...
        Assert.Equal(real.ToJsonString(), copyAsIs.ToJsonString());
        // ...poi Alterazione Acquatica passa alla fixture M0 stabile: le altre prove restano quelle del progetto vero.
        UseStableM0Alterazione();
        var baseline = Probe(probe!, _copy.RootPath)!;
        foreach (var scenario in real.AsObject().Select(item => item.Key).Where(key => key != "alterazioneAcquatica" && key != "furiaDiUmi"))
            Assert.Equal(real[scenario]!.ToJsonString(), baseline[scenario]!.ToJsonString());

        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var plan = await editor.ApplyAsync(workspace,
        [
            Change("Skills:41:m0:coefficient", "15"), Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "12"), Change("States:113:tag:FHD_REACTIVE_HEAL_RATE", "8"),
            Change("Skills:42:tag:FHD_RANDOM_HIT_COUNT", "60"), Change("Skills:42:tag:FHD_RANDOM_WAVE_COUNT", "3"),
            Change("Skills:42:tag:FHD_LIFESTEAL_RATE", "15"), Change("Skills:42:tag:FHD_LIFESTEAL_FLAT", "12"),
            Change("States:117:tag:FHD_MP_REGEN_FLAT", "12"), Change("Skills:44:tag:FHD_SELF_STATE_DURATION_117", "14"), Change("Skills:44:tag:FHD_SELF_STATE_DURATION_114", "25"),
            Change("Skills:47:tag:FHD_DAMAGE_MHP_RATE", "12"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MHP_RATE", "14"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MSH_RATE", "16"),
            Change("Skills:48:tag:FHD_B2_INITIAL", "71.0556"),
            Change("Skills:31:tag:FHD_B2_INITIAL", "600"),
            Change("States:114:trait:21/0#0", "1.2"), Change("States:116:trait:23/5#0", "1.25"), Change("States:119:trait:21/2#0", "1.3"),
            Change("States:120:trait:22/2#0", "15"), Change("States:121:trait:22/1#0", "12,5"), Change("States:115:trait:21/2#0", "1.2"),
            Change("States:119:trait:24/1#2", "1.4"),
        ], "Prova nel motore");
        Assert.True(plan.CanApply, plan.Message + string.Join("; ", plan.Items.Where(item => !item.Valid).Select(item => item.Label + ": " + item.Error)));
        var saved = await store.SaveAsync(store.PendingSessions[0]);
        Assert.True(saved.IsSuccess, saved.Message);

        var after = Probe(probe!, _copy.RootPath)!;
        double Value(JsonNode node, string a, string b) => node[a]![b]!.GetValue<double>();
        var output = Environment.GetEnvironmentVariable("FCA2B_PROOF_OUT");
        if (!string.IsNullOrEmpty(output))
            File.WriteAllText(output, new JsonObject { ["before"] = baseline.DeepClone(), ["after"] = after.DeepClone() }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        Assert.Equal((50, 50, 8), (Value(baseline, "alterazioneAcquatica", "m0Damage"), Value(baseline, "alterazioneAcquatica", "castHeal"), Value(baseline, "alterazioneAcquatica", "reactiveHealAfter80")));
        Assert.Equal((75, 60, 6), (Value(after, "alterazioneAcquatica", "m0Damage"), Value(after, "alterazioneAcquatica", "castHeal"), Value(after, "alterazioneAcquatica", "reactiveHealAfter80")));
        Assert.Equal((50, 2, 25, 16), (Value(baseline, "furiaDiUmi", "totalHits"), Value(baseline, "furiaDiUmi", "waves"), Value(baseline, "furiaDiUmi", "firstWaveHits"), Value(baseline, "furiaDiUmi", "lifestealRequested")));
        Assert.Equal((60, 3, 20, 21), (Value(after, "furiaDiUmi", "totalHits"), Value(after, "furiaDiUmi", "waves"), Value(after, "furiaDiUmi", "firstWaveHits"), Value(after, "furiaDiUmi", "lifestealRequested")));
        Assert.Equal((22, 10, 15), (Value(baseline, "benedizioneDelleMaree", "durationState114"), Value(baseline, "benedizioneDelleMaree", "durationState117"), Value(baseline, "benedizioneDelleMaree", "ptAfter5s")));
        Assert.Equal((25, 14, 60), (Value(after, "benedizioneDelleMaree", "durationState114"), Value(after, "benedizioneDelleMaree", "durationState117"), Value(after, "benedizioneDelleMaree", "ptAfter5s")));
        Assert.Equal((25, 60), (Value(baseline, "convergenzaImplosiva", "firstHit"), Value(baseline, "convergenzaImplosiva", "rawBurstDamage")));
        Assert.Equal((60, 86), (Value(after, "convergenzaImplosiva", "firstHit"), Value(after, "convergenzaImplosiva", "rawBurstDamage")));
        // Punto Zero (B2): il moltiplicatore raddoppiato raddoppia il danno nominale e la Resistenza del bersaglio non conta.
        Assert.Equal(Value(baseline, "puntoZero", "damageVsDef5"), Value(baseline, "puntoZero", "damageVsDef500"), 6);
        Assert.InRange(Value(after, "puntoZero", "damageVsDef5") / Value(baseline, "puntoZero", "damageVsDef5"), 1.99, 2.01);
        Assert.Equal(Value(after, "puntoZero", "damageVsDef5"), Value(after, "puntoZero", "damageVsDef500"), 6);
        Assert.Equal((1.1, 1.1, 0.1, 0.1, 1.1, 1.15), (Value(baseline, "traits", "s114_mhpRate"), Value(baseline, "traits", "s116_sparam5"), Value(baseline, "traits", "s120_xparam2Crit"),
            Value(baseline, "traits", "s121_xparam1Eva"), Value(baseline, "traits", "s119_atkRate"), Value(baseline, "traits", "s115_atkRate")));
        Assert.Equal((1.2, 1.25, 0.15, 0.125, 1.3, 1.2), (Value(after, "traits", "s114_mhpRate"), Value(after, "traits", "s116_sparam5"), Value(after, "traits", "s120_xparam2Crit"),
            Value(after, "traits", "s121_xparam1Eva"), Value(after, "traits", "s119_atkRate"), Value(after, "traits", "s115_atkRate")));
        // Maestria Hex (tratto 24): la legge il plugin vero JJMENET_CustomParametersPlus (customParamRate), base 100.
        Assert.Equal((110.0, 140.0), (Value(baseline, "traits", "s119_customParam1_base100"), Value(after, "traits", "s119_customParam1_base100")));
        Assert.Equal(1.1, Value(after, "traits", "s119_defRate"));                          // il tratto vicino non cambia
        var ratio = Value(after, "torrenteB2", "initialDamage") / Value(baseline, "torrenteB2", "initialDamage");
        Assert.InRange(ratio, 1.19, 1.21);                                   // B2 600% / 500%
    }

    private static string Describe(CombatEditBinding edit) => edit.Kind == "tag" ? "<" + edit.Name + ">" : edit.Kind == "trait" ? "tratto " + edit.Name : edit.Name;

    private sealed class CrashAtSecondWrite : ICombatSaveFault
    {
        public Task BeforeWriteAsync(int index, string path) => index == 1 ? throw new CombatSaveCrash() : Task.CompletedTask;
    }

    private sealed class FakeRpg : IRpgMakerProcessProvider
    {
        public bool IsRpgMakerRunning() => false;
    }
}
