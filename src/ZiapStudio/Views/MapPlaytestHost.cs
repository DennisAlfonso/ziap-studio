using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Views;

internal static class MapPlaytestHost
{
    public static bool Handles(JsonObject message) => message["type"]?.GetValue<string>() == "mapPlaytest";
    public static async Task<JsonObject> HandleAsync(string root, JsonObject message, Func<int, Task<MapPlaytestScene>> scene)
    {
        var service = new MapPlaytestService();
        try
        {
            var action = message["action"]?.GetValue<string>();
            JsonObject response = new() { ["type"] = "mapPlaytest", ["action"] = action };
            if (action == "load") response["catalog"] = await service.LoadAsync(root);
            else if (action is "save" or "delete") response["catalog"] = await service.SavePresetAsync(root, message, action == "delete");
            else if (action == "launch") response["folder"] = await service.LaunchAsync(root, message, await scene(message["mapId"]!.GetValue<int>()), Path.Combine(AppContext.BaseDirectory, "Assets"));
            else throw new InvalidOperationException("Comando di prova sconosciuto.");
            return response;
        }
        catch (Exception e) { return new() { ["type"] = "mapPlaytest", ["error"] = e.Message }; }
    }
}
