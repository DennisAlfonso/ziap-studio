namespace ZiapStudio.Core.Fusion.Combat;

/// <summary>Da dove viene un valore. Le sigle coincidono con quelle del contratto.</summary>
public static class CombatProvenance
{
    public const string Data = "data";
    public const string Param = "param";
    public const string Derived = "derived";
    public const string Code = "code";
    public const string Descriptive = "descriptive";
    public const string Obsolete = "obsolete";
    public const string Unverified = "unverified";
}

/// <summary>Che cosa succederà al campo quando arriverà la modifica (FCA.2).</summary>
public static class CombatNextPhase
{
    public const string Editable = "editable";
    public const string Protected = "protected";
    public const string ReadOnly = "readOnly";
}

public sealed record CombatOption(string Value, string Label);

/// <summary>
/// Come si modifica un campo: dove sta nel progetto (file, record, tag o chiave) e come si converte fra il valore mostrato
/// e quello memorizzato. Lo costruisce Studio dal contratto e dai dati; la pagina non decide nulla.
/// </summary>
public sealed record CombatEditBinding
{
    /// <summary>Skills o States.</summary>
    public required string File { get; init; }
    public required int RecordId { get; init; }
    /// <summary>tag, abs, prop o m0.</summary>
    public required string Kind { get; init; }
    /// <summary>Nome del tag, chiave &lt;ABS&gt;, percorso JSON; per m0 «coefficient».</summary>
    public required string Name { get; init; }
    /// <summary>percent, number, integer, seconds, tiles, degrees, select, stateIds.</summary>
    public required string Control { get; init; }
    /// <summary>Valore come lo vede l'utente (per le percentuali: 15 per 0,15), senza unità.</summary>
    public string Value { get; init; } = string.Empty;
    /// <summary>Valore memorizzato nei dati, come scritto.</summary>
    public string Stored { get; init; } = string.Empty;
    /// <summary>Valore sul disco (diverso da Value se la modifica non è salvata).</summary>
    public string Original { get; init; } = string.Empty;
    public bool Modified { get; init; }
    /// <summary>Valore nel «Primo bilanciamento — V1.0» (come lo vede l'utente); vuoto se il campo non è nello snapshot.</summary>
    public string Baseline { get; init; } = string.Empty;
    /// <summary>Il valore corrente (anche non salvato) differisce da quello del primo bilanciamento.</summary>
    public bool Deviates { get; init; }
    public string Unit { get; init; } = string.Empty;
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public decimal Step { get; init; } = 1;
    public IReadOnlyList<CombatOption> Options { get; init; } = [];
    /// <summary>Unità mostrate per ogni unità memorizzata (100 per le percentuali, 1 altrimenti).</summary>
    public decimal Factor { get; init; } = 1;
    /// <summary>Perché non si può modificare (valore mascherato, baseline, parametro del plugin…).</summary>
    public string ReadOnlyReason { get; init; } = string.Empty;
    public string Key => $"{File}:{RecordId}:{Kind}:{Name}";

    /// <summary>Valore memorizzato → valore mostrato (le percentuali ×100, le cariche Hex ÷10000…).</summary>
    public static string ToDisplay(string stored, decimal factor, string control)
    {
        var text = stored.Trim();
        if (control is "select" or "stateIds" or "text" or "boolean") return control == "boolean" ? text.ToLowerInvariant() : text;
        if (control == "numbers") return string.Join(", ", text.Split(',').Select(part => ToDisplay(part, factor, "number")));
        return TryNumber(text, out var number) ? Format(number * factor) : text;
    }

