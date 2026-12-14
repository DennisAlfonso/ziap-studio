using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services;
using ZiapStudio.Services.Maps;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class MapLinksViewModelTests
{
    [Fact]
    public async Task ContextualCommonTransferCanOpenRootEventOrActualCommonCommand()
    {
        var doc = new MapLinksWorkspaceDocument { ProjectPath = ".", SourceHashes = new Dictionary<string, string>(), Catalog = new() { ["links"] = new JsonArray(new JsonObject {
            ["id"] = "nested", ["sourceMapId"] = 2, ["eventId"] = 42, ["page"] = 3, ["commonEventId"] = 5, ["commandIndex"] = 7 }) } };
        var model = new MapLinksDocumentViewModel(doc, new(new FileSystemService())); var routes = new List<string>(); model.Navigate = uri => { routes.Add(uri); return Task.CompletedTask; };
        await model.OpenEventAsync("nested", true); await model.OpenEventAsync("nested", false);
        Assert.Equal(["fusionstory://workspace/map/2/event/42/page/3/command/0", "fusionstory://workspace/common/5/command/7"], routes);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CommitAsync("expired"));
    }
}
