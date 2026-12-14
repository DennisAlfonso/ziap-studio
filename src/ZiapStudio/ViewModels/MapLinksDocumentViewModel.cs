using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.ViewModels;

public sealed class MapLinksDocumentViewModel(MapLinksWorkspaceDocument document, MapLinksService service)
{
    private MapReturnProposal? _proposal;
    public MapLinksWorkspaceDocument Document { get; private set; } = document;
    public JsonObject? ViewState { get; set; }
    public Func<string, Task>? Navigate { get; set; }
    public async Task RefreshAsync() { _proposal = null; Document = await service.LoadAsync(Document.ProjectPath, Document.Descriptor); }
    public Task<JsonObject> MapAsync(int id) => service.MapAsync(Document, id);
    public async Task RevalidateAsync() { _proposal = null; await service.RevalidateAsync(Document); }
    public async Task<object> PrepareAsync(string linkId, JsonObject request)
    {
        _proposal = null; _proposal = await service.PrepareReturnAsync(Document, linkId, request);
        return new { token = _proposal.Token, mapId = _proposal.MapId, eventId = _proposal.EventId, nativeEvent = _proposal.Event };
    }
    public async Task<object> CommitAsync(string token)
    {
        if (_proposal is null || _proposal.Token != token) throw new InvalidOperationException("Anteprima scaduta: prepara nuovamente il ritorno.");
        var result = new { mapId = _proposal.MapId, eventId = _proposal.EventId };
        await service.CommitReturnAsync(Document, _proposal); _proposal = null; await RefreshAsync(); return result;
    }
    public async Task OpenEventAsync(string id, bool rootEvent)
    {
        var link = Document.Catalog["links"]!.AsArray().FirstOrDefault(l => l?["id"]?.GetValue<string>() == id) ?? throw new InvalidOperationException("Collegamento non trovato.");
        var common = link["commonEventId"]!.GetValue<int>(); var map = link["sourceMapId"]!.GetValue<int>(); var evt = link["eventId"]!.GetValue<int>(); var page = link["page"]!.GetValue<int>(); var command = link["commandIndex"]!.GetValue<int>();
        var path = rootEvent && map == 0 ? $"common/{evt}/command/0" : common > 0 && !rootEvent ? $"common/{common}/command/{command}" : $"map/{map}/event/{evt}/page/{page}/command/{(rootEvent && common > 0 ? 0 : command)}";
        if (Navigate is not null) await Navigate("fusionstory://workspace/" + path);
    }
}
