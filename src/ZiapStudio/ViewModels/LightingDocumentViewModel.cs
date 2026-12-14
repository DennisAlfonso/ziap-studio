using System.ComponentModel;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Lighting;
using ZiapStudio.Services.Editing;
using ZiapStudio.Services.Lighting;

namespace ZiapStudio.ViewModels;

public sealed class LightingDocumentViewModel(LightingWorkspaceDocument document, LightingWorkspaceService service) : INotifyPropertyChanged
{
    private readonly Dictionary<int, LightingMapSession> _sessions = [];
    public event PropertyChangedEventHandler? PropertyChanged;
    public LightingWorkspaceDocument Document { get; } = document;
    public LightingMapSession? SelectedMap { get; private set; }
    public MapContextEndpoint MapContext { get; } = new("lighting");
    public JsonObject? ViewState { get; set; }
    internal LightingLightCopy? LightClipboard { get; set; }
    internal string? LightClipboardToken { get; set; }
    public bool IsDetached { get; private set; }
    public bool IsClosing { get; private set; }
    public event EventHandler? ExternalSurfacesCloseRequested;
    public bool IsDirty => _sessions.Values.Any(s => s.IsDirty);
    public bool CanUndo => SelectedMap?.CanUndo == true;
    public bool CanRedo => SelectedMap?.CanRedo == true;
    public int Revision { get; private set; }
    public Func<Task<DocumentSaveResult?>>? SaveHandler { get; set; }
    public async Task<DocumentSaveResult?> SaveFromUiAsync() => SaveHandler is not null ? await SaveHandler() : await SaveAsync();

    public async Task SelectMapAsync(int id)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            session = await service.LoadMapAsync(Document, id);
            session.PropertyChanged += SessionChanged;
            _sessions.Add(id, session);
        }
        SelectedMap = session;
        Changed();
    }
    public bool Undo() => SelectedMap?.Undo() == true;
    public bool Redo() => SelectedMap?.Redo() == true;
    public Task<DocumentSaveResult> SaveAsync() => service.SaveAsync(Document, _sessions.Values.ToArray());
    internal void SetDetached(bool detached)
    {
        if(IsDetached==detached)return;
        IsDetached=detached;
        PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(IsDetached)));
    }
    public void ReturnExternalSurfaces() => ExternalSurfacesCloseRequested?.Invoke(this, EventArgs.Empty);

    public void CloseExternalSurfaces()
    {
        if(IsClosing)return;
        IsClosing=true;
        PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(IsClosing)));
        ExternalSurfacesCloseRequested?.Invoke(this,EventArgs.Empty);
    }
    private void SessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if(e.PropertyName is null)Changed();else PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    }
    private void Changed() { Revision++; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null)); }
}