    /// <summary>
    /// Valore digitato → valore da memorizzare, con i controlli del tipo (intero, intervallo, elenco, selezione).
    /// Non conosce i dati del progetto: l'esistenza di stati o elementi la verifica il servizio di modifica.
    /// </summary>
    public bool TryParse(string? input, out string stored, out string error)
    {
        stored = string.Empty;
        error = string.Empty;
        var text = (input ?? string.Empty).Trim();
        switch (Control)
        {
            case "select":
                var match = Options.FirstOrDefault(option => option.Value.Equals(text, StringComparison.OrdinalIgnoreCase));
                if (match is null) { error = "Scegli un valore dell'elenco."; return false; }
                stored = match.Value;
                return true;
            case "boolean":
                if (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    stored = text.ToLowerInvariant();
                    return true;
                }
                error = "Scegli sì o no.";
                return false;
            case "stateIds":
                var ids = new List<int>();
                foreach (var part in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(part, out var id) || id <= 0) { error = $"«{part}» non è un numero di stato."; return false; }
                    if (!ids.Contains(id)) ids.Add(id);
                }
                if (ids.Count == 0) { error = "Serve almeno uno stato."; return false; }
                stored = string.Join(",", ids);
                return true;
            case "numbers":
                var numbers = new List<string>();
                foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!TryNumber(part, out var each) || Min is { } low && each < low || Max is { } high && each > high)
                    {
                        error = $"«{part}» non è un valore valido" + RangeText() + ".";
                        return false;
                    }
                    numbers.Add(Format(each / Factor));
                }
                if (numbers.Count == 0) { error = "Serve almeno un valore."; return false; }
                stored = string.Join(",", numbers);
                return true;
        }
        if (!TryNumber(text, out var value)) { error = "Inserisci un numero."; return false; }
        if (Control == "integer" && value != decimal.Truncate(value)) { error = "Serve un numero intero."; return false; }
        if (Min is { } minimum && value < minimum)
        {
            error = $"Il valore deve essere almeno {Format(minimum)}{(Unit.Length > 0 ? " " + Unit : string.Empty)}.";
            return false;
        }
        if (Max is { } maximum && value > maximum)
        {
            error = $"Il valore deve essere al massimo {Format(maximum)}{(Unit.Length > 0 ? " " + Unit : string.Empty)}.";
            return false;
        }
        stored = Format(value / Factor);
        return true;
    }

    private string RangeText() => (Min, Max) switch
    {
        ({ } low, { } high) => $" fra {Format(low)} e {Format(high)}{(Unit.Length > 0 ? " " + Unit : string.Empty)}",
        ({ } low, null) => $" almeno {Format(low)}{(Unit.Length > 0 ? " " + Unit : string.Empty)}",
        (null, { } high) => $" al massimo {Format(high)}{(Unit.Length > 0 ? " " + Unit : string.Empty)}",
        _ => string.Empty,
    };

    private static bool TryNumber(string text, out decimal value)
    {
        var normalized = text.Contains('.') ? text : text.Replace(',', '.');
        return decimal.TryParse(normalized, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    public static string Format(decimal value) => decimal.Round(value, 6).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record CombatField
{
    public CombatEditBinding? Edit { get; init; }
    public required string Label { get; init; }
    public required string Value { get; init; }
    public required string Provenance { get; init; }
    /// <summary>Dove sta nel progetto, per esempio «Skills.json #31 &lt;FHD_B2_INITIAL&gt;».</summary>
    public string Source { get; init; } = string.Empty;
    public string NextPhase { get; init; } = CombatNextPhase.ReadOnly;
    public string Note { get; init; } = string.Empty;
    /// <summary>Presente nei dati ma non usato dal gioco per questo record.</summary>
    public bool Unused { get; init; }
    public IReadOnlyList<PrecedenceStep> Precedence { get; init; } = [];
}

public sealed record CombatSection(string Title, IReadOnlyList<CombatField> Fields);

public sealed record CombatEffect
{
    public required int StateId { get; init; }
    public required string StateName { get; init; }
    public required string Relation { get; init; }
    public required string Target { get; init; }
    public required string How { get; init; }
    public IReadOnlyList<CombatField> Fields { get; init; } = [];
}

public sealed record CombatRule(string Title, string Text, string Consumer);

/// <summary>Una voce della modalità Sostenibilità: quando agisce (al lancio, per impatto, al secondo, in reazione…) e quanto.</summary>
public sealed record CombatSustainItem(string Category, string Timing, CombatField Field, int StateId = 0);

public sealed record CombatUse(string Kind, int Id, string Name, string Relation, string How);

public sealed record CombatAbility
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public int IconIndex { get; init; }
    public int Slot { get; init; }
    public bool IsHex { get; init; }
    public required string DamageModel { get; init; }
    public required string DamageSummary { get; init; }
    public required string CostSummary { get; init; }
    public required string CooldownSummary { get; init; }
    public required string DotSummary { get; init; }
    /// <summary>Impatti o ondate configurati nei dati (non quelli che il bersaglio riceve davvero).</summary>
    public string ImpactSummary { get; init; } = string.Empty;
    public int ImpactCount { get; init; } = 1;
    public string Baseline { get; init; } = string.Empty;
    public IReadOnlyList<CombatSection> Sections { get; init; } = [];
    public IReadOnlyList<CombatEffect> Effects { get; init; } = [];
    public IReadOnlyList<CombatRule> Rules { get; init; } = [];
    public IReadOnlyList<CombatUse> UsedBy { get; init; } = [];
    public IReadOnlyList<string> Unresolved { get; init; } = [];
    public string RawNote { get; init; } = string.Empty;
    public IReadOnlyList<CombatFormulaApplication> Formulas { get; init; } = [];
    /// <summary>Recuperi, sacrifici, conversioni, immunità e potenziamenti dell'abilità e degli stati che applica a chi la usa.</summary>
    public IReadOnlyList<CombatSustainItem> Sustain { get; init; } = [];
    /// <summary>L'abilità non ha un colpo offensivo (solo potenziamento o recupero).</summary>
    public bool NoOffensiveHit { get; init; }
}

public sealed record CombatState
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public int IconIndex { get; init; }
    public IReadOnlyList<CombatField> Fields { get; init; } = [];
    public IReadOnlyList<CombatUse> UsedBy { get; init; } = [];
    public IReadOnlyList<string> Baselines { get; init; } = [];
    public IReadOnlyList<CombatRule> Rules { get; init; } = [];
    public string RawNote { get; init; } = string.Empty;
    public IReadOnlyList<CombatFormulaApplication> Formulas { get; init; } = [];
}

