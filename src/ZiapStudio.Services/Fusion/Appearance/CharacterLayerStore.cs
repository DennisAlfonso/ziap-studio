using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.ProjectSafety;

namespace ZiapStudio.Services.Fusion.Appearance;

/// <summary>A layer of a source file with the rule chosen for it.</summary>
public sealed record SourceLayer(int Source, AsepriteLayer Layer, LayerRule Rule);

/// <summary>An Aseprite file listed in the manifest; <see cref="File"/> is null when it cannot be read.</summary>
public sealed record AsepriteSource(string Path, AsepriteFile? File, string? Error);

/// <summary>Reads the manifest and the artist's files; writes only the manifest.</summary>
public sealed class CharacterLayerStore(
    FileSystemService fileSystem, AtomicJsonFileWriter writer, ProjectWriteCoordinator? coordinator = null)
{
    private const string Charset = "img/charactersAA/Yato";
    private const long MaxSourceBytes = 64 * 1024 * 1024;

    public async Task<(CharacterLayerManifest Manifest, DocumentSourceSnapshot? Snapshot)> LoadAsync(
        string projectPath, CancellationToken ct = default)
    {
        var path = ManifestPath(projectPath);
        if (!fileSystem.FileExists(path)) return (new CharacterLayerManifest(), null);
        var bytes = await fileSystem.ReadAllBytesAsync(path, ct);
        var root = JsonNode.Parse(bytes) as JsonObject ?? throw new JsonException("Il file degli aspetti deve essere un oggetto JSON.");
        return (CharacterLayerManifest.Parse(root), Snapshot(path, bytes));
    }

    public async Task<AsepriteSource> ReadSourceAsync(string projectPath, string source, CancellationToken ct = default)
    {
        try
        {
            var path = System.IO.Path.GetFullPath(source, projectPath);
            if (!fileSystem.FileExists(path)) return new(source, null, "File non trovato.");
            if (new FileInfo(path).Length > MaxSourceBytes) return new(source, null, "File troppo grande.");
            var bytes = await fileSystem.ReadAllBytesAsync(path, ct);
            return new(source, await Task.Run(() => AsepriteReader.Read(bytes), ct), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return new(source, null, e.Message);
        }
    }

    /// <summary>Relative to the project when possible, so the manifest survives moving the folders together.</summary>
    public static string SourcePath(string projectPath, string file) =>
        System.IO.Path.GetRelativePath(projectPath, file).Replace('\\', '/');

    public async Task<(DocumentSaveResult Result, DocumentSourceSnapshot? Snapshot)> SaveAsync(
        string projectPath, CharacterLayerManifest manifest, DocumentSourceSnapshot? loaded, CancellationToken ct = default)
    {
        var path = ManifestPath(projectPath);
        var bytes = Encoding.UTF8.GetBytes(manifest.ToJson().ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        try
        {
            if (loaded is null) await writer.WriteNewAsync(path, bytes, ct);
            else await writer.WriteAsync(path, bytes, loaded.ContentHash, ct);
            return (new() { Status = DocumentSaveStatus.Saved, Message = "File degli aspetti salvato." }, Snapshot(path, bytes));
        }
        catch (ExternalDocumentModificationException e)
        { return (new() { Status = DocumentSaveStatus.ExternalModification, Message = e.Message }, loaded); }
        catch (ProjectWriteException e)
        {
            return (new() { Status = e.Failure == ProjectWriteFailure.ExternalModification
                ? DocumentSaveStatus.ExternalModification : DocumentSaveStatus.Failed, Message = e.Message }, loaded);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { return (new() { Status = DocumentSaveStatus.Failed, Message = e.Message }, loaded); }
    }

    /// <summary>
    /// Writes the linked layers as the sheets the game loads and records them in the manifest, which is
    /// saved last so the game never lists a missing file. Artwork exported before and no longer linked is removed.
    /// </summary>
    public async Task<(DocumentSaveResult Result, DocumentSourceSnapshot? Snapshot)> ExportAsync(
        string projectPath, CharacterLayerManifest manifest, IReadOnlyList<SourceLayer> parts,
        DocumentSourceSnapshot? loaded, CancellationToken ct = default,
        IReadOnlyList<AsepriteSource>? attackSources = null)
    {
        try
        {
            var body = parts.FirstOrDefault(part => part.Rule.Use == LayerUse.Body);
            var drawn = parts.Where(part => part.Rule.IsDrawn)
                .OrderBy(part => part.Source).ThenBy(part => part.Layer.Order).ToArray();
            if (drawn.Length == 0) return (Failed("Nessun livello collegato: non c'è nulla da esportare."), loaded);

            var layers = new List<ExportedLayer>();
            var files = new List<(string Path, byte[] Bytes)>();
            foreach (var part in drawn)
            {
                var name = part.Rule.Name.Length > 0 ? part.Rule.Name : part.Layer.Path;
                var id = LayerRules.Slug(name);
                if (id.Length == 0) return (Failed($"«{name}» non dà un nome di cartella valido: cambia il nome nel gioco."), loaded);
                if (layers.Any(layer => layer.Id == id))
                    return (Failed($"Due livelli si esportano come «{id}»: dai loro nomi diversi."), loaded);
                if (part.Rule.Use != LayerUse.Always && part.Rule.When.Count == 0)
                    return (Failed($"«{part.Layer.Path}» non ha nessuna situazione in «Quando»: non si vedrebbe mai."), loaded);
                if (part.Layer.Sheet.Width != 480 || part.Layer.Sheet.Height != 384)
                    return (Failed($"«{part.Layer.Path}» non è 96×96: il gioco non può caricarlo."), loaded);
                var below = body is not null && (part.Source, part.Layer.Order).CompareTo((body.Source, body.Layer.Order)) < 0;
                layers.Add(new(id, layers.Count + 1, below, part.Rule with { Name = id }));
                files.Add((SheetPath(projectPath, id), PngWriter.Write(part.Layer.Sheet)));
            }

            if (body is not null)
            {
                if (Body(body.Layer.Sheet) is not { } cropped)
                    return (Failed($"«{body.Layer.Path}» esce dalla cella 50×60 del corpo: non posso scrivere Move.png."), loaded);
                files.Add((System.IO.Path.GetFullPath($"{Charset}/Move.png", projectPath), PngWriter.Write(cropped)));
            }

            var attacks = new List<ExportedAttack>();
            foreach (var animation in manifest.Animations.Where(a => a.Moves.Count > 0))
            {
                var file = attackSources?.FirstOrDefault(s => s.Path == animation.Source)?.File;
                var clip = file is null ? null : AttackClip.Of(animation.Source, file).FirstOrDefault(c => c.Tag == animation.Tag);
                if (file is null || clip is null)
                    return (Failed($"Animazione «{animation.Tag}» non trovata in {animation.Source}: rileggi i file o toglila dalle mosse."), loaded);
                var id = LayerRules.Slug($"{System.IO.Path.GetFileNameWithoutExtension(animation.Source)}-{animation.Tag}");
                if (attacks.Any(a => a.Id == id)) return (Failed($"Due animazioni si esportano come «{id}»."), loaded);
                var moving = animation.Sheet(file, clip, AttackAnimation.Always);
                if (moving is null) return (Failed($"«{animation.Tag}» non ha nessun livello da mostrare sempre."), loaded);
                var standing = animation.Sheet(file, clip, AttackAnimation.StandingOnly);
                files.Add((AttackPath(projectPath, id, "busto"), PngWriter.Write(moving)));
                if (standing is not null) files.Add((AttackPath(projectPath, id, "fermo"), PngWriter.Write(standing)));
                attacks.Add(new(id, animation.Moves, animation.Legs, clip.Frames, clip.Updates, standing is not null));
            }

            var stale = manifest.Export.Layers.Select(layer => layer.Id).Except(layers.Select(layer => layer.Id)).ToArray();
            foreach (var (path, bytes) in files) await WriteSheetAsync(projectPath, path, bytes, ct);
            var previous = manifest.Export;
            var staleAttacks = manifest.Export.Attacks.Select(a => a.Id).Except(attacks.Select(a => a.Id)).ToArray();
            manifest.Export = new(layers) { Attacks = attacks };
            var saved = await SaveAsync(projectPath, manifest, loaded, ct);
            if (saved.Result.Status != DocumentSaveStatus.Saved)
            {
                manifest.Export = previous;
                return saved;
            }
            foreach (var id in stale)
            {
                var path = SheetPath(projectPath, id);
                if (!System.IO.File.Exists(path)) continue;
                System.IO.File.Delete(path);
                // Leave no empty folders behind in the game.
                for (var folder = System.IO.Path.GetDirectoryName(path)!;
                     !folder.EndsWith("Layers", StringComparison.Ordinal) && !Directory.EnumerateFileSystemEntries(folder).Any();
                     folder = System.IO.Path.GetDirectoryName(folder)!)
                    Directory.Delete(folder);
            }
            foreach (var id in staleAttacks)
            {
                foreach (var name in new[] { "busto", "fermo" })
                    if (System.IO.File.Exists(AttackPath(projectPath, id, name))) System.IO.File.Delete(AttackPath(projectPath, id, name));
                var folder = System.IO.Path.GetDirectoryName(AttackPath(projectPath, id, "busto"))!;
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
            var animations = attacks.Count == 0 ? "" : $" e {attacks.Count} animazioni d'attacco";
            return (new() { Status = DocumentSaveStatus.Saved, Message = $"Esportati {layers.Count} layer{animations} nel gioco." }, saved.Snapshot);
        }
        catch (ProjectWriteException e) { return (Failed(e.Message), loaded); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        { return (Failed(e.Message), loaded); }

        static DocumentSaveResult Failed(string message) => new() { Status = DocumentSaveStatus.Failed, Message = message };
    }

    /// <summary>The official 50×60 body cells sit at (23, 18) of the 96×96 drawing canvas.</summary>
    private static AppearanceBitmap? Body(AppearanceBitmap sheet)
    {
        if (sheet.Width != 480 || sheet.Height != 384) return null;
        var pixels = new byte[250 * 240 * 4];
        for (var y = 0; y < sheet.Height; y++)
        for (var x = 0; x < sheet.Width; x++)
        {
            var source = (y * sheet.Width + x) * 4;
            if (sheet.Pixels[source + 3] == 0) continue;
            int cellX = x % 96 - 23, cellY = y % 96 - 18;
            if (cellX is < 0 or >= 50 || cellY is < 0 or >= 60) return null;
            sheet.Pixels.AsSpan(source, 4).CopyTo(pixels.AsSpan(((y / 96 * 60 + cellY) * 250 + x / 96 * 50 + cellX) * 4));
        }
        return new(pixels, 250, 240);
    }

    public static string AttackPath(string projectPath, string attackId, string sheet) => System.IO.Path.GetFullPath(
        $"{Charset}/Attacks/{attackId}/{sheet}.png", projectPath);

    public static string SheetPath(string projectPath, string layerId) => System.IO.Path.GetFullPath(
        $"{Charset}/Layers/{layerId}/Move.png", projectPath);

    private async Task WriteSheetAsync(string projectPath, string path, byte[] bytes, CancellationToken ct)
    {
        var exists = fileSystem.FileExists(path);
        var current = exists ? await fileSystem.ReadAllBytesAsync(path, ct) : null;
        if (current is not null && current.AsSpan().SequenceEqual(bytes)) return;
        if (coordinator is null)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            await System.IO.File.WriteAllBytesAsync(path, bytes, ct);
            return;
        }
        await coordinator.WriteAsync(new ProjectWriteRequest
        {
            ProjectRoot = projectPath, TargetPath = path, Contents = bytes, ValidateJson = false,
            Operation = exists ? ProjectWriteOperation.ReplaceExisting : ProjectWriteOperation.CreateNew,
            ExpectedContentHash = current is null ? null : Convert.ToHexString(SHA256.HashData(current)),
        }, ct);
    }

    private static string ManifestPath(string projectPath) => System.IO.Path.Combine(
        projectPath, CharacterLayerManifest.RelativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    private DocumentSourceSnapshot Snapshot(string path, byte[] bytes) => new()
    {
        SourcePath = path, ContentHash = Convert.ToHexString(SHA256.HashData(bytes)), Length = bytes.Length,
        LoadedAtUtc = DateTimeOffset.UtcNow, LastWriteTimeUtc = fileSystem.GetLastWriteTimeUtc(path),
    };
}
