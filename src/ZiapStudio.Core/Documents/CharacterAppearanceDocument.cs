using ZiapStudio.Core.Fusion.Appearance;

namespace ZiapStudio.Core.Documents;

/// <summary>Read-only snapshot of a character's AnimaX body, equipment layers and weapons.</summary>
public sealed record CharacterAppearanceDocument : StudioDocument
{
    public required CharacterAppearanceCatalog Catalog { get; init; }
}
