using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Core.Models;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Combat;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Tests;

/// <summary>FCA.2a: sessioni condivise, protezione delle baseline, salvataggio su più file. Solo su copie isolate.</summary>
public sealed class CombatStoreTests : IDisposable
{
    private readonly TestWorkspace _project = new();
    private readonly FakeRpgMaker _rpg = new();
    private readonly List<CombatDocumentStore> _stores = [];
    private ProjectWriteCoordinator _coordinator = null!;

    public CombatStoreTests() => Seed();

    public void Dispose() => _project.Dispose();

    // ---- Due viste, Annulla/Ripeti -------------------------------------------------------------------

    [Fact]
    public async Task TwoViewsOnTheSameFile_ShareOneSession_AndKeepUnsavedChanges()
    {
        var store = await OpenAsync();
        var arsenal = await SessionAsync(store, "skills");
        var table = await SessionAsync(store, "skills");

        Assert.Same(arsenal, table);
        Assert.True(arsenal.SetValue(32, "name", JsonValue.Create("Nuovo nome"), "Arsenale abilità"));
        Assert.Equal("Nuovo nome", table.GetValue(32, "name")!.GetValue<string>());
        Assert.True(table.IsDirty);

        // Chiudere una vista, o entrambe, non perde la modifica: chi riapre la ritrova.
        store.Release(arsenal);
        store.Release(table);
        var reopened = await SessionAsync(store, "skills");
        Assert.Same(arsenal, reopened);
        Assert.Equal("Nuovo nome", reopened.GetValue(32, "name")!.GetValue<string>());
        Assert.Contains("Nuovo nome", (await store.WorkingTextAsync("data/Skills.json"))!);
    }

    [Fact]
    public async Task EditThenUndo_ReturnsToTheSameBytes()
    {
        var store = await OpenAsync();
        var session = await SessionAsync(store, "skills");
        var before = Hash("data/Skills.json");

        session.SetValue(32, "note", JsonValue.Create("<fhd_class:9>\n<ZZ_UNKNOWN:7>"), "Arsenale abilità");
        Assert.True(session.IsDirty);
        Assert.True(session.Undo());

        Assert.False(session.IsDirty);
        Assert.Equal(CombatSaveStatus.NoChanges, (await store.SaveAsync(session)).Status);
        Assert.Equal(before, Hash("data/Skills.json"));
        Assert.Equal(await File.ReadAllTextAsync(Path("data/Skills.json")), await store.WorkingTextAsync("data/Skills.json"));

        // Anche dopo un salvataggio: riportare il valore com'era e salvare restituisce il file originale.
        session.SetValue(32, "name", JsonValue.Create("Altro"), "Arsenale abilità");
        Assert.True((await store.SaveAsync(session)).IsSuccess);
        Assert.NotEqual(before, Hash("data/Skills.json"));
        session.SetValue(32, "name", JsonValue.Create("Abilità 32"), "Arsenale abilità");
        Assert.True((await store.SaveAsync(session)).IsSuccess);
        Assert.Equal(before, Hash("data/Skills.json"));
    }

    [Fact]
    public async Task OneGestureOnSkillsAndStates_IsUndoneAndRedoneTogether_FromEitherView()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var states = await SessionAsync(store, "states");

        var decision = store.Apply(
        [
            new CombatEdit(skills, 32, "name", JsonValue.Create("Gesto S")),
            new CombatEdit(states, 5, "name", JsonValue.Create("Gesto T")),
        ], "Cambia nomi", "Classi");

        Assert.True(decision.Allowed);
        var gesture = Assert.Single(store.Gestures);
        Assert.Equal(("Cambia nomi", "Classi"), (gesture.Label, gesture.Provenance));
        Assert.Equal(["Skills.json", "States.json"], gesture.Files.Order());
        Assert.Equal("Classi", skills.ChangeSet.Changes.Single().Provenance);

