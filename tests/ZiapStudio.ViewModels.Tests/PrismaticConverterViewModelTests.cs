using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Prismatic;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class PrismaticConverterViewModelTests
{
    private static PrismaticConverterViewModel Model()
    {
        var doc = new PrismaticConverterDocument { Snapshot = new DocumentSourceSnapshot(), Items = [new("item", 1, "Materiale"), new("item", 2, "Risultato")], SwitchCount = 3, VariableCount = 3,
            Catalog = JsonNode.Parse("""
            {"schemaVersion":1,"settings":{"maxBatch":99,"allowKeyItems":false},"categories":[{"id":"base"}],"ingredientGroups":[],
            "recipes":[{"id":"r","categoryIds":["base"],"results":[{"kind":"item","id":2,"quantity":1}],"ingredients":[{"item":{"kind":"item","id":1},"quantity":1}],"goldCost":0,
            "unlockWhen":true,"unlockMode":"dynamic","lockedPresentation":"visible","extra":{"keep":42}}]}
            """)!.AsObject() };
        var fs = new FileSystemService(); return new(doc, new PrismaticConverterService(fs, new AtomicJsonFileWriter(fs)));
    }
    [Fact]
    public void GuidedEditUndoRedoPreservesUnknownData()
    {
        var model = Model(); model.Set("goldCost", JsonValue.Create(10)); Assert.True(model.IsDirty); Assert.True(model.CanUndo);
        Assert.Equal(10, model.Selected!["goldCost"]!.GetValue<int>()); Assert.True(model.Undo()); Assert.False(model.IsDirty);
        Assert.True(model.Redo()); Assert.Equal(42, model.Selected!["extra"]!["keep"]!.GetValue<int>());
    }
    [Fact]
    public async Task InvalidConditionDraftSurvivesSelectionAndBlocksSave()
    {
        var model = Model(); model.SetJson("unlockWhen", "{incomplete"); Assert.True(model.IsDirty);
        model.Select("categories"); model.Select("recipes"); Assert.Equal("{incomplete", model.JsonDraft("unlockWhen"));
        Assert.Equal(DocumentSaveStatus.ValidationFailed, (await model.SaveAsync()).Status);
        model.SetJson("unlockWhen", "true"); Assert.False(model.IsDirty);
    }
    [Fact]
    public void AddAndRemoveWorkAcrossSectionsWithSharedHistory()
    {
        var model = Model(); model.Select("categories"); model.Add(); Assert.Equal(2, model.Working["categories"]!.AsArray().Count);
        model.Remove(); Assert.Single(model.Working["categories"]!.AsArray()); Assert.True(model.Undo()); Assert.Equal(2, model.Working["categories"]!.AsArray().Count);
    }
}
