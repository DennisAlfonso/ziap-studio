using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.ViewModels;

public sealed class MapContextEndpoint(string tool)
{
    private readonly Dictionary<int,JsonObject> _mapContexts=[];
    public string Tool { get; } = tool;
    public JsonObject? Current { get; private set; }
    public JsonObject? Incoming { get; private set; }
    public int Revision { get; private set; }
    public IReadOnlyList<string> AvailableTools { get; set; } = MapContextCoordinator.Resources.Keys.ToArray();
    public Func<int, bool>? CanAccept { get; set; }
    public Func<int, JsonObject?>? GetMapContext { get; set; }
    public Func<string, JsonObject, Task>? Navigate { get; set; }
    public event EventHandler? Received;
    public void Publish(JsonObject value) { Current=MapContextCoordinator.Normalize(value);_mapContexts[Current["mapId"]!.GetValue<int>()]=Current.DeepClone().AsObject(); }
    public bool PublishFromRenderer(JsonObject value) { if (Incoming is not null) return false; Publish(value); return true; }
    public void Receive(JsonObject value)
    {
        var normalized = MapContextCoordinator.Normalize(value);
        if (CanAccept?.Invoke(normalized["mapId"]!.GetValue<int>()) == false) return;
        Current = normalized.DeepClone().AsObject(); Incoming = normalized; Revision++; Received?.Invoke(this, EventArgs.Empty);
        _mapContexts[normalized["mapId"]!.GetValue<int>()]=normalized.DeepClone().AsObject();
    }
    public void Focus(int mapId,int x,int y,double zoom,double? centerX=null,double? centerY=null)
    {
        if(Incoming is not null)throw new InvalidOperationException("Attendi l’applicazione del contesto mappa corrente.");
        if(CanAccept?.Invoke(mapId)==false)throw new InvalidOperationException("La mappa non è disponibile in questo strumento.");
        var source=Current?["mapId"]?.GetValue<int>()==mapId?Current:_mapContexts.GetValueOrDefault(mapId)??GetMapContext?.Invoke(mapId);
        Receive(MapContextCoordinator.AtPoint(source,mapId,x,y,zoom,centerX,centerY));
    }
    public object? Envelope => Incoming is null ? null : new { revision = Revision, context = Incoming };
    public void Acknowledge(int revision) { if (revision == Revision) Incoming = null; }
    public async Task SwitchAsync(string target, JsonObject context)
    {
        if (!MapContextCoordinator.Resources.ContainsKey(target) || !AvailableTools.Contains(target)) throw new InvalidOperationException("Questo strumento non è disponibile nel progetto.");
        Publish(context); if (Navigate is not null) await Navigate(target, Current!);
    }
}
