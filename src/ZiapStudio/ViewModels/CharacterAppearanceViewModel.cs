using System.ComponentModel;
using System.Text.Json;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Appearance;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Fusion.Appearance;

namespace ZiapStudio.ViewModels;

/// <summary>
/// One open tab: preview choices (never saved) and the pending content of the layer manifest.
/// </summary>
public sealed partial class CharacterAppearanceViewModel : INotifyPropertyChanged
{
    private readonly string _projectPath;
    private readonly CharacterLayerStore _store;
    private readonly List<AsepriteSource> _sources = [];
    private readonly List<AsepriteSource> _attackSources = [];
    private CharacterLayerManifest _manifest = new();
    private string _saved = "";

    public CharacterAppearanceViewModel(CharacterAppearanceDocument document, string projectPath, CharacterLayerStore store)
    {
        _projectPath = projectPath;
        _store = store;
        Catalog = document.Catalog;
        // Start from what exists, so the first preview is not an empty character.
        var sword = Catalog.Weapons.FirstOrDefault(weapon => weapon.Id == 1) ?? Catalog.Weapons.FirstOrDefault();
        var second = Catalog.Weapons.FirstOrDefault(weapon => weapon != sword && weapon.Subtype == "sword");
        Selection = new AppearanceSelection(sword, second);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CharacterAppearanceCatalog Catalog { get; }
    public AppearanceSelection Selection { get; set; }
    public DocumentSourceSnapshot? Snapshot { get; private set; }
    public string? LoadError { get; private set; }
    public IReadOnlyList<AsepriteSource> Sources => _sources;
    public CharacterLayerExport Export => _manifest.Export;
    /// <summary>Lets the host keep its write guard aware of the manifest this tab rewrites.</summary>
    public Action<DocumentSourceSnapshot>? Written { get; set; }
    public string SheetPath(string layerId) => CharacterLayerStore.SheetPath(_projectPath, layerId);
    public bool IsDirty => LoadError is null && Serialize() != _saved;

    public async Task LoadAsync()
    {
        try
        {
            (_manifest, Snapshot) = await _store.LoadAsync(_projectPath);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Never overwrite a file that could not be read.
            LoadError = $"{CharacterLayerManifest.RelativePath} non leggibile: {e.Message}";
            return;
        }
        _saved = Serialize();
        await ReloadSourcesAsync();
    }

    public async Task ReloadSourcesAsync()
    {
        var read = new List<AsepriteSource>();
        foreach (var source in _manifest.Sources) read.Add(await _store.ReadSourceAsync(_projectPath, source));
        _sources.Clear();
        _sources.AddRange(read);
        var attacks = new List<AsepriteSource>();
        foreach (var source in _manifest.AttackSources) attacks.Add(await _store.ReadSourceAsync(_projectPath, source));
        _attackSources.Clear();
        _attackSources.AddRange(attacks);
    }

    public async Task AddSourceAsync(string file)
    {
        var source = CharacterLayerStore.SourcePath(_projectPath, file);
        if (_manifest.Sources.Contains(source, StringComparer.OrdinalIgnoreCase)) return;
        _sources.Add(await _store.ReadSourceAsync(_projectPath, source));
        _manifest.Sources.Add(source);
        Changed();
    }

    public async Task AddAttackSourceAsync(string file)
    {
        var source = CharacterLayerStore.SourcePath(_projectPath, file);
        if (_manifest.AttackSources.Contains(source, StringComparer.OrdinalIgnoreCase)) return;
        _attackSources.Add(await _store.ReadSourceAsync(_projectPath, source));
        _manifest.AttackSources.Add(source);
        Changed();
    }

    public void RemoveAttackSource(string source)
    {
        _manifest.AttackSources.Remove(source);
        _attackSources.RemoveAll(item => item.Path == source);
        _manifest.Animations.RemoveAll(animation => animation.Source == source);
        Changed();
    }

    /// <summary>Gives each move the clip, or none; a move has one animation, a clip can serve many.</summary>
    public void Assign(IReadOnlyList<string> moves, string clipKey)
    {
        for (var i = 0; i < _manifest.Animations.Count; i++)
        {
            var animation = _manifest.Animations[i];
            _manifest.Animations[i] = animation with { Moves = animation.Moves.Except(moves).ToArray() };
        }
        if (Clips().FirstOrDefault(c => c.Clip.Key == clipKey) is { Clip: { } clip, File: { } file })
        {
            var index = _manifest.Animations.FindIndex(a => a.Key == clipKey);
            if (index < 0)
            {
                // A layer named like legs starts as the standing pose; every choice can be changed.
                var roles = file.Layers.Where(l => l.Path.Contains("gambe", StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(l => l.Path, _ => AttackAnimation.StandingOnly);
                _manifest.Animations.Add(new AttackAnimation(clip.Source, clip.Tag) { Layers = roles });
                index = _manifest.Animations.Count - 1;
            }
            var chosen = _manifest.Animations[index];
            _manifest.Animations[index] = chosen with { Moves = chosen.Moves.Union(moves).ToArray() };
        }
        _manifest.Animations.RemoveAll(a => a.Moves.Count == 0);
        Changed();
    }

    public void SetAnimation(string clipKey, int? legs, string? layer, string? role)
    {
        var index = _manifest.Animations.FindIndex(a => a.Key == clipKey);
        if (index < 0) return;
        var animation = _manifest.Animations[index];
        if (legs is { } height) animation = animation with { Legs = Math.Clamp(height, 0, 40) };
        if (layer is not null && role is not null)
            animation = animation with { Layers = new Dictionary<string, string>(animation.Layers) { [layer] = role } };
        _manifest.Animations[index] = animation;
        Changed();
    }

    public IEnumerable<(AttackClip Clip, AsepriteFile File)> Clips() => _attackSources.Where(s => s.File is not null)
        .SelectMany(s => AttackClip.Of(s.Path, s.File!).Select(clip => (clip, s.File!)));

    public void RemoveSource(string source)
    {
        _manifest.Sources.Remove(source);
        _sources.RemoveAll(item => item.Path == source);
        foreach (var key in _manifest.Layers.Keys.Where(key => key.StartsWith(source + "|", StringComparison.Ordinal)).ToArray())
            _manifest.Layers.Remove(key);
        Changed();
    }

    public LayerRule Rule(string source, string layer) =>
        _manifest.Layers.GetValueOrDefault(CharacterLayerManifest.Key(source, layer)) ?? new(LayerUse.Unassigned);

    public void SetRule(string source, string layer, LayerRule rule)
    {
        var key = CharacterLayerManifest.Key(source, layer);
        if (rule.Use == LayerUse.Unassigned) _manifest.Layers.Remove(key);
        else _manifest.Layers[key] = rule;
        Changed();
    }

    public IReadOnlyList<SourceLayer> SourceLayers() => _sources.SelectMany((source, index) =>
        (source.File?.Layers ?? []).Select(layer => new SourceLayer(index, layer, Rule(source.Path, layer.Path)))).ToArray();

    /// <summary>The drawings as rules see them, each identified by file position and layer name.</summary>
    public IReadOnlyList<RuledLayer> Drawings() => SourceLayers()
        .Select(part => new RuledLayer($"{part.Source}|{part.Layer.Path}", part.Source, part.Layer.Order, part.Rule)).ToArray();

    /// <summary>Groups already in use, offered before a new one is typed.</summary>
    public IReadOnlyList<string> Groups() => _manifest.Layers.Values.Select(rule => rule.Group)
        .Where(group => group.Length > 0).Distinct().Order(StringComparer.Ordinal).ToArray();

    public async Task<DocumentSaveResult> SaveAsync()
    {
        if (LoadError is not null) return new() { Status = DocumentSaveStatus.Failed, Message = LoadError };
        var pending = Serialize();
        var (result, snapshot) = await _store.SaveAsync(_projectPath, _manifest, Snapshot);
        if (result.Status == DocumentSaveStatus.Saved)
        {
            Snapshot = snapshot;
            _saved = pending;
            if (snapshot is not null) Written?.Invoke(snapshot);
            Changed();
        }
        return result;
    }

    public async Task ExportAsync()
    {
        if (LoadError is not null) { Report(false, LoadError); return; }
        // Artwork just saved in Aseprite is what the artist expects to export.
        await ReloadSourcesAsync();
        var (result, snapshot) = await _store.ExportAsync(_projectPath, _manifest, SourceLayers(), Snapshot, attackSources: _attackSources);
        Report(result.Status == DocumentSaveStatus.Saved, result.Message ?? "");
        if (result.Status == DocumentSaveStatus.Saved && snapshot is not null)
        {
            Snapshot = snapshot;
            _saved = Serialize();
            Written?.Invoke(snapshot);
        }
        Changed();
    }

    private string Serialize() => _manifest.ToJson().ToJsonString();

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDirty)));
}
