using System.Text.Json.Nodes;
using ZiapStudio.ViewModels;

namespace ZiapStudio.Views;

internal static class MapContextHost
{
    public static void Remember(MapContextEndpoint endpoint, JsonObject? view)
    {
        if (view?["sharedContext"] is JsonObject context && view["mapId"]?.GetValue<int>() == context["mapId"]?.GetValue<int>()) endpoint.PublishFromRenderer(context);
    }
    public static async Task<bool> HandleAsync(MapContextEndpoint endpoint, JsonObject message)
    {
        var type = message["type"]?.GetValue<string>();
        if (type == "mapContextApplied") { endpoint.Acknowledge(message["revision"]!.GetValue<int>()); return true; }
        if(type=="mapContextFocus")
        {
            if(message["context"] is JsonObject observed)endpoint.PublishFromRenderer(observed);
            endpoint.Focus(message["mapId"]!.GetValue<int>(),message["x"]!.GetValue<int>(),message["y"]!.GetValue<int>(),message["zoom"]!.GetValue<double>(),message["centerX"]?.GetValue<double>(),message["centerY"]?.GetValue<double>());return true;
        }
        if (type is not ("mapContext" or "mapContextNavigate")) return false;
        if (message["context"] is not JsonObject context) throw new InvalidOperationException("Contesto della mappa mancante.");
        if (type == "mapContext") endpoint.PublishFromRenderer(context);
        else
        {
            if (endpoint.Incoming is not null) throw new InvalidOperationException("Attendi l’applicazione del contesto mappa corrente.");
            await endpoint.SwitchAsync(message["target"]!.GetValue<string>(), context);
        }
        return true;
    }
}
