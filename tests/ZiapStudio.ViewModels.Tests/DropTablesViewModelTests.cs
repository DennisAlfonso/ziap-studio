using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Services;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Drops;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class DropTablesViewModelTests
{
    private static DropTablesViewModel Model()
    {
        var doc = new DropTablesDocument { Snapshot = new DocumentSourceSnapshot(), PluginActive = true,
            Items = [new("item", 1, "Frammento"), new("item", 2, "Cassa", 20, true), new("item", 3, "Cassa nuova", 30, true)],
            Catalog = JsonNode.Parse("""
            {"schemaVersion":1,"synthChests":[{"itemId":2,"tableId":"base"}],"tables":[
            {"id":"base","extra":{"keep":42},"entries":[{"kind":"item","id":1,"amount":1,"variance":0,"weight":3},{"kind":"gold","amount":50,"variance":0,"weight":7}]}]}
            """)!.AsObject() };
        var fs = new FileSystemService(); var model = new DropTablesViewModel(doc, new DropTablesService(fs, new AtomicJsonFileWriter(fs))); model.InitializeSelection(); return model;
    }
    [Fact]
    public void SelectingChestsAndEditingSharedTablesKeepsOneUndoHistory()
    {
        var vm = Model(); Assert.Equal(2, vm.Chests.Count); Assert.False(vm.SelectChest(1)); Assert.Equal("30%", vm.Probability(0));
        vm.SetEntry(0, "weight", JsonValue.Create(7)); Assert.Equal("50%", vm.Probability(0)); Assert.True(vm.IsDirty);
        vm.SelectTable("base"); Assert.Equal(7, vm.SelectedTable!["entries"]![0]!["weight"]!.GetValue<int>());
        Assert.True(vm.Undo()); Assert.False(vm.IsDirty); Assert.True(vm.Redo()); Assert.Equal(42, vm.SelectedTable!["extra"]!["keep"]!.GetValue<int>());
    }
    [Fact]
    public void DedicatedChestTableStartsAsBlockedDraftAndCanBeCompleted()
    {
        var vm = Model(); Assert.True(vm.SelectChest(3)); Assert.Null(vm.SelectedTable); vm.CreateTable(); Assert.Contains(3, vm.BoundItemIds);
        Assert.DoesNotContain(vm.SelectedTableId!, vm.Analysis.UsableTableIds); Assert.DoesNotContain(vm.Analysis.Diagnostics, d => d.IsError);
        vm.AddEntry(); vm.SetTableField("enabled", JsonValue.Create(true)); Assert.Contains(vm.SelectedTableId!, vm.Analysis.UsableTableIds);
        vm.SetKind(0, "table"); Assert.Equal("base", vm.SelectedTable!["entries"]![0]!["tableId"]!.GetValue<string>());
        vm.RemoveEntry(0); Assert.Contains(vm.Analysis.Diagnostics, d => d.IsError); Assert.True(vm.Undo()); Assert.Contains(vm.SelectedTableId!, vm.Analysis.UsableTableIds);
    }
    [Fact]
    public async Task InvalidEnabledDraftIsBlockedBeforeFileWrite()
    {
        var vm = Model(); vm.SetEntry(0, "amount", JsonValue.Create(0)); Assert.Equal(DocumentSaveStatus.ValidationFailed, (await vm.SaveAsync()).Status);
        Assert.True(vm.Undo()); vm.SetDefaultText("Premio %icon %name"); Assert.True(vm.IsDirty); Assert.True(vm.Undo()); Assert.False(vm.IsDirty);
    }
}
