namespace ZiapStudio.ViewModels;

/// <summary>Un risultato della ricerca nell'explorer: la voce e dove si trova.</summary>
public sealed record ExplorerHit(ProjectExplorerItemViewModel Item, string Context);
