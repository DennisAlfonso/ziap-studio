namespace ZiapStudio.Core.Fusion.Skills;

public enum FusionSkillCategory
{
    YatoHex,
    YatoClass,
    Weapon,
    Enemy,
    SkillTree,
    Other,
}

public enum FusionSkillReadiness
{
    // Le abilità fuori dal kit di Yato non hanno un contratto di completezza.
    NotApplicable,
    Placeholder,
    Draft,
    Complete,
}

public enum FusionSkillDiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

public static class FusionSkillCategoryText
{
    public static string For(FusionSkillCategory category) => category switch
    {
        FusionSkillCategory.YatoHex => "Yato · Hex",
        FusionSkillCategory.YatoClass => "Yato · Classe",
        FusionSkillCategory.Weapon => "Armi fisiche",
        FusionSkillCategory.Enemy => "Nemici",
        FusionSkillCategory.SkillTree => "Albero abilità",
        _ => "Altro",
    };
}

public sealed record FusionSkillField
{
    public required string Label { get; init; }
    public required string Value { get; init; }

    // Valore sorgente RPG Maker/notetag quando differisce da quello mostrato.
    public string? Raw { get; init; }
    public string? Hint { get; init; }

    public bool HasRaw => !string.IsNullOrWhiteSpace(Raw) && !string.Equals(Raw, Value, StringComparison.Ordinal);
    public bool HasHint => !string.IsNullOrWhiteSpace(Hint);
    public string RawText => HasRaw ? Raw! : string.Empty;
    public string HintText => Hint ?? string.Empty;
}

public sealed record FusionSkillFieldGroup
{
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public IReadOnlyList<FusionSkillField> Fields { get; init; } = [];

    public string SubtitleText => Subtitle ?? string.Empty;
    public bool HasSubtitle => !string.IsNullOrWhiteSpace(Subtitle);
}

public sealed record FusionSkillCheck
{
    public required string Label { get; init; }
    public required bool Passed { get; init; }
    public string? Details { get; init; }

    public string StatusGlyph => Passed ? "✓" : "✗";
    public string DetailsText => Details ?? string.Empty;
}

public sealed record FusionSkillReference
{
    public required string Kind { get; init; }
    public required int Id { get; init; }
    public required string Name { get; init; }
    public string? Details { get; init; }

    public string DisplayText => string.IsNullOrWhiteSpace(Details)
        ? $"{Kind} #{Id:000} · {Name}"
        : $"{Kind} #{Id:000} · {Name} · {Details}";
}

public sealed record FusionSkillDiagnostic
{
    public required string Code { get; init; }
    public required FusionSkillDiagnosticSeverity Severity { get; init; }
    public required string Message { get; init; }
    public string? Details { get; init; }
    public int? SkillId { get; init; }
    public int? StateId { get; init; }

    public string SeverityText => Severity switch
    {
        FusionSkillDiagnosticSeverity.Error => "Errore",
        FusionSkillDiagnosticSeverity.Warning => "Avviso",
        _ => "Info",
    };

    public string DetailsText => Details ?? string.Empty;
}

/// <summary>
/// Specifica DoT risolta come ZDP_FusionCombat_AlphaABS: i valori della skill
/// vincono su quelli dello stato, poi si applicano i default del runtime.
/// </summary>
public sealed record FusionSkillDotSpec
{
    public required string Family { get; init; }
    public required double Rate { get; init; }
    public required double Minimum { get; init; }
    public required double IntervalSeconds { get; init; }
    public required double DurationSeconds { get; init; }
    public required string Stat { get; init; }
    public required int ElementId { get; init; }
    public string ElementName { get; init; } = string.Empty;
    // Valorizzato quando il gioco non usa i numeri di questa specifica: si mostra al suo posto.
    public string? Warning { get; init; }
    public string RateSource { get; init; } = string.Empty;
    public string DurationSource { get; init; } = string.Empty;
    public string StatSource { get; init; } = string.Empty;
}

public sealed record FusionSkillState
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public string RawName { get; init; } = string.Empty;
    public int IconIndex { get; init; }
    public string Kind { get; init; } = string.Empty;
    public string TimerType { get; init; } = string.Empty;
    public string BriefDescription { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public IReadOnlyList<FusionSkillField> RpgMakerFields { get; init; } = [];
    public IReadOnlyList<FusionSkillField> Traits { get; init; } = [];
    public IReadOnlyList<FusionSkillFieldGroup> SpecialGroups { get; init; } = [];
    public IReadOnlyList<string> UnhandledTags { get; init; } = [];

    public string IdText => $"#{Id:000}";
    public string KindText => string.IsNullOrWhiteSpace(Kind) ? "Stato" : Kind;
    public bool HasTraits => Traits.Count > 0;
}

