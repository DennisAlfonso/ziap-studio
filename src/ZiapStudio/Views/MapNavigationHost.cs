using System.Text.Json.Nodes;
using ZiapStudio.Services;
using ZiapStudio.Services.Maps;

namespace ZiapStudio.Views;

internal static class MapNavigationHost
{
    public static bool Handles(JsonObject message)=>message["type"]?.GetValue<string>()=="mapNavigation";
    public static async Task<JsonObject> HandleAsync(string root,JsonObject message)
    {
        var response=new JsonObject{["type"]="mapNavigation",["requestId"]=message["requestId"]?.DeepClone(),["action"]=message["action"]?.DeepClone()};
        try
        {
            var service=new MapNavigationService(new FileSystemService());
            response["catalog"]=message["action"]?.GetValue<string>() switch{"load"=>await service.LoadAsync(root),"save"=>await service.SaveAsync(root,message),"delete"=>await service.SaveAsync(root,message,true),_=>throw new InvalidOperationException("Comando navigazione sconosciuto.")};
        }
        catch(Exception e){response["error"]=e.Message;}
        return response;
    }
}
