using System.Text.Json.Nodes;
using ZiapStudio.Services;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Views;

internal static class RegionRegistryHost
{
    public static bool Handles(JsonObject message) => message["type"]?.GetValue<string>() == "regionRegistry";
    public static async Task<JsonObject> HandleAsync(string root, JsonObject message)
    {
        var response = new JsonObject { ["type"] = "regionRegistry", ["action"] = message["action"]?.DeepClone(), ["requestId"] = message["requestId"]?.DeepClone() };
        try
        {
            var service = new RegionRegistryService(new FileSystemService());
            response["catalog"] = message["action"]?.GetValue<string>() switch
            {
                "load" => await service.LoadAsync(root),
                "save" => await service.SaveAsync(root, message),
                "remove" => await service.SaveAsync(root, message, remove: true),
                _ => throw new InvalidOperationException("Comando Regioni sconosciuto.")
            };
        }
        catch (Exception e) { response["error"] = e.Message; }
        return response;
    }
}
