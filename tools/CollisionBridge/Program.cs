using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Models;
using ZiapStudio.Services;
using ZiapStudio.Services.Collisions;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.ProjectSafety;

if (args.Length < 2 || args[0] is not ("install" or "publish" or "actor-body" or "revalidate")) throw new ArgumentException("Uso: install <progetto> <plugin.js> | publish <progetto> | actor-body <progetto> <actorId> <config.json> | revalidate <progetto>");
var root = Path.GetFullPath(args[1]);
var files = new FileSystemService(); var coordinator = new ProjectWriteCoordinator(files); coordinator.OpenProject(root);
if (args[0] == "install")
{
    if (args.Length != 3) throw new ArgumentException("Indicare il sorgente del bridge.");
    await new CollisionRuntimeService(files, coordinator).InstallAsync(root, await File.ReadAllBytesAsync(args[2]));
    Console.WriteLine("Bridge installato. I dati runtime esistenti sono conservati.");
}
else
{
    var project = new ZiapProject { Id = "collision-bridge", Name = "Fusion", Path = root, ProjectType = KnownProjectTypes.RpgMakerMz };
    var service = new CollisionWorkspaceService(files, new(files), new AtomicJsonFileWriter(files, coordinator));
    var descriptor = (await new CollisionIntegrationProvider(files).GetDocumentsAsync(project)).Single();
    var document = await service.LoadAsync(project, descriptor); var draft = await service.LoadDraftAsync(document);
    if(args[0]=="revalidate")
    {
        var plan=await service.ReviewSourcesAsync(document,draft,null);
        Console.WriteLine(JsonSerializer.Serialize(new{plan.Changes,plan.ArchivedItems}));
        var backup=await service.CommitRevalidationAsync(draft,plan);document=plan.Workspace;
        Console.WriteLine("Bozza riallineata; copia precedente: "+backup);
    }
    if (args[0] == "actor-body")
    {
        if (args.Length != 4 || !int.TryParse(args[2],out var actorId) || actorId<1) throw new ArgumentException("Indicare attore e JSON con il corpo fisico.");
        var actors=JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root,"data","Actors.json")))!.AsArray();
        if(actorId>=actors.Count||actors[actorId] is null) throw new InvalidOperationException("Attore mancante.");
        draft.ApplyActor(actorId,JsonNode.Parse(await File.ReadAllTextAsync(args[3]))!.AsObject(),draft.Revision);
        var saved=await service.SaveDraftAsync(document,draft);
        if(saved.Status is not (DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges)) throw new InvalidOperationException(saved.Message);
    }
    var result = await service.PublishDraftAsync(document, draft); Console.WriteLine(JsonSerializer.Serialize(new { result.Status, result.Message }));
    if (result.Status is not (DocumentSaveStatus.Saved or DocumentSaveStatus.NoChanges)) Environment.ExitCode = 1;
}