        Assert.True(states.Undo());
        Assert.False(skills.IsDirty);
        Assert.False(states.IsDirty);
        Assert.True(skills.Redo());
        Assert.Equal("Gesto S", skills.GetValue(32, "name")!.GetValue<string>());
        Assert.Equal("Gesto T", states.GetValue(5, "name")!.GetValue<string>());
    }

    [Fact]
    public async Task Undo_WaitsForLaterGesturesOnTheSameFile()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var states = await SessionAsync(store, "states");
        store.Apply([new CombatEdit(skills, 32, "name", JsonValue.Create("A")), new CombatEdit(states, 5, "name", JsonValue.Create("B"))], "Primo", "Test");
        store.Apply([new CombatEdit(states, 5, "name", JsonValue.Create("C"))], "Secondo", "Test");

        Assert.False(skills.CanUndo);      // il primo gesto non si annulla finché il secondo tocca lo stesso file
        Assert.True(states.CanUndo);
        Assert.True(states.Undo());        // annulla il secondo
        Assert.True(skills.CanUndo);
        Assert.True(skills.Undo());
        Assert.Equal("Stato 5", states.GetValue(5, "name")!.GetValue<string>());
    }

    // ---- Salvataggio su più file ---------------------------------------------------------------------

    [Fact]
    public async Task MultiFileSave_WritesBothFiles_LeavesNoRecoveryAndIsIgnoredByGit()
    {
        var store = await OpenAsync();
        var (skills, states) = await EditBothAsync(store);

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.Saved, result.Status);
        Assert.Equal(["data/Skills.json", "data/States.json"], result.Files.Order());
        Assert.Contains("Gesto S", await File.ReadAllTextAsync(Path("data/Skills.json")));
        Assert.Contains("Gesto T", await File.ReadAllTextAsync(Path("data/States.json")));
        Assert.False(skills.IsDirty);
        Assert.False(states.IsDirty);
        Assert.Empty(await store.FindRecoveriesAsync());
        Assert.Empty(Directory.GetDirectories(Path(".ziap/recovery/combat")));
        Assert.Equal("*\n!.gitignore\n", await File.ReadAllTextAsync(Path(".ziap/recovery/.gitignore")));

        // Resoconto semantico, con la provenienza.
        var report = JsonNode.Parse(await File.ReadAllTextAsync(Path(result.ReportPath!)))!;
        Assert.Equal(2, report["files"]!.AsArray().Count);
        Assert.Equal("Classi", report["files"]![0]!["changes"]![0]!["provenance"]!.ToString());
        Assert.Equal("Gesto S", report["files"]![0]!["changes"]![0]!["after"]!.ToString());
    }

    [Fact]
    public async Task ErrorOnTheSecondWrite_RollsBackTheFirstFile_AndKeepsTheChangesInMemory()
    {
        var store = await OpenAsync();
        var (skills, states) = await EditBothAsync(store);
        var skillsBefore = Hash("data/Skills.json");
        var statesBefore = Hash("data/States.json");
        store.Fault = new FaultAt(1, () => throw new IOException("disco pieno"));

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.RolledBack, result.Status);
        Assert.Contains("riportati agli originali", result.Message);
        Assert.Equal(skillsBefore, Hash("data/Skills.json"));
        Assert.Equal(statesBefore, Hash("data/States.json"));
        Assert.True(skills.IsDirty && states.IsDirty);
        Assert.Empty(await store.FindRecoveriesAsync());

        // Tolto il guasto, lo stesso gesto si salva.
        store.Fault = null;
        Assert.True((await store.SaveAsync(skills)).IsSuccess);
    }

    [Fact]
    public async Task AbnormalInterruption_IsRecoveredAtRestart_WhenTheFileIsAsStudioLeftIt()
    {
        var store = await OpenAsync();
        var (skills, _) = await EditBothAsync(store);
        var skillsBefore = Hash("data/Skills.json");
        var statesBefore = Hash("data/States.json");
        store.Fault = new FaultAt(1, () => throw new CombatSaveCrash());

        await Assert.ThrowsAsync<CombatSaveCrash>(() => store.SaveAsync(skills));

        Assert.NotEqual(skillsBefore, Hash("data/Skills.json"));   // il primo file era già stato scritto
        Assert.Equal(statesBefore, Hash("data/States.json"));
        var restarted = await OpenAsync();
        var journal = Assert.Single(await restarted.FindRecoveriesAsync());
        Assert.Equal("Writing", journal.State);

        var recovery = await restarted.RecoverAsync(journal.OperationId);

        Assert.True(recovery.Complete);
        Assert.Equal(["data/Skills.json"], recovery.Restored);
        Assert.Equal(skillsBefore, Hash("data/Skills.json"));
        Assert.Equal(statesBefore, Hash("data/States.json"));
        Assert.Empty(await restarted.FindRecoveriesAsync());
    }

    [Fact]
    public async Task Recovery_NeverOverwritesAFileChangedByOthers()
    {
        var store = await OpenAsync();
        var (skills, _) = await EditBothAsync(store);
        store.Fault = new FaultAt(1, () => throw new CombatSaveCrash());
        await Assert.ThrowsAsync<CombatSaveCrash>(() => store.SaveAsync(skills));
        var external = (await File.ReadAllTextAsync(Path("data/Skills.json"))).Replace("Gesto S", "Cambiato da altri");
        await File.WriteAllTextAsync(Path("data/Skills.json"), external);

        var restarted = await OpenAsync();
        var journal = Assert.Single(await restarted.FindRecoveriesAsync());
        var recovery = await restarted.RecoverAsync(journal.OperationId);

        Assert.False(recovery.Complete);
        Assert.Contains("modificato da altri", Assert.Single(recovery.Conflicts));
        Assert.Equal(external, await File.ReadAllTextAsync(Path("data/Skills.json")));
        Assert.Single(await restarted.FindRecoveriesAsync());   // il journal resta per la decisione manuale
    }

    [Fact]
    public async Task ExternalChangeBeforeSaving_WritesNothing()
    {
        var store = await OpenAsync();
        var (skills, _) = await EditBothAsync(store);
        var statesBefore = Hash("data/States.json");
        File.AppendAllText(Path("data/States.json"), " ");

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.ExternalModification, result.Status);
        Assert.Contains("Nessun file è stato scritto", result.Message);
        Assert.NotEqual(statesBefore, Hash("data/States.json"));
        Assert.DoesNotContain("Gesto S", await File.ReadAllTextAsync(Path("data/Skills.json")));
        Assert.True(skills.IsDirty);
    }

    [Fact]
    public async Task ExternalChangeDuringSaving_RollsBackWhatWasWritten_AndDoesNotOverwriteIt()
    {
        var store = await OpenAsync();
        var (skills, _) = await EditBothAsync(store);
        var skillsBefore = Hash("data/Skills.json");
        store.Fault = new FaultAt(1, () => File.AppendAllText(Path("data/States.json"), " "));   // qualcun altro scrive fra i due file

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.ExternalModification, result.Status);
        Assert.Equal(skillsBefore, Hash("data/Skills.json"));
        Assert.EndsWith(" ", await File.ReadAllTextAsync(Path("data/States.json")));      // la modifica altrui resta
        Assert.DoesNotContain("Gesto T", await File.ReadAllTextAsync(Path("data/States.json")));
    }

    [Fact]
    public async Task RpgMakerOpen_BlocksEveryWrite_BeforeTouchingAnyFile()
    {
        var store = await OpenAsync();
        var (skills, _) = await EditBothAsync(store);
        var skillsBefore = Hash("data/Skills.json");
        _rpg.Running = true;

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.Blocked, result.Status);
        Assert.Equal(skillsBefore, Hash("data/Skills.json"));
        Assert.False(Directory.Exists(Path(".ziap/recovery/combat")) && Directory.GetDirectories(Path(".ziap/recovery/combat")).Length > 0);
        Assert.True(skills.IsDirty);

        // Singolo file: stessa protezione di sempre.
        var single = await SessionAsync(store, "weapons");
        single.SetValue(1, "name", JsonValue.Create("Spada nuova"), "Test");
        Assert.Equal(CombatSaveStatus.Blocked, (await store.SaveAsync(single)).Status);
    }

    [Fact]
    public async Task UnknownNotetags_AndOtherRecords_AreKeptByteForByte()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var originalLines = (await File.ReadAllTextAsync(Path("data/Skills.json"))).Split('\n');

        skills.SetValue(32, "note", JsonValue.Create("<fhd_class:9>\n<ZZ_UNKNOWN:7>\n<ABS>\nrange:3\n</ABS>"), "Arsenale abilità");
        Assert.True((await store.SaveAsync(skills)).IsSuccess);

        var savedLines = (await File.ReadAllTextAsync(Path("data/Skills.json"))).Split('\n');
        Assert.Equal(originalLines.Length, savedLines.Length);
        Assert.Equal(originalLines.Where((_, index) => index != 33), savedLines.Where((_, index) => index != 33));
        Assert.Contains("<ZZ_UNKNOWN:7>", savedLines[33]);
    }

    // ---- Baseline ------------------------------------------------------------------------------------

    [Fact]
    public async Task ProtectedBaseline_RefusesDirectAndIndirectChanges_AndTheRest_StaysEditable()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var states = await SessionAsync(store, "states");
        store.Baselines.Protect(["PAB.T"]);   // D4 rivista: la protezione è facoltativa, la attiva il Game Designer

        Assert.False(skills.SetValue(31, "mpCost", JsonValue.Create(99), "Arsenale abilità"));   // la baseline
        Assert.Contains("PAB.T", skills.LastRejection!.Baselines);
        Assert.False(skills.SetValue(30, "name", JsonValue.Create("x"), "Test"));                // dipendenza tecnica
        Assert.False(states.SetValue(101, "maxTurns", JsonValue.Create(3), "Classi"));           // stato applicato (indiretto)
        Assert.False(states.SetValue(102, "maxTurns", JsonValue.Create(3), "Classi"));           // richiesto da uno stato protetto
        Assert.True(skills.SetValue(32, "name", JsonValue.Create("Libera"), "Arsenale abilità")); // fuori da ogni baseline
        Assert.True(states.SetValue(5, "name", JsonValue.Create("Libero"), "Classi"));
        Assert.Equal(1, Assert.Single(skills.ChangeSet.Changes).OldValue is null ? 0 : 1);
    }

    [Fact]
    public async Task GestureWithOneRefusedEdit_ChangesNothing()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var states = await SessionAsync(store, "states");
        store.Baselines.Protect(["PAB.T"]);

        var decision = store.Apply(
        [
            new CombatEdit(skills, 32, "name", JsonValue.Create("Passa")),
            new CombatEdit(states, 101, "maxTurns", JsonValue.Create(1)),
        ], "Misto", "Classi");

        Assert.False(decision.Allowed);
        Assert.False(skills.IsDirty);
        Assert.False(states.IsDirty);
        Assert.Empty(store.Gestures);
    }

    [Fact]
    public async Task AnySessionOpenedThroughTheStore_IsProtected_WhateverViewAsksForIt()
    {
        // Arsenale usa la tabella "skills" con il suo descrittore; le tabelle generiche quella generica: stessa sessione, stessa regola.
        var store = await OpenAsync();
        var arsenal = await SessionAsync(store, "skills", "Abilità");
        var generic = await SessionAsync(store, "skills", "Tabella generica");
        store.Baselines.Protect(["PAB.T"]);

        Assert.Same(arsenal, generic);
        Assert.False(generic.SetValue(31, "name", JsonValue.Create("aggiramento"), "Tabella database"));
        Assert.False(arsenal.SetValue(31, "damage", JsonNode.Parse("""{"critical":false,"elementId":2,"formula":"1","type":1,"variance":0}"""), "Arsenale abilità"));
        Assert.False(arsenal.IsDirty);
    }

    [Fact]
    public async Task SavingValidatesTheGuardAgain_WhateverPathProducedTheChange()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        Assert.True(skills.SetValue(31, "mpCost", JsonValue.Create(99), "Classi"));   // D4 rivista: nessuno sblocco necessario
        store.Baselines.Protect(["PAB.T"]);                                            // la protezione attivata dopo vale anche per il salvataggio

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.ValidationFailed, result.Status);
        Assert.Contains("protezione", result.Message);
        Assert.Equal(25, ReadRecord("data/Skills.json", 31)["mpCost"]!.GetValue<int>());
        store.Baselines.Unprotect();
        Assert.True((await store.SaveAsync(skills)).IsSuccess);
    }

    [Fact]
    public async Task Protection_IsOffByDefault_OptIn_NamesTheBaselines_AndCanBeSwitchedOff()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");

        var initial = Assert.Single(store.BaselineStatuses);
        Assert.False(initial.Protected);
        Assert.Equal("PAB.T", initial.Name);
        Assert.True(skills.SetValue(31, "mpCost", JsonValue.Create(30), "Classi"));      // Reuef modificabile all'apertura
        Assert.True(Assert.Single(store.BaselineStatuses).UnsavedChanges);

        Assert.Equal(["PAB.T"], store.Baselines.Protect(["PAB.T"]));
        Assert.False(skills.SetValue(31, "mpCost", JsonValue.Create(31), "Classi"));
        Assert.Contains("PAB.T", skills.LastRejection!.Baselines);
        Assert.True(Assert.Single(store.BaselineStatuses).Protected);

        store.Baselines.Unprotect();
        Assert.True(skills.SetValue(31, "mpCost", JsonValue.Create(31), "Classi"));
        Assert.False(Assert.Single(store.BaselineStatuses).Protected);
    }

    [Fact]
    public async Task BaselineStatus_DistinguishesApprovedDiskUnsavedProtectedAndMisaligned()
    {
        var store = await OpenAsync();
        var aligned = Assert.Single(store.BaselineStatuses);
        Assert.True(aligned.Enforced && !aligned.Protected && aligned.FingerprintsKnown);
        Assert.False(aligned.Misaligned || aligned.UnsavedChanges);

        // Il disco cambia fuori dalla baseline: disallineamento, non ancora una modifica in memoria.
        var skillsText = await File.ReadAllTextAsync(Path("data/Skills.json"));
        await File.WriteAllTextAsync(Path("data/Skills.json"), skillsText.Replace("\"mpCost\":25", "\"mpCost\":26"));
        var restarted = await OpenAsync();
        var misaligned = Assert.Single(restarted.BaselineStatuses);
        Assert.True(misaligned.Misaligned);
        Assert.False(misaligned.UnsavedChanges);
    }

    [Fact]
    public async Task BaselineStatus_KeepsHistoricalMembers_WhenTheSkillGainsAState()
    {
        var before = Assert.Single((await OpenAsync()).BaselineStatuses);
        Assert.DoesNotContain("States:103", before.Members);
        Assert.True(before.HistoricalMembers.ToHashSet().SetEquals(before.Members));

        var lines = (await File.ReadAllTextAsync(Path("data/Skills.json"))).Split('\n');
        var row = Array.FindIndex(lines, line => line.StartsWith("{\"id\":31,", StringComparison.Ordinal));
        var changed = JsonNode.Parse(lines[row].TrimEnd('\r', ','))!.AsObject();
        changed["effects"]!.AsArray().Add(new JsonObject { ["code"] = 21, ["dataId"] = 103, ["value1"] = 1, ["value2"] = 0 });
        lines[row] = changed.ToJsonString() + ",";
        await File.WriteAllTextAsync(Path("data/Skills.json"), string.Join('\n', lines));

        var after = Assert.Single((await OpenAsync()).BaselineStatuses);
        Assert.Contains("States:103", after.Members);                              // protezione: composizione corrente
        Assert.DoesNotContain("States:103", after.HistoricalMembers);              // storia: invariata
        Assert.True(after.HistoricalMembers.ToHashSet().SetEquals(before.HistoricalMembers));
        Assert.True(after.Misaligned);
    }

    [Fact]
    public async Task ClassCurves_AreReadOnly_ButTheRestOfAClassIsNot()
    {
        var store = await OpenAsync();
        var classes = await SessionAsync(store, "classes");

        Assert.False(classes.SetValue(1, "params[0][5]", JsonValue.Create(999), "Classi"));
        Assert.Contains("sola lettura", classes.LastRejection!.Reason);
        Assert.False(classes.SetValue(1, "expParams", new JsonArray(1, 2, 3, 4), "Classi"));
        Assert.True(classes.SetValue(1, "name", JsonValue.Create("Reuef!"), "Classi"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("incompatible")]
    [InlineData("incomplete")]
    public async Task UnusableContract_OffersNoProtection_ButNeverBlocksEditing_UnlessAProtectionWasChosen(string kind)
    {
        switch (kind)
        {
            case "missing": File.Delete(Path(CombatContract.RelativePath)); break;
            case "incompatible": _project.WriteFile(CombatContract.RelativePath, """{ "schema": "fhd.combat-authoring", "schemaVersion": 9 }"""); break;
            default: _project.WriteFile(CombatContract.RelativePath, """{ "schema": "fhd.combat-authoring", "schemaVersion": 1, "tags": [], "precedence": [] }"""); break;
        }
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");

        // D4 rivista: senza protezioni attive si modifica liberamente; senza contratto non c'è nulla da proteggere.
        Assert.True(skills.SetValue(32, "name", JsonValue.Create("ok"), "Test"));
        Assert.Empty(store.Baselines.Protect(["PAB.T"]));
        Assert.Empty(store.BaselineStatuses);
    }

    [Fact]
    public async Task ProtectionChosenBeforeTheContractBecomesUnusable_KeepsRefusingInsteadOfGuessing()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        store.Baselines.Protect(["PAB.T"]);
        Assert.True(skills.SetValue(32, "name", JsonValue.Create("Libera"), "Test"));
        File.Delete(Path(CombatContract.RelativePath));

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.ValidationFailed, result.Status);
        Assert.DoesNotContain("Libera", await File.ReadAllTextAsync(Path("data/Skills.json")));
    }

    [Fact]
    public async Task NonFusionProjects_AreNotAffectedByCombatRules()
    {
        File.Delete(Path("js/plugins/zenkaiDevPlugins/FHD_ClassData.js"));
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");

        Assert.True(skills.SetValue(31, "mpCost", JsonValue.Create(1), "Test"));
        Assert.False(store.IsFusionProject);
    }

    [Fact]
    public async Task UnresolvedDependency_IsNeverAuthorisedByItself()
    {
        // La baseline richiama lo stato 150, che non esiste: non si può dire che cosa protegga.
        var text = await File.ReadAllTextAsync(Path("data/Skills.json"));
        await File.WriteAllTextAsync(Path("data/Skills.json"), text.Replace("<FHD_SELF_STATE:115>", "<FHD_SELF_STATE:115,150>"));
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        store.Baselines.Protect(["PAB.T"]);

        Assert.NotEmpty(store.Baselines.Scope.Unresolved);
        Assert.False(skills.SetValue(32, "name", JsonValue.Create("x"), "Test"));
        Assert.Contains("non sono risolte", skills.LastRejection!.Reason);
    }

    // ---- Gate FCA.2a: percorsi di scrittura e casi limite ---------------------------------------------

    [Fact]
    public async Task AnyOtherWriter_GoingThroughTheCoordinator_IsRefusedOnProtectedFiles()
    {
        await OpenAsync();
        _project.WriteFile("data/FHD_BalanceReference.json", "{}");
        var files = new FileSystemService();
        var writer = new AtomicJsonFileWriter(files, _coordinator);   // quello che usano Nemici, Boss, Armi, Premi, Prismatico…
        var snapshots = new DocumentSnapshotService(files);

        foreach (var relative in new[] { "data/Skills.json", "data/States.json", "data/Classes.json", "data/FHD_BalanceReference.json", CombatContract.RelativePath })
        {
            var before = Hash(relative);
            var snapshot = await snapshots.CaptureAsync(Path(relative));
            var failure = await Assert.ThrowsAsync<ProjectWriteException>(() => writer.WriteAsync(Path(relative), File.ReadAllBytes(Path(relative)), snapshot.ContentHash));
            Assert.Equal(ProjectWriteFailure.ProtectedTarget, failure.Failure);
            Assert.Equal(before, Hash(relative));
        }

        // Le altre tabelle restano scrivibili dai loro editor.
        var weapons = await snapshots.CaptureAsync(Path("data/Weapons.json"));
        await writer.WriteAsync(Path("data/Weapons.json"), File.ReadAllBytes(Path("data/Weapons.json")), weapons.ContentHash);
    }

    [Fact]
    public async Task ProtectingAfterUnsavedChanges_KeepsThemVisibleButNeverSavesThem()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        Assert.True(skills.SetValue(31, "mpCost", JsonValue.Create(40), "Classi"));

        store.Baselines.Protect(["PAB.T"]);

        var status = Assert.Single(store.BaselineStatuses);
        Assert.True(status.Protected);
        Assert.True(status.UnsavedChanges);
        Assert.True(skills.IsDirty);
        Assert.Equal(CombatSaveStatus.ValidationFailed, (await store.SaveAsync(skills)).Status);
        Assert.Equal(25, ReadRecord("data/Skills.json", 31)["mpCost"]!.GetValue<int>());
        Assert.True(skills.Undo());                                   // tornare al valore precedente resta sempre possibile
        Assert.False(skills.IsDirty);
    }

    [Fact]
    public async Task SharedRecord_StaysProtected_UntilEveryProtectionSharingItIsSwitchedOff()
    {
        // Seconda baseline (skill 33) che applica lo stesso stato 101 della baseline PAB.T.
        var text = await File.ReadAllTextAsync(Path("data/Skills.json"));
        var lines = text.Split('\n');
        lines[34] = """{"id":33,"name":"Seconda","note":"<fhd_class:1>\n<FHD_SELF_STATE:101>","mpCost":10,"effects":[],"damage":{"type":0,"formula":"0","elementId":0,"critical":false,"variance":0}},""";
        await File.WriteAllTextAsync(Path("data/Skills.json"), string.Join('\n', lines));
        var contract = JsonNode.Parse(await File.ReadAllTextAsync(Path(CombatContract.RelativePath)))!.AsObject();
        contract["baselines"]!.AsArray().Add(new JsonObject { ["skillId"] = 33, ["name"] = "PAB.U" });
        var skillPrints = RecordFingerprints.Map(await File.ReadAllTextAsync(Path("data/Skills.json")));
        var records = contract["baselineRecords"]!.AsArray();
        records.Clear();
        foreach (var (file, id, names) in new[] { ("Skills", 30, "PAB.T"), ("Skills", 31, "PAB.T"), ("Skills", 33, "PAB.U") })
            records.Add(new JsonObject { ["file"] = file, ["id"] = id, ["baselines"] = new JsonArray(names), ["fingerprint"] = skillPrints[id] });
        _project.WriteFile(CombatContract.RelativePath, contract.ToJsonString());

        var store = await OpenAsync();
        var states = await SessionAsync(store, "states");
        Assert.True(states.SetValue(101, "maxTurns", JsonValue.Create(8), "Classi"));      // senza protezioni lo stato condiviso si modifica
        Assert.True(states.Undo());
        store.Baselines.Protect(["PAB.T", "PAB.U"]);
        store.Baselines.Unprotect(["PAB.T"]);

        Assert.False(states.SetValue(101, "maxTurns", JsonValue.Create(9), "Classi"));
        Assert.Contains("PAB.U", states.LastRejection!.Baselines);
        Assert.DoesNotContain("PAB.T", states.LastRejection.Baselines);
        store.Baselines.Unprotect(["PAB.U"]);
        Assert.True(states.SetValue(101, "maxTurns", JsonValue.Create(9), "Classi"));
    }

    [Fact]
    public async Task ContractChangedOutsideDuringTheSession_IsReadAgainBeforeSaving()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        store.Baselines.Protect(["PAB.T"]);
        Assert.True(skills.SetValue(32, "name", JsonValue.Create("Libera"), "Arsenale abilità"));   // oggi fuori dalla baseline

        // Qualcuno aggiunge l'abilità 32 alle dipendenze tecniche della baseline protetta.
        var contract = JsonNode.Parse(await File.ReadAllTextAsync(Path(CombatContract.RelativePath)))!.AsObject();
        contract["baselineDependencies"]!.AsArray().Add(new JsonObject { ["skillId"] = 32, ["reason"] = "nuova", ["consumer"] = "test" });
        _project.WriteFile(CombatContract.RelativePath, contract.ToJsonString());

        var result = await store.SaveAsync(skills);

        Assert.Equal(CombatSaveStatus.ValidationFailed, result.Status);
        Assert.DoesNotContain("Libera", await File.ReadAllTextAsync(Path("data/Skills.json")));
        Assert.True(skills.IsDirty);
    }

    [Fact]
    public async Task SavingAChangedBaseline_NeverApprovesItAutomatically()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var contractBefore = Hash(CombatContract.RelativePath);
        Assert.True(skills.SetValue(31, "mpCost", JsonValue.Create(40), "Classi"));

        Assert.True((await store.SaveAsync(skills)).IsSuccess);

        Assert.Equal(contractBefore, Hash(CombatContract.RelativePath));      // le impronte approvate non si toccano
        var status = Assert.Single(store.BaselineStatuses);
        Assert.True(status.Misaligned);                                        // il disco ora differisce dall'approvato
        Assert.False(status.UnsavedChanges);
        Assert.False(status.Protected);                                        // nessuna protezione attivata da sola
        Assert.Empty(Directory.GetFiles(Path(".ziap"), "*.fingerprint", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Recovery_GoesThroughTheCoordinator_SoRpgMakerStillBlocksIt()
    {
        var store = await OpenAsync();
        var (skills, _) = await EditBothAsync(store);
        var skillsBefore = Hash("data/Skills.json");
        store.Fault = new FaultAt(1, () => throw new CombatSaveCrash());
        await Assert.ThrowsAsync<CombatSaveCrash>(() => store.SaveAsync(skills));
        var written = Hash("data/Skills.json");

        var restarted = await OpenAsync();
        var journal = Assert.Single(await restarted.FindRecoveriesAsync());
        _rpg.Running = true;
        var blocked = await restarted.RecoverAsync(journal.OperationId);

        Assert.False(blocked.Complete);
        Assert.Equal(written, Hash("data/Skills.json"));
        Assert.Single(await restarted.FindRecoveriesAsync());

        _rpg.Running = false;
        var stillBlocked = await restarted.RecoverAsync(journal.OperationId);
        Assert.False(stillBlocked.Complete);                        // chiuso RPG Maker, il coordinatore chiede comunque di riconvalidare
        Assert.Contains("rivalidazione", string.Join(' ', stillBlocked.Conflicts), StringComparison.OrdinalIgnoreCase);
        await _coordinator.RevalidateAsync(_project.RootPath, []);
        Assert.True((await restarted.RecoverAsync(journal.OperationId)).Complete);
        Assert.Equal(skillsBefore, Hash("data/Skills.json"));
    }

    [Fact]
    public async Task ClosingTheProject_DropsSessions_AndTheStoreReportsWhatWasPending()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        skills.SetValue(32, "name", JsonValue.Create("Pendente"), "Test");
        store.Release(skills);                                  // la scheda è chiusa, la modifica no

        Assert.Same(skills, Assert.Single(store.Sessions.Where(session => session.IsDirty)));
        store.CloseProject();

        Assert.Empty(store.Sessions);
        Assert.DoesNotContain("Pendente", await File.ReadAllTextAsync(Path("data/Skills.json")));
    }

    [Fact]
    public async Task SaveAll_SavesGesturesOnDifferentFiles_NotOnlyTheFirstOne()
    {
        var store = await OpenAsync();
        var skills = await SessionAsync(store, "skills");
        var states = await SessionAsync(store, "states");
        Assert.True(store.Apply([new CombatEdit(states, 5, "name", JsonValue.Create("Stato nuovo"))], "Primo", "Test").Allowed);
        Assert.True(store.Apply([new CombatEdit(skills, 32, "name", JsonValue.Create("Abilità nuova"))], "Secondo", "Test").Allowed);

        var result = await store.SaveAllAsync();

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(["data/Skills.json", "data/States.json"], result.Files.Order());
        Assert.Empty(store.PendingSessions);
        Assert.Contains("Stato nuovo", File.ReadAllText(Path("data/States.json")));
        Assert.Contains("Abilità nuova", File.ReadAllText(Path("data/Skills.json")));
    }

    // ---- Supporto ------------------------------------------------------------------------------------

    private string Path(string relative) => System.IO.Path.Combine(_project.RootPath, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    private string Hash(string relative) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path(relative))));

    private JsonObject ReadRecord(string relative, int id) => (JsonNode.Parse(File.ReadAllText(Path(relative))) as JsonArray)![id]!.AsObject();

    private async Task<(DocumentEditSession Skills, DocumentEditSession States)> EditBothAsync(CombatDocumentStore store)
    {
        var skills = await SessionAsync(store, "skills");
        var states = await SessionAsync(store, "states");
        Assert.True(store.Apply(
        [
            new CombatEdit(skills, 32, "name", JsonValue.Create("Gesto S")),
            new CombatEdit(states, 5, "name", JsonValue.Create("Gesto T")),
        ], "Cambia nomi", "Classi").Allowed);
        return (skills, states);
    }

    private async Task<DocumentEditSession> SessionAsync(CombatDocumentStore store, string resource, string title = "Tabella")
    {
        var path = Path($"data/{char.ToUpperInvariant(resource[0])}{resource[1..]}.json");
        var bytes = await File.ReadAllBytesAsync(path);
        var document = new RpgMakerDatabaseDocument
        {
            Descriptor = new DocumentDescriptor
            {
                Id = new DocumentId("test:" + resource),
                DisplayName = title,
                Kind = DocumentKind.RpgMakerDatabase,
                ResourceId = new Uri("rpgmaker://database/" + resource),
                SourcePath = path,
            },
            SourcePath = path,
            Definition = RpgMakerDatabaseDefinitions.Get(resource, title),
            SourceRoot = JsonNode.Parse(bytes)!,
            SourceSnapshot = await new DocumentSnapshotService(new FileSystemService()).CaptureAsync(path),
        };
        return store.Attach(document);
    }

    /// <summary>Una nuova istanza dello store sullo stesso progetto: come dopo un riavvio.</summary>
    private async Task<CombatDocumentStore> OpenAsync()
    {
        var files = new FileSystemService();
        var coordinator = new ProjectWriteCoordinator(files, processMonitor: new RpgMakerProcessMonitor(_rpg));
        _coordinator = coordinator;
        coordinator.OpenProject(_project.RootPath);
        var snapshots = new DocumentSnapshotService(files);
        var validation = new DocumentValidationService();
        var serializer = new JsonTextPatchSerializer(files);
        var store = new CombatDocumentStore(files, coordinator,
            new DocumentSaveService(validation, new ExternalModificationDetector(files, snapshots), new AtomicJsonFileWriter(files, coordinator), snapshots, serializer),
            validation, serializer, snapshots);
        _stores.Add(store);
        await store.OpenProjectAsync(new ZiapProject { Id = "t", Name = "t", Path = _project.RootPath, ProjectType = KnownProjectTypes.RpgMakerMz });
        return store;
    }

    private void Seed()
    {
        _project.WriteFile("js/plugins/zenkaiDevPlugins/FHD_ClassData.js", "// test");
        _project.WriteFile("js/plugins.js", "var $plugins =\n[];\n");
        _project.WriteFile(".ziap/project.json", "{}");
        _project.WriteFile("data/Skills.json", Table(40, id => id switch
        {
            30 => """{"id":30,"name":"---> Redux","note":"","mpCost":0,"effects":[],"damage":{"type":0,"formula":"0","elementId":0,"critical":false,"variance":0}}""",
            31 => """{"id":31,"name":"Baseline","note":"<fhd_class:1>\n<FHD_SELF_STATE:115>\n<FHD_B2_STAT:MSH>","mpCost":25,"effects":[{"code":21,"dataId":101,"value1":1,"value2":0}],"damage":{"type":1,"formula":"1","elementId":2,"critical":false,"variance":0}}""",
            _ => null,
        }));
        _project.WriteFile("data/States.json", Table(125, id => id switch
        {
            101 => """{"id":101,"name":"Combustione","maxTurns":15,"note":"<FHD_DOT:Redux>","traits":[]}""",
            102 => """{"id":102,"name":"Spirito","maxTurns":10,"note":"<FHD_SPIRIT_MARK:1>","traits":[]}""",
            115 => """{"id":115,"name":"Risonanza","maxTurns":15,"note":"<FHD_SPIRIT_REQUIRED_STATE:102>","traits":[]}""",
            _ => null,
        }));
        _project.WriteFile("data/Classes.json", Table(3, id => id == 1 ? """{"id":1,"name":"Reuef","note":"","params":[[0,10,11,12,13,14,15,16]],"expParams":[50,40,50,50],"traits":[],"learnings":[]}""" : null));
        _project.WriteFile("data/Weapons.json", Table(3, id => id == 1 ? """{"id":1,"name":"Spada","note":"","traits":[]}""" : null));
        WriteContract(withFingerprints: true);
    }

    private void WriteContract(bool withFingerprints)
    {
        var skills = RecordFingerprints.Map(File.ReadAllText(Path("data/Skills.json")));
        var states = RecordFingerprints.Map(File.ReadAllText(Path("data/States.json")));
        var records = new JsonArray
        {
            Record("Skills", 30, skills[30]), Record("Skills", 31, skills[31]),
            Record("States", 101, states[101]), Record("States", 102, states[102]), Record("States", 115, states[115]),
        };
        var contract = new JsonObject
        {
            ["schema"] = "fhd.combat-authoring", ["schemaVersion"] = 1, ["contractVersion"] = "1.1.0",
            ["scope"] = new JsonObject { ["classIds"] = new JsonArray(1), ["abilitySkillIds"] = new JsonArray(31), ["stateIds"] = new JsonArray(101, 102, 115) },
            ["tags"] = new JsonArray(), ["absKeys"] = new JsonArray(), ["precedence"] = new JsonArray(),
            ["baselines"] = new JsonArray(new JsonObject { ["skillId"] = 31, ["name"] = "PAB.T" }),
            ["baselineDependencies"] = new JsonArray(new JsonObject { ["skillId"] = 30, ["reason"] = "modello tecnico", ["consumer"] = "test" }),
            ["baselineRecords"] = withFingerprints ? records : new JsonArray(),
        };
        _project.WriteFile(CombatContract.RelativePath, contract.ToJsonString());

        static JsonObject Record(string file, int id, string print) => new()
        {
            ["file"] = file, ["id"] = id, ["baselines"] = new JsonArray("PAB.T"), ["fingerprint"] = print,
        };
    }

    /// <summary>Tabella RPG Maker: una riga per record, come i file veri di data/.</summary>
    private static string Table(int count, Func<int, string?> custom)
    {
        var builder = new StringBuilder("[\nnull");
        for (var id = 1; id <= count; id++)
        {
            var label = count > 100 ? "Stato" : "Abilità";
            builder.Append(",\n").Append(custom(id) ?? "{\"id\":" + id + ",\"name\":\"" + label + " " + id + "\",\"note\":\"\",\"mpCost\":0,\"maxTurns\":1,\"effects\":[],\"traits\":[],\"damage\":{\"type\":0,\"formula\":\"0\",\"elementId\":0,\"critical\":false,\"variance\":0}}");
        }
        return builder.Append("\n]").ToString();
    }

    private sealed class FakeRpgMaker : IRpgMakerProcessProvider
    {
        public bool Running { get; set; }

        public bool IsRpgMakerRunning() => Running;
    }

    private sealed class FaultAt(int index, Action action) : ICombatSaveFault
    {
        public Task BeforeWriteAsync(int current, string path)
        {
            if (current == index) action();
            return Task.CompletedTask;
        }
    }
}