public sealed record FusionSkillStateLink
{
    public required int StateId { get; init; }
    public required string Source { get; init; }
    public required string Target { get; init; }
    public FusionSkillState? State { get; init; }
    public FusionSkillDotSpec? EffectiveDot { get; init; }

    public bool Exists => State is not null;
    public string Title => State is null
        ? $"#{StateId:000} · stato mancante"
        : $"#{StateId:000} · {State.Name}";
    public string Subtitle => $"{Target} · {Source}";
    public bool HasEffectiveDot => EffectiveDot is not null;

    public string EffectiveDotText => EffectiveDot is null
        ? string.Empty
        : EffectiveDot.Warning ?? $"DoT {EffectiveDot.Family}: {FormatPercent(EffectiveDot.Rate)} {EffectiveDot.Stat} ogni " +
          $"{EffectiveDot.IntervalSeconds:0.##}s per {EffectiveDot.DurationSeconds:0.##}s · minimo " +
          $"{EffectiveDot.Minimum:0.##} · elemento {EffectiveDot.ElementName}";

    public string EffectiveDotSourceText => EffectiveDot is null || EffectiveDot.Warning is not null
        ? string.Empty
        : $"Percentuale: {EffectiveDot.RateSource} · durata: {EffectiveDot.DurationSource} · statistica: {EffectiveDot.StatSource}";

    private static string FormatPercent(double rate) => $"{rate * 100:0.##}%";
}

public sealed record FusionSkill
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public string RawName { get; init; } = string.Empty;
    public int IconIndex { get; init; }
    public required FusionSkillCategory Category { get; init; }
    public int ClassId { get; init; }
    public string ClassName { get; init; } = string.Empty;
    public int? Slot { get; init; }
    public bool IsHex { get; init; }
    public FusionSkillReadiness Readiness { get; init; }
    public IReadOnlyList<string> SectionPath { get; init; } = [];
    public string Description { get; init; } = string.Empty;
    public string RawDescription { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public IReadOnlyList<FusionSkillField> Summary { get; init; } = [];
    public IReadOnlyList<FusionSkillFieldGroup> RpgMakerGroups { get; init; } = [];
    public IReadOnlyList<FusionSkillField> Effects { get; init; } = [];
    public IReadOnlyList<FusionSkillFieldGroup> SpecialGroups { get; init; } = [];
    public IReadOnlyList<FusionSkillStateLink> States { get; init; } = [];
    public IReadOnlyList<FusionSkillReference> References { get; init; } = [];
    public IReadOnlyList<FusionSkillCheck> Checks { get; init; } = [];
    public IReadOnlyList<string> UnhandledTags { get; init; } = [];

    public bool IsYato => Category is FusionSkillCategory.YatoHex or FusionSkillCategory.YatoClass;
    public string IdText => $"#{Id:000}";
    public string CategoryText => FusionSkillCategoryText.For(Category);
    public string SectionText => SectionPath.Count == 0 ? "—" : string.Join(" › ", SectionPath);

    public string ReadinessText => Readiness switch
    {
        FusionSkillReadiness.Complete => "Completa",
        FusionSkillReadiness.Draft => "Bozza",
        FusionSkillReadiness.Placeholder => "Placeholder",
        _ => string.Empty,
    };

    public bool HasReadiness => Readiness != FusionSkillReadiness.NotApplicable;

    public string ListSubtitle
    {
        get
        {
            var parts = new List<string>();
            if (IsYato)
            {
                parts.Add(string.IsNullOrWhiteSpace(ClassName) ? "Classe ?" : ClassName);
                parts.Add(Slot is { } slot ? $"{(IsHex ? "Hex" : "Classe")} slot {slot}" : IsHex ? "Hex" : "Classe");
                parts.Add(ReadinessText);
            }
            else
            {
                parts.Add(CategoryText);
                if (SectionPath.Count > 0)
                {
                    parts.Add(SectionPath[^1]);
                }
            }
            return string.Join(" · ", parts);
        }
    }

    public string ChecksSummaryText => Checks.Count == 0
        ? string.Empty
        : $"{Checks.Count(check => check.Passed)}/{Checks.Count} controlli superati";
}

public sealed record FusionSkillClass
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public int HexCount { get; init; }
    public int ClassCount { get; init; }
    public int CompleteCount { get; init; }

    public string DisplayText => $"{Name} · {HexCount} Hex · {ClassCount} Classe · {CompleteCount} complete";
}
