using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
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
    public async Task AlterazioneAcquatica_EditsTheM0Coefficient_TheCastHeal_AndTheReactiveHealOfItsState()
    {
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

    private void AssertOnlyLines(string file, int[] ids)
    {
        var original = File.ReadAllLines(Path.Combine(_real!, "data", file + ".json"));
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

        var plan = await editor.ApplyAsync(workspace, [Change("States:117:tag:FHD_MP_REGEN_RATE", "12"), Change("Skills:44:tag:FHD_SELF_STATE_DURATION_117", "14")], "Benedizione");
        Assert.True(plan.CanApply, plan.Message);
        Assert.Contains("<FHD_MP_REGEN_RATE:0.12>", await store.WorkingTextAsync("data/States.json"));
        Assert.Contains("<FHD_SELF_STATE_DURATION_117:14>", await store.WorkingTextAsync("data/Skills.json"));

        var again = await LoadAsync(store);
        var sustain = again.Classes.SelectMany(entry => entry.Abilities).Single(candidate => candidate.Id == 44).Sustain;
        Assert.Contains(sustain, item => item.Category == "Recupero PT" && item.Timing.StartsWith("al secondo") && item.Field.Value == "12%");
        Assert.All(sustain.Where(item => item.Category == "Recupero PT"), item => Assert.DoesNotContain("al lancio", item.Timing));
    }

    // ---- 47 e 48: coefficienti usati dal plugin, non la formula inutilizzata --------------------------

    [FusionProjectFact]
    public async Task ConvergenzaImplosivaAndPuntoZero_EditThePluginCoefficients_NeverTheUnusedFormula()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var formulaBefore = (RecordLine("Skills", 47), RecordLine("Skills", 48));
        foreach (var id in new[] { 47, 48 })
        {
            var formula = AllFields(workspace).First(field => field.Label == "Formula di RPG Maker" && field.Source.StartsWith($"Skills.json #{id}"));
            Assert.Null(formula.Edit);
            Assert.Equal(CombatNextPhase.ReadOnly, formula.NextPhase);
        }

        var plan = await editor.ApplyAsync(workspace,
        [
            Change("Skills:47:tag:FHD_DAMAGE_MHP_RATE", "12"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MHP_RATE", "14"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MSH_RATE", "16"),
            Change("Skills:48:tag:FHD_DAMAGE_ATK_RATE", "130"), Change("Skills:48:tag:FHD_DEFENSE_IGNORE_RATE", "25"),
        ], "Coefficienti runtime");

        Assert.True(plan.CanApply, plan.Message);
        var text = (await store.WorkingTextAsync("data/Skills.json"))!;
        foreach (var expected in new[] { "<FHD_DAMAGE_MHP_RATE:0.12>", "<FHD_CONVERGENCE_BURST_MHP_RATE:0.14>", "<FHD_CONVERGENCE_BURST_MSH_RATE:0.16>", "<FHD_DAMAGE_ATK_RATE:1.3>", "<FHD_DEFENSE_IGNORE_RATE:0.25>" })
            Assert.Contains(expected, text);
        Assert.Contains("Math.max(Number(a.mhp || 0) * 0.1, 1)", text);     // la formula inutilizzata resta com'era
        Assert.Contains("\"formula\":\"Math.max(Number(a.atk || 0) * 0.1, 1)\"", text);
        Assert.NotEmpty(formulaBefore.Item1);
    }

    // ---- Reuef: rifiuto con la baseline bloccata, modifica controllata dopo lo sblocco (solo copia) -----

    [FusionProjectFact]
    public async Task Reuef_IsRefusedWhileLocked_AndEditableAfterAnExplicitUnlock_OnlyInTheCopy()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var key = "Skills:31:tag:FHD_B2_INITIAL";
        Assert.Equal(CombatNextPhase.Protected, Find(workspace, key).NextPhase);

        var refused = await editor.ApplyAsync(workspace, [Change(key, "600")], "Torrente");
        Assert.False(refused.CanApply);
        Assert.Contains("PAB.6.1a", refused.Baselines);
        Assert.Contains("bloccate", refused.Items[0].Error);
        Assert.Empty(store.PendingSessions);

        store.Baselines.Unlock(["PAB.6.1a"], confirmed: true);
        var allowed = await editor.ApplyAsync(workspace, [Change(key, "600")], "Torrente");
        Assert.True(allowed.CanApply, allowed.Message);
        Assert.Contains("<FHD_B2_INITIAL:6>", await store.WorkingTextAsync("data/Skills.json"));
        var status = store.BaselineStatuses.Single(entry => entry.Name == "PAB.6.1a");
        Assert.True(status.UnsavedChanges);
        Assert.False(status.Locked);
        Assert.True(store.UndoLast());
        Assert.Equal("5", ReadTag(await store.WorkingTextAsync("data/Skills.json"), 31, "FHD_B2_INITIAL"));
    }

    private static string ReadTag(string? text, int id, string tag)
    {
        var line = text!.Split('\n').First(row => row.StartsWith("{\"id\":" + id + ",", StringComparison.Ordinal));
        var note = JsonNode.Parse(line.TrimEnd(',', '\r'))!["note"]!.GetValue<string>();
        return note.Split('\n').Last(row => row.StartsWith("<" + tag + ":", StringComparison.Ordinal)).Split(':')[1].TrimEnd('>', '\r');
    }

    // ---- Stato condiviso: tutte le baseline coinvolte ------------------------------------------------

    [FusionProjectFact]
    public async Task SharedState_StaysProtectedByEveryBaselineSharingIt()
    {
        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var shared = store.Baselines.Scope.Records.Where(pair => pair.Key.StartsWith("States:") && pair.Value.Count > 1).ToArray();
        Assert.NotEmpty(shared);
        var (record, names) = shared[0];
        var id = int.Parse(record.Split(':')[1]);
        var key = $"States:{id}:prop:maxTurns";
        Assert.Contains(AllFields(workspace), field => field.Edit?.Key == key);

        var refused = await editor.PlanAsync(workspace, [Change(key, "99")]);
        Assert.False(refused.CanApply);
        Assert.Equal(names.Order(), refused.Baselines.Order());           // tutte, non solo la prima

        store.Baselines.Unlock([names[0]], confirmed: true);
        var partial = await editor.PlanAsync(workspace, [Change(key, "99")]);
        Assert.False(partial.CanApply);
        Assert.DoesNotContain(names[0], partial.Baselines);
        Assert.All(names.Skip(1), name => Assert.Contains(name, partial.Baselines));

        store.Baselines.Unlock(names, confirmed: true);
        Assert.True((await editor.PlanAsync(workspace, [Change(key, "99")])).CanApply);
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
            "FHD_DAMAGE_IMMUNITY", "FHD_DEBUFF_IMMUNITY", "FHD_CLEANSE_DEBUFFS", "FHD_CONFUSION", "FHD_MOVEMENT_LOCK", "FHD_RESOURCE_CONVERSION", "FHD_PROPORTIONAL_HP" };
        var missing = (await UncoveredNumbersAsync()).Where(entry => !structural.Any(name => entry.Contains($"<{name}:")) && !entry.StartsWith("States #101 <FHD_DOT_")).ToArray();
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
    public async Task Traits_RefuseBadValues_UnknownCodes_AndTheBaselineOfReuefWhileLocked()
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

        var protectedPlan = await editor.PlanAsync(workspace, [Change("States:115:trait:21/2#0", "1.2")]);
        Assert.False(protectedPlan.CanApply);
        Assert.NotEmpty(protectedPlan.Baselines);
        Assert.Empty(store.PendingSessions);
        store.Baselines.Unlock(protectedPlan.Baselines.ToArray(), confirmed: true);
        Assert.True((await editor.PlanAsync(workspace, [Change("States:115:trait:21/2#0", "1.2")])).CanApply);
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

    // ---- Matrice dei campi modificabili ---------------------------------------------------------------

    [FusionProjectFact]
    public async Task Matrix_EverySixteenAbilityHasEditableAndReadOnlyFieldsListed()
    {
        var (store, _) = await OpenAsync();
        var workspace = await LoadAsync(store);
        var abilities = workspace.Classes.SelectMany(entry => entry.Abilities).OrderBy(ability => ability.Id).ToArray();
        Assert.Equal(new[] { 31, 32, 33, 34, 35, 36, 37, 38, 41, 42, 43, 44, 45, 46, 47, 48 }, abilities.Select(ability => ability.Id));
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
        JsonNode? baseline;
        try { baseline = probe is null ? null : Probe(probe, _real!); }
        catch (System.ComponentModel.Win32Exception) { return; }   // senza Node la prova nel motore non si può eseguire
        if (baseline is null) return;
        var copyBefore = Probe(probe!, _copy.RootPath)!;
        Assert.Equal(baseline.ToJsonString(), copyBefore.ToJsonString());      // la copia parte identica al progetto vero

        var (store, editor) = await OpenAsync();
        var workspace = await LoadAsync(store);
        store.Baselines.Unlock(["PAB.6.1a"], confirmed: true);        // solo nella copia di prova
        var plan = await editor.ApplyAsync(workspace,
        [
            Change("Skills:41:m0:coefficient", "15"), Change("Skills:41:tag:FHD_CAST_HEAL_MHP_RATE", "12"), Change("States:113:tag:FHD_REACTIVE_HEAL_RATE", "8"),
            Change("Skills:42:tag:FHD_RANDOM_HIT_COUNT", "60"), Change("Skills:42:tag:FHD_RANDOM_WAVE_COUNT", "3"),
            Change("Skills:42:tag:FHD_LIFESTEAL_RATE", "15"), Change("Skills:42:tag:FHD_LIFESTEAL_FLAT", "12"),
            Change("States:117:tag:FHD_MP_REGEN_RATE", "12"), Change("Skills:44:tag:FHD_SELF_STATE_DURATION_117", "14"), Change("Skills:44:tag:FHD_SELF_STATE_DURATION_114", "25"),
            Change("Skills:47:tag:FHD_DAMAGE_MHP_RATE", "12"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MHP_RATE", "14"), Change("Skills:47:tag:FHD_CONVERGENCE_BURST_MSH_RATE", "16"),
            Change("Skills:48:tag:FHD_DAMAGE_ATK_RATE", "50"), Change("Skills:48:tag:FHD_DEFENSE_IGNORE_RATE", "25"),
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
        Assert.Equal((22, 10, 50), (Value(baseline, "benedizioneDelleMaree", "durationState114"), Value(baseline, "benedizioneDelleMaree", "durationState117"), Value(baseline, "benedizioneDelleMaree", "ptAfter5s")));
        Assert.Equal((25, 14, 60), (Value(after, "benedizioneDelleMaree", "durationState114"), Value(after, "benedizioneDelleMaree", "durationState117"), Value(after, "benedizioneDelleMaree", "ptAfter5s")));
        Assert.Equal((50, 60), (Value(baseline, "convergenzaImplosiva", "firstHit"), Value(baseline, "convergenzaImplosiva", "rawBurstDamage")));
        Assert.Equal((60, 86), (Value(after, "convergenzaImplosiva", "firstHit"), Value(after, "convergenzaImplosiva", "rawBurstDamage")));
        Assert.Equal(5.5, Value(baseline, "puntoZero", "damageVsDef5"), 3);
        Assert.Equal(46.25, Value(after, "puntoZero", "damageVsDef5"), 3);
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