public sealed record CombatCurve(string Label, IReadOnlyList<int> Values);

public sealed record CombatProgression(IReadOnlyList<int> Levels, IReadOnlyList<CombatCurve> Curves, IReadOnlyList<CombatField> Fields, string Note);

public sealed record CombatClass
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public string Accent { get; init; } = string.Empty;
    public int IconIndex { get; init; }
    public IReadOnlyList<CombatField> General { get; init; } = [];
    public required CombatProgression Progression { get; init; }
    public IReadOnlyList<CombatAbility> Abilities { get; init; } = [];
    public IReadOnlyList<int> StateIds { get; init; } = [];
    /// <summary>Record presenti nel database sotto la classe ma non assegnati con &lt;fhd_class&gt;.</summary>
    public IReadOnlyList<string> Placeholders { get; init; } = [];
}

public sealed record CombatDiagnostic(string Severity, string Code, string Message, int? ClassId = null, int? SkillId = null, int? StateId = null);

public sealed record CombatWorkspace
{
    public required string ContractStatus { get; init; }
    public required string ContractMessage { get; init; }
    public string ReferenceMessage { get; init; } = string.Empty;
    public IReadOnlyList<CombatClass> Classes { get; init; } = [];
    public IReadOnlyList<CombatState> States { get; init; } = [];
    public IReadOnlyList<CombatDiagnostic> Diagnostics { get; init; } = [];
    public IReadOnlyList<BaselineStatus> Baselines { get; init; } = [];
    /// <summary>Catalogo dei modelli di combattimento (contratto 1.3.0), sola lettura.</summary>
    public CombatFormulaCatalog FormulaCatalog { get; init; } = CombatFormulaCatalog.Absent;
}
