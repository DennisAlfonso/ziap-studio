using ZiapStudio.Core.Fusion.Combat;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>
/// Catalogo semantico delle formule: servizio riutilizzabile dai workspace (Classi oggi, altri domani). Prende i modelli
/// descritti dal contratto e li aggancia ai valori correnti della sessione di editing (gli stessi campi dei collegamenti di
/// modifica: disco, memoria, V1.0). Non contiene formule, non esegue nulla e non scrive nessun file.
/// </summary>
public static class CombatFormulaService
{
    /// <summary>Il workspace con il catalogo e, per ogni abilità e stato, i modelli pertinenti con i coefficienti del contesto.</summary>
    public static CombatWorkspace Attach(CombatWorkspace workspace, CombatContract? contract)
    {
        var catalog = contract is null ? CombatFormulaCatalog.Absent : CombatFormulaCatalog.Parse(contract.Formulas);
        if (catalog.Status != "Available") return workspace with { FormulaCatalog = catalog };
        var states = workspace.States.ToDictionary(state => state.Id);
        return workspace with
        {
            FormulaCatalog = catalog,
            States = workspace.States.Select(state => state with { Formulas = ForState(catalog, state) }).ToArray(),
            Classes = workspace.Classes.Select(entry => entry with
            {
                Abilities = entry.Abilities.Select(ability => ability with { Formulas = ForAbility(catalog, ability, states) }).ToArray(),
            }).ToArray(),
        };
    }

    public static IReadOnlyList<CombatFormulaApplication> ForAbility(CombatFormulaCatalog catalog, CombatAbility ability,
        IReadOnlyDictionary<int, CombatState> states)
    {
        var context = ability.Sections.SelectMany(section => section.Fields)
            .Concat(ability.Effects.SelectMany(effect => effect.Fields))
            .Concat(ability.Sustain.Select(item => item.Field))
            .Concat(ability.Effects.Select(effect => effect.StateId).Distinct().Where(states.ContainsKey).SelectMany(id => states[id].Fields))
            .ToArray();
        var stateIds = ability.Effects.Select(effect => effect.StateId).ToHashSet();
        var result = new List<CombatFormulaApplication>();
        foreach (var model in catalog.Models)
        {
            var use = model.Uses.FirstOrDefault(candidate => candidate.Skills?.Contains(ability.Id) == true
                || candidate.DamageModel is { } damage && Matches(damage, ability.DamageModel));
            use ??= model.Uses.FirstOrDefault(candidate => candidate.States?.Any(stateIds.Contains) == true && candidate.Skills is null);
            if (use is not null) result.Add(Apply(model, use, context));
        }
        return result;
    }

    public static IReadOnlyList<CombatFormulaApplication> ForState(CombatFormulaCatalog catalog, CombatState state)
    {
        var result = new List<CombatFormulaApplication>();
        foreach (var model in catalog.Models)
        {
            if (model.Uses.FirstOrDefault(candidate => candidate.States?.Contains(state.Id) == true) is { } use)
                result.Add(Apply(model, use, state.Fields));
        }
        return result;
    }

    private static bool Matches(string pattern, string damageModel) =>
        pattern == "Qualsiasi" ? damageModel != nameof(CombatDamageKind.None) : string.Equals(pattern, damageModel, StringComparison.OrdinalIgnoreCase);

    private static CombatFormulaApplication Apply(CombatFormulaModel model, FormulaUse use, IReadOnlyList<CombatField> context) => new()
    {
        ModelId = model.Id,
        Classification = use.Classification,
        Balance = use.Balance,
        Note = use.Note,
        Coefficients = model.Coefficients.SelectMany(coefficient => Resolve(coefficient, context)).ToArray(),
    };

    /// <summary>Tutti i campi del contesto che portano quel coefficiente (anche più d'uno: più stati, più tratti). Nessuno: «assente».</summary>
    private static IEnumerable<CombatCoefficientValue> Resolve(FormulaCoefficient coefficient, IReadOnlyList<CombatField> context)
    {
        var found = context.Where(field => Matches(coefficient.Ref, field)).GroupBy(field => field.Edit?.Key ?? field.Source).Select(group => group.First()).ToArray();
        if (found.Length == 0)
        {
            yield return new CombatCoefficientValue { Symbol = coefficient.Symbol, Label = coefficient.Label };
            yield break;
        }
        foreach (var field in found) yield return new CombatCoefficientValue { Symbol = coefficient.Symbol, Label = field.Label, Field = field };
    }

    private static bool Matches(string reference, CombatField field)
    {
        var colon = reference.IndexOf(':');
        var kind = colon < 0 ? reference : reference[..colon];
        var name = colon < 0 ? string.Empty : reference[(colon + 1)..];
        if (field.Edit is { } edit)
        {
            return kind switch
            {
                "m0" => edit.Kind == "m0",
                "tag" => edit.Kind == "tag" && (edit.Name == name || edit.Name.StartsWith(name + "_", StringComparison.Ordinal)),
                "prop" => edit.Kind == "prop" && edit.Name == name,
                "abs" => edit.Kind == "abs" && edit.Name == name,
                "trait" => edit.Kind == "trait" && (edit.Name.StartsWith(name + "/", StringComparison.Ordinal) || edit.Name.StartsWith(name + "#", StringComparison.Ordinal) || edit.Name == name),
                _ => false,
            };
        }
        // Valori senza collegamento di modifica (per esempio un ripiego ignorato dal gioco): si riconoscono dal tag nella fonte.
        return kind == "tag" && field.Source.Contains($"<{name}>", StringComparison.Ordinal);
    }
}
