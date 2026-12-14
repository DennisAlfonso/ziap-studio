using System.Text.Json.Nodes;
using ZiapStudio.Services.Maps;
using ZiapStudio.ViewModels;

namespace ZiapStudio.ViewModels.Tests;

public sealed class MapContextEndpointTests
{
    [Fact]
    public void FocusingBookmarksKeepsPerMapScenariosAndUsesTheIncomingRevisionProtocol()
    {
        var endpoint=new MapContextEndpoint("drawing"){CanAccept=id=>id is 1 or 91};
        endpoint.Publish(new JsonObject{["schema"]=MapContextCoordinator.Schema,["mapId"]=1,["centerX"]=4.5,["centerY"]=5.5,["focusX"]=4.5,["focusY"]=5.5,["zoom"]=1,["scenario"]=new JsonObject{["switches"]=new JsonObject{["1"]=false},["variables"]=new JsonObject{["2"]=0}}});
        endpoint.Focus(91,158,199,.5);Assert.Equal(91,endpoint.Current!["mapId"]!.GetValue<int>());Assert.Null(endpoint.Current["scenario"]);Assert.NotNull(endpoint.Incoming);Assert.Throws<InvalidOperationException>(()=>endpoint.Focus(1,3,4,1));
        endpoint.Acknowledge(endpoint.Revision);endpoint.Focus(1,3,4,1.35);Assert.Equal(3.5,endpoint.Current["focusX"]!.GetValue<double>());Assert.Equal(4.5,endpoint.Current["centerY"]!.GetValue<double>());
        Assert.False(endpoint.Current["scenario"]!["switches"]!["1"]!.GetValue<bool>());Assert.Equal("0",endpoint.Current["scenario"]!["variables"]!["2"]!.ToJsonString());
        endpoint.Acknowledge(endpoint.Revision);Assert.Throws<InvalidOperationException>(()=>endpoint.Focus(2,0,0,1));Assert.Throws<InvalidOperationException>(()=>endpoint.Focus(1,-1,0,1));
    }
    [Fact]
    public async Task LatestIncomingContextWinsAndUnavailableMapsOrToolsAreRejected()
    {
        JsonObject Context(int id) => new() { ["schema"] = MapContextCoordinator.Schema, ["mapId"] = id, ["centerX"] = 12.5, ["centerY"] = 8.5, ["focusX"] = 12.5, ["focusY"] = 8.5, ["zoom"] = 1.5 };
        var endpoint=new MapContextEndpoint("drawing") { CanAccept=id=>id is 1 or 2, AvailableTools=["drawing","story"] };var deliveries=0;endpoint.Received+=(_,_)=>deliveries++;
        endpoint.Receive(Context(1));endpoint.Receive(Context(2));endpoint.Receive(Context(3));Assert.Equal(2,deliveries);Assert.Equal(2,endpoint.Revision);Assert.Equal(2,endpoint.Incoming!["mapId"]!.GetValue<int>());
        Assert.False(endpoint.PublishFromRenderer(Context(1)));Assert.Equal(2,endpoint.Current!["mapId"]!.GetValue<int>());
        endpoint.Acknowledge(1);Assert.NotNull(endpoint.Envelope);endpoint.Acknowledge(2);Assert.Null(endpoint.Envelope);Assert.Equal(2,endpoint.Current!["mapId"]!.GetValue<int>());
        var target="";endpoint.Navigate=(tool,ctx)=>{target=tool;Assert.Equal(2,ctx["mapId"]!.GetValue<int>());return Task.CompletedTask;};
        await endpoint.SwitchAsync("story",endpoint.Current!);Assert.Equal("story",target);await Assert.ThrowsAsync<InvalidOperationException>(()=>endpoint.SwitchAsync("lighting",endpoint.Current!));
    }
}
