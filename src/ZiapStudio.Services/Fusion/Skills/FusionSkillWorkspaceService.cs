using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Skills;
using ZiapStudio.Core.Models;
using ZiapStudio.Core.Notetags;
using ZiapStudio.Services.Documents;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Fusion.Skills;

/// <summary>
/// Inventario read-only di Skills.json: interpreta i campi RPG Maker MZ e i notetag
/// Fusion (FHD_SkillData, FHD_ClassData, SRD_TPUpgrade, Alpha ABS, FusionCombat)
/// senza mai scrivere nel progetto.
/// </summary>
public sealed partial class FusionSkillWorkspaceService
{
    // Costanti hardcoded in ZDP_FusionCombat_AlphaABS.js.
    private const int CombustionStateId = 101;

    // SRD_TPUpgrade: 1 carica Hex = 10000 TP (FHD_SkillData.hexUnit).
    private const double HexUnit = 10000;

    // Fasce placeholder documentate in FHD_SkillData.js.
    private static readonly Dictionary<string, double> CooldownBands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Basso"] = 3,
        ["Medio"] = 7,
        ["Alto"] = 13,
        ["Molto alto"] = 18,
    };

    private static readonly string[] FallbackParamNames =
        ["PS Massimi", "PT Massimi", "Potere", "Resistenza", "Numen", "Difesa Numen", "Agilità", "Recupero"];

    private static readonly string[] ExParamNames =
    [
        "Mira", "Evasione", "Tasso Critico", "Evasione critica", "Evasione magica",
        "Riflesso magico", "Contrattacco", "Rigenerazione PS", "Rigenerazione PT", "Rigenerazione TP",
    ];

    private static readonly string[] SpParamNames =
    [
        "Provocazione", "RES Guardia", "Effetto cure", "Farmacologia", "Costo PT",
        "Carica TP (Hex)", "Danno fisico subito", "Danno magico subito", "Danno da terreno", "Esperienza",
    ];

    private static readonly Dictionary<int, string> CustomParamNames = new() { [1] = "Maestria Hex" };

    private static readonly HashSet<string> SkillTagsHandled = new(StringComparer.OrdinalIgnoreCase)
    {
        "fhd_class", "fhd_class_id", "fhd_class_slot", "fhd_class_cost", "fhd_class_unlockItem", "fhd_class_unlock_item",
        "SkillCooldownLevel", "FHDCooldownLevel", "SkillCostLevel", "FHDCostLevel", "SkillTarget", "FHDTarget",
        "SkillDuration", "FHDDuration", "SkillSubtype", "FHDSubtype", "SkillRank", "FHDRank", "SkillPreview", "FHDSkillPreview",
        "tpu_cost", "tpu_cost_percent",
        "FHD_DOT_DURATION", "FHD_DOT_STAT", "FHD_DOT_RATE", "FHD_DOT_MIN", "FHD_DOT_INTERVAL", "FHD_DOT_ELEMENT",
        "FHD_SELF_STATE", "FHD_SELF_STATE_DURATION",
        "FHD_SPIRIT_DATA", "FHD_SPIRIT_REQUIRED_STATE", "FHD_SPIRIT_DAMAGE_PERCENT", "FHD_SPIRIT_CHAIN_RADIUS",
        "FHD_SPIRIT_STAT", "FHD_SPIRIT_SPRITE",
    };

    private static readonly HashSet<string> StateTagsHandled = new(StringComparer.OrdinalIgnoreCase)
    {
        "zdpstato", "zdpstatoType", "zdpstatodesc", "zdpstatodescbrief",
        "FHD_DOT", "FHD_DOT_RATE", "FHD_DOT_MIN", "FHD_DOT_INTERVAL", "FHD_DOT_STAT", "FHD_DOT_ELEMENT",
        "FHD_SPIRIT_MARK", "FHD_SPIRIT_REQUIRED_STATE", "FHD_SPIRIT_DAMAGE_PERCENT", "FHD_SPIRIT_CHAIN_RADIUS",
        "FHD_SPIRIT_STAT", "FHD_SPIRIT_SPRITE", "FHD_CRITICAL_DAMAGE_RATE",
        "FHD_HP_DRAIN_RATE", "FHD_HP_DRAIN_INTERVAL", "FHD_MP_DRAIN_RATE", "FHD_MP_DRAIN_INTERVAL",
        "FHD_HP_CONVERSION_RATE", "FHD_MP_CONVERSION_RATE", "FHD_RESOURCE_CONVERSION",
    };

    // Sistema Spirito precedente: ZDP_FusionCombat_AlphaABS non li legge più. FHD_SPIRIT_DURATION invece
    // è letto (spiritSpecFrom), come provato da Fusion in tools/test_fhd_combat_authoring.js.
    private static readonly HashSet<string> ObsoleteSkillTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "FHD_SPIRIT_RATE", "FHD_SPIRIT_SPLASH_RATE", "FHD_SPIRIT_RADIUS",
    };

    // Notetag VisuMZ_1_SkillsStatesCore validi solo sugli stati.
    private static readonly HashSet<string> StateOnlyTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "No Recover All Clear", "No Death Clear",
    };

    private readonly FileSystemService _fileSystem;
    private readonly CompositeLocalizationTextResolver? _textResolver;
    private readonly NotetagParser _parser = new();

    public FusionSkillWorkspaceService(
        FileSystemService fileSystem,
        CompositeLocalizationTextResolver? textResolver = null)
    {
        _fileSystem = fileSystem;
        _textResolver = textResolver;
    }

    public async Task<FusionSkillWorkspaceDocument> LoadAsync(
        ZiapProject project,
        DocumentDescriptor descriptor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(descriptor);

        var dataPath = Path.Combine(project.Path, "data");
        var skillsPath = Path.Combine(dataPath, "Skills.json");
        var skillsBytes = await _fileSystem.ReadAllBytesAsync(skillsPath, cancellationToken);
        var skillsRoot = JsonNode.Parse(skillsBytes) ?? throw new JsonException("Skills.json è vuoto.");
        if (skillsRoot is not JsonArray)
        {
            throw new JsonException("Skills.json non contiene un database RPG Maker ad elenco.");
        }

        async Task<string?> ReadAsync(string fileName)
        {
            var path = Path.Combine(dataPath, fileName);
            return _fileSystem.FileExists(path)
                ? await _fileSystem.ReadAllTextAsync(path, cancellationToken)
                : null;
        }

        var sources = new FusionSkillDataSources
        {
            States = await ReadAsync("States.json"),
            Classes = await ReadAsync("Classes.json"),
            System = await ReadAsync("System.json"),
            Weapons = await ReadAsync("Weapons.json"),
            Enemies = await ReadAsync("Enemies.json"),
            Items = await ReadAsync("Items.json"),
        };
        var database = new RpgMakerDatabaseDocument
        {
            Descriptor = new DocumentDescriptor
            {
                Id = new DocumentId($"{project.Id}:integration:fusion-skills:database"),
                DisplayName = "Abilità",
                Kind = DocumentKind.RpgMakerDatabase,
                ResourceId = new Uri("rpgmaker://database/skills"),
                SourcePath = skillsPath,
            },
            SourcePath = skillsPath,
            Definition = RpgMakerDatabaseDefinitions.Get("skills", "Abilità"),
            SourceRoot = skillsRoot,
            SourceSnapshot = new DocumentSourceSnapshot
            {
                SourcePath = skillsPath,
                LoadedAtUtc = DateTimeOffset.UtcNow,
                LastWriteTimeUtc = _fileSystem.GetLastWriteTimeUtc(skillsPath),
                Length = skillsBytes.LongLength,
                ContentHash = Convert.ToHexString(SHA256.HashData(skillsBytes)),
            },
        };
        return await BuildAsync(project, descriptor, database, sources, skillsRoot, cancellationToken);
    }

    /// <summary>Ricostruisce l'inventario dallo stato corrente di una sessione di editing.</summary>
    public Task<FusionSkillWorkspaceDocument> RebuildAsync(
        ZiapProject project,
        FusionSkillWorkspaceDocument previous,
        JsonNode workingSkills,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(workingSkills);
        return BuildAsync(project, previous.Descriptor, previous.SkillsDatabase, previous.Sources, workingSkills, cancellationToken);
    }

    private async Task<FusionSkillWorkspaceDocument> BuildAsync(
        ZiapProject project,
        DocumentDescriptor descriptor,
        RpgMakerDatabaseDocument database,
        FusionSkillDataSources sources,
        JsonNode skillsRoot,
        CancellationToken cancellationToken)
    {
        var context = new LoadContext(project.Path, _textResolver, cancellationToken);
        var diagnostics = new List<FusionSkillDiagnostic>();

        using var skillsJson = JsonDocument.Parse(skillsRoot.ToJsonString());
        using var statesJson = ParseOptional(sources.States, "States.json", diagnostics);
        using var classesJson = ParseOptional(sources.Classes, "Classes.json", diagnostics);
        using var systemJson = ParseOptional(sources.System, "System.json", diagnostics);
        using var weaponsJson = ParseOptional(sources.Weapons, "Weapons.json", diagnostics);
        using var enemiesJson = ParseOptional(sources.Enemies, "Enemies.json", diagnostics);
        using var itemsJson = ParseOptional(sources.Items, "Items.json", diagnostics);

        var terms = await LoadTermsAsync(systemJson, context);
        var classes = await LoadNamedRecordsAsync(classesJson, context);
        var items = await LoadNamedRecordsAsync(itemsJson, context);
        var stateRecords = IndexRecords(statesJson);
        var references = await LoadReferencesAsync(classesJson, weaponsJson, enemiesJson, context);
        var stateCache = new Dictionary<int, FusionSkillState?>();

        async Task<FusionSkillState?> StateAsync(int id)
        {
            if (!stateCache.TryGetValue(id, out var state))
            {
                // Uno slot vuoto di States.json non è uno stato reale, anche se Alpha ABS lo applicherebbe.
                state = stateRecords.TryGetValue(id, out var record) &&
                        (!string.IsNullOrWhiteSpace(Text(record, "name")) || !string.IsNullOrWhiteSpace(Text(record, "note")))
                    ? await BuildStateAsync(id, record, terms, context)
                    : null;
                stateCache[id] = state;
            }
            return state;
        }

        var skills = new List<FusionSkill>();
        var sectionPath = new List<(int Level, string Title)>();
        var sectionClassId = 0;
        var emptySlots = 0;
        var headers = 0;

        foreach (var record in EnumerateRecords(skillsJson))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = Int(record, "id");
            var rawName = Text(record, "name");
            var note = Text(record, "note");
            if (string.IsNullOrWhiteSpace(rawName) && string.IsNullOrWhiteSpace(note))
            {
                emptySlots++;
                continue;
            }

            var name = await context.ResolveAsync(rawName);
            if (TryParseSectionHeader(name, out var level, out var title))
            {
                headers++;
                sectionPath.RemoveAll(section => section.Level >= level);
                sectionPath.Add((level, title));
                if (level <= 1)
                {
                    sectionClassId = level == 1 ? MatchClass(title, classes, out _) : 0;
                    if (level == 1 && sectionClassId > 0 &&
                        !string.Equals(classes[sectionClassId], title, StringComparison.OrdinalIgnoreCase))
                    {
                        diagnostics.Add(new FusionSkillDiagnostic
                        {
                            Code = "section.class-name-mismatch",
                            Severity = FusionSkillDiagnosticSeverity.Info,
                            SkillId = id,
                            Message = $"La sezione \"{title}\" è associata alla classe #{sectionClassId} \"{classes[sectionClassId]}\" per somiglianza del nome.",
                            Details = "Allinea il nome della sezione in Skills.json o il nome della classe in Classes.json.",
                        });
                    }
                }
                continue;
            }

            var skill = await BuildSkillAsync(
                record,
                id,
                rawName,
                name,
                note,
                sectionPath.Select(section => section.Title).ToArray(),
                sectionClassId,
                terms,
                classes,
                items,
                references,
                StateAsync,
                diagnostics,
                context);
            skills.Add(skill);
        }

        AddSlotDiagnostics(skills, diagnostics);

        var classSummaries = skills
            .Where(skill => skill.IsYato && skill.ClassId > 0)
            .GroupBy(skill => skill.ClassId)
            .OrderBy(group => group.Key)
            .Select(group => new FusionSkillClass
            {
                Id = group.Key,
                Name = classes.GetValueOrDefault(group.Key, $"Classe {group.Key}"),
                HexCount = group.Count(skill => skill.Category == FusionSkillCategory.YatoHex),
                ClassCount = group.Count(skill => skill.Category == FusionSkillCategory.YatoClass),
                CompleteCount = group.Count(skill => skill.Readiness == FusionSkillReadiness.Complete),
            })
            .ToArray();

        return new FusionSkillWorkspaceDocument
        {
            Descriptor = descriptor,
            ProjectPath = project.Path,
            Skills = skills,
            SkillsDatabase = database,
            Sources = sources,
            Lookups = terms.BuildLookups(classes),
            Classes = classSummaries,
            Diagnostics = diagnostics
                .OrderByDescending(diagnostic => diagnostic.Severity)
                .ThenBy(diagnostic => diagnostic.SkillId ?? int.MaxValue)
                .ToArray(),
            EmptySlotCount = emptySlots,
            SectionHeaderCount = headers,
        };
    }

    private async Task<FusionSkill> BuildSkillAsync(
        JsonElement record,
        int id,
        string rawName,
        string name,
        string note,
        IReadOnlyList<string> sectionPath,
        int sectionClassId,
        SystemTerms terms,
        IReadOnlyDictionary<int, string> classes,
        IReadOnlyDictionary<int, string> items,
        SkillReferences references,
        Func<int, Task<FusionSkillState?>> stateAsync,
        List<FusionSkillDiagnostic> diagnostics,
        LoadContext context)
    {
        var notes = ParseNote(note);
        var stypeId = Int(record, "stypeId");
        var scope = Int(record, "scope");
        var mpCost = Int(record, "mpCost");
        var tpCost = Int(record, "tpCost");
        var iconIndex = Int(record, "iconIndex");
        var damage = record.TryGetProperty("damage", out var damageElement) && damageElement.ValueKind == JsonValueKind.Object
            ? damageElement
            : default;
        var damageType = damage.ValueKind == JsonValueKind.Object ? Int(damage, "type") : 0;
        var formula = damage.ValueKind == JsonValueKind.Object ? Text(damage, "formula") : string.Empty;

        var explicitClassId = ParseInt(notes.Tag("fhd_class", "fhd_class_id"));
        var classId = explicitClassId > 0 ? explicitClassId : sectionClassId;
        var slot = ParseInt(notes.Tag("fhd_class_slot"));
        var hasTpuCost = notes.Has("tpu_cost");
        var isHex = classId > 0 && (stypeId == 3 || hasTpuCost);

        var skillRefs = references.For(id);
        var lowerPath = sectionPath.Select(section => section.ToLowerInvariant()).ToArray();
        var category = classId > 0
            ? isHex ? FusionSkillCategory.YatoHex : FusionSkillCategory.YatoClass
            : skillRefs.Any(reference => reference.Kind == "Nemico") || lowerPath.Any(section => section.Contains("nemic"))
                ? FusionSkillCategory.Enemy
                : skillRefs.Any(reference => reference.Kind == "Arma") ||
                  lowerPath.Any(section => section.Contains("abs skill") || section.Contains("attacchi base"))
                    ? FusionSkillCategory.Weapon
                    : lowerPath.Any(section => section.Contains("albero"))
                        ? FusionSkillCategory.SkillTree
                        : FusionSkillCategory.Other;

        var rawDescription = Text(record, "description");
        var description = TooltipRegex().Replace(await context.ResolveAsync(rawDescription), "$1");

        // Stati collegati: effetti RPG Maker, azioni Alpha ABS e notetag FusionCombat.
        var stateLinks = new List<FusionSkillStateLink>();
        async Task AddStateLinkAsync(int stateId, string source, string target)
        {
            var state = await stateAsync(stateId);
            stateLinks.Add(new FusionSkillStateLink
            {
                StateId = stateId,
                Source = source,
                Target = target,
                State = state,
                EffectiveDot = state is null ? null : ResolveDot(stateId, notes, terms),
            });
        }

        var effects = new List<FusionSkillField>();
        if (record.TryGetProperty("effects", out var effectsElement) && effectsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var effect in effectsElement.EnumerateArray())
            {
                var code = Int(effect, "code");
                var dataId = Int(effect, "dataId");
                var value1 = Double(effect, "value1");
                var value2 = Double(effect, "value2");
                effects.Add(await DescribeEffectAsync(code, dataId, value1, value2, terms, stateAsync));
                if (code == 21 && dataId > 0)
                {
                    await AddStateLinkAsync(
                        dataId,
                        $"Effetto RPG Maker · probabilità {value1 * 100:0.##}%",
                        scope is >= 7 and <= 12 ? "Alleato/Utilizzatore" : "Bersaglio");
                }
            }
        }

        foreach (var (key, value) in notes.Abs)
        {
            if (!key.StartsWith("on", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            foreach (var stateId in ParseAddStateActions(value))
            {
                await AddStateLinkAsync(stateId, $"Alpha ABS {key} (as_{stateId})", "Utilizzatore");
            }
        }

        var selfStateDuration = notes.Tag("FHD_SELF_STATE_DURATION");
        foreach (var stateId in SplitIds(notes.Tag("FHD_SELF_STATE")))
        {
            await AddStateLinkAsync(
                stateId,
                string.IsNullOrWhiteSpace(selfStateDuration)
                    ? "FHD_SELF_STATE"
                    : $"FHD_SELF_STATE · durata {selfStateDuration}s",
                "Utilizzatore");
        }

        var spiritStateId = ParseInt(notes.Tag("FHD_SPIRIT_DATA"));
        if (spiritStateId > 0)
        {
            var requiredOverride = ParseInt(notes.Tag("FHD_SPIRIT_REQUIRED_STATE"));
            await AddStateLinkAsync(
                spiritStateId,
                requiredOverride > 0
                    ? $"FHD_SPIRIT_DATA · solo se il bersaglio ha già lo stato #{requiredOverride}"
                    : "FHD_SPIRIT_DATA · solo se il bersaglio ha già lo stato richiesto dal marchio",
                "Bersaglio");
            var spiritState = stateLinks[^1].State;
            if (spiritState is not null && !terms.StateNotes[spiritStateId].Has("FHD_SPIRIT_MARK"))
            {
                diagnostics.Add(new FusionSkillDiagnostic
                {
                    Code = "spirit.not-a-mark",
                    Severity = FusionSkillDiagnosticSeverity.Error,
                    SkillId = id,
                    StateId = spiritStateId,
                    Message = $"{name}: lo stato #{spiritStateId} \"{spiritState.Name}\" non ha <FHD_SPIRIT_MARK>, quindi il marchio non viene applicato.",
                });
            }
        }

        AddOutdatedInterpretationWarnings(notes, id, name, diagnostics);

        foreach (var tag in notes.Inline.Keys.Where(ObsoleteSkillTags.Contains))
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "skill.obsolete-tag",
                Severity = FusionSkillDiagnosticSeverity.Warning,
                SkillId = id,
                Message = $"{name} usa <{tag}>, che FusionCombat non legge più.",
                Details = "Il marchio si configura con <FHD_SPIRIT_DATA> e i tag FHD_SPIRIT_* dello stato.",
            });
        }

        foreach (var key in notes.Abs.Select(pair => pair.Key).Where(key => key.Any(character => character is '<' or '>' || char.IsWhiteSpace(character))))
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "abs.invalid-line",
                Severity = FusionSkillDiagnosticSeverity.Warning,
                SkillId = id,
                Message = $"{name}: la riga \"{key}:…\" nel blocco <ABS> non è una chiave valida.",
                Details = "Alpha ABS legge righe chiave:valore senza < >.",
            });
        }

        foreach (var link in stateLinks.Where(link => !link.Exists))
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "state.missing",
                Severity = FusionSkillDiagnosticSeverity.Error,
                SkillId = id,
                StateId = link.StateId,
                Message = $"{name} applica lo stato #{link.StateId}, che è vuoto o assente in States.json.",
                Details = link.Source,
            });
        }

        var reloadText = notes.AbsValue("reloadTime");
        var reload = ParseDouble(reloadText);
        var cooldownLevel = notes.Tag("SkillCooldownLevel", "FHDCooldownLevel");
        var costLevel = notes.Tag("SkillCostLevel", "FHDCostLevel");
        var target = notes.Tag("SkillTarget", "FHDTarget");
        var duration = notes.Tag("SkillDuration", "FHDDuration");
        var className = classId > 0 ? classes.GetValueOrDefault(classId, $"Classe {classId}") : string.Empty;
        var unlockCost = ParseInt(notes.Tag("fhd_class_cost"));
        var unlockItemId = ParseInt(notes.Tag("fhd_class_unlockItem", "fhd_class_unlock_item"));

        var summary = new List<FusionSkillField>
        {
            new() { Label = "Famiglia", Value = category switch
            {
                FusionSkillCategory.YatoHex => "Hex",
                FusionSkillCategory.YatoClass => "Classe",
                _ => FusionSkillCategoryText.For(category),
            } },
        };
        if (classId > 0)
        {
            summary.Add(new FusionSkillField
            {
                Label = "Classe",
                Value = $"#{classId} · {className}",
                Hint = explicitClassId > 0 ? "<fhd_class>" : "Dedotta dalla sezione di Skills.json",
            });
            summary.Add(new FusionSkillField { Label = "Slot", Value = slot > 0 ? slot.ToString(CultureInfo.InvariantCulture) : "—" });
            summary.Add(new FusionSkillField
            {
                Label = "Sblocco",
                Value = unlockCost > 0
                    ? $"{unlockCost} × {(unlockItemId > 0 ? items.GetValueOrDefault(unlockItemId, $"oggetto #{unlockItemId}") : "valuta di default ◈")}"
                    : "Appresa allo sblocco della classe",
                Raw = notes.Tag("fhd_class_cost"),
            });
        }
        summary.Add(new FusionSkillField
        {
            Label = "Tempo di rilascio",
            Value = string.IsNullOrWhiteSpace(cooldownLevel) ? "—" : cooldownLevel,
            Hint = DescribeCooldown(cooldownLevel, reload),
        });
        summary.Add(new FusionSkillField { Label = "Costo o consumo", Value = string.IsNullOrWhiteSpace(costLevel) ? "—" : costLevel });
        summary.Add(new FusionSkillField { Label = "Costo risorsa", Value = DescribeCost(notes.Tag("tpu_cost"), mpCost, tpCost) });
        summary.Add(new FusionSkillField
        {
            Label = "Bersaglio",
            Value = string.IsNullOrWhiteSpace(target) ? ScopeText(scope) : target,
            Hint = string.IsNullOrWhiteSpace(target) ? "Ambito RPG Maker (nessun <SkillTarget>)" : null,
        });
        summary.Add(new FusionSkillField { Label = "Durata", Value = string.IsNullOrWhiteSpace(duration) ? "—" : $"{duration} s" });
        var repeat = ParseInt(notes.AbsValue("repeat"));
        if (repeat > 1)
        {
            summary.Add(new FusionSkillField { Label = "Colpi", Value = $"×{repeat}" });
        }

        var checks = classId > 0
            ? BuildChecks(isHex, iconIndex, description, explicitClassId, slot, cooldownLevel, costLevel, target, reloadText, reload, stypeId, notes, mpCost, tpCost, damageType, formula, stateLinks)
            : [];
        var placeholder = PlaceholderNameRegex().IsMatch(rawName.Trim()) || string.IsNullOrWhiteSpace(rawName);
        var readiness = classId <= 0
            ? FusionSkillReadiness.NotApplicable
            : placeholder
                ? FusionSkillReadiness.Placeholder
                : checks.All(check => check.Passed) ? FusionSkillReadiness.Complete : FusionSkillReadiness.Draft;

        if (classId > 0)
        {
            AddYatoDiagnostics(id, name, isHex, stypeId, explicitClassId, cooldownLevel, reload, notes, placeholder, diagnostics);
        }

        var unhandled = notes.Inline
            .Where(tag => !SkillTagsHandled.Contains(tag.Key))
            .Select(tag => tag.Value.RawText)
            .ToArray();

        return new FusionSkill
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? "(senza nome)" : name,
            RawName = rawName,
            IconIndex = iconIndex,
            Category = category,
            ClassId = classId,
            ClassName = className,
            Slot = slot > 0 ? slot : null,
            IsHex = isHex,
            Readiness = readiness,
            SectionPath = sectionPath,
            Description = description,
            RawDescription = rawDescription,
            Note = note,
            Summary = summary,
            RpgMakerGroups = await BuildRpgMakerGroupsAsync(record, rawName, name, stypeId, scope, damage, terms, context),
            Effects = effects,
            SpecialGroups = BuildSkillSpecialGroups(notes, terms, stateLinks, items),
            States = stateLinks,
            References = skillRefs,
            Checks = checks,
            UnhandledTags = unhandled,
        };
    }

    private static List<FusionSkillCheck> BuildChecks(
        bool isHex,
        int iconIndex,
        string description,
        int explicitClassId,
        int slot,
        string cooldownLevel,
        string costLevel,
        string target,
        string? reloadText,
        double? reload,
        int stypeId,
        ParsedNote notes,
        int mpCost,
        int tpCost,
        int damageType,
        string formula,
        IReadOnlyList<FusionSkillStateLink> stateLinks)
    {
        var band = CooldownBands.TryGetValue(cooldownLevel, out var seconds) ? seconds : (double?)null;
        var undocumentedStates = stateLinks
            .Where(link => link.State is null ||
                           link.State.IconIndex <= 0 ||
                           string.IsNullOrWhiteSpace(link.State.Description) ||
                           string.IsNullOrWhiteSpace(link.State.BriefDescription))
            .Select(link => $"#{link.StateId}")
            .Distinct()
            .ToArray();
        return
        [
            new() { Label = "Icona assegnata", Passed = iconIndex > 0, Details = iconIndex > 0 ? $"Icona {iconIndex}" : "iconIndex = 0" },
            new() { Label = "Descrizione presente", Passed = !string.IsNullOrWhiteSpace(description) },
            new() { Label = "Classe esplicita <fhd_class>", Passed = explicitClassId > 0, Details = explicitClassId > 0 ? null : "Classe dedotta solo dalla sezione: FHD_ClassData non la mostrerà" },
            new() { Label = "Slot <fhd_class_slot>", Passed = slot > 0 },
            new() { Label = "Tempo di rilascio <SkillCooldownLevel>", Passed = band is not null, Details = string.IsNullOrWhiteSpace(cooldownLevel) ? "Assente" : band is null ? $"Fascia sconosciuta \"{cooldownLevel}\"" : null },
            new() { Label = "Costo o consumo <SkillCostLevel>", Passed = !string.IsNullOrWhiteSpace(costLevel) },
            new() { Label = "Bersaglio <SkillTarget>", Passed = !string.IsNullOrWhiteSpace(target) },
            new() { Label = "Ricarica ABS reloadTime", Passed = reload is > 0, Details = string.IsNullOrWhiteSpace(reloadText) ? "Assente nel blocco <ABS>" : null },
            new() { Label = "Ricarica coerente con la fascia", Passed = band is not null && reload is not null && Math.Abs(band.Value - reload.Value) < 0.001, Details = band is not null && reload is not null ? $"Fascia {band:0.##}s · reloadTime {reload:0.##}s" : null },
            new() { Label = isHex ? "Tipo abilità Hex (stypeId 3)" : "Tipo abilità non Hex", Passed = isHex ? stypeId == 3 : stypeId != 3, Details = $"stypeId {stypeId}" },
            isHex
                ? new() { Label = "Costo Hex <tpu_cost>", Passed = notes.Has("tpu_cost") && ParseDouble(notes.Tag("tpu_cost")) > 0 }
                : new() { Label = "Costo PT/TP", Passed = mpCost > 0 || tpCost > 0, Details = $"PT {mpCost} · TP {tpCost}" },
            new() { Label = "Stati collegati esistenti e documentati", Passed = undocumentedStates.Length == 0, Details = undocumentedStates.Length == 0 ? $"{stateLinks.Count} stati" : $"Da completare: {string.Join(", ", undocumentedStates)} (icona, zdpstatodesc, zdpstatodescbrief)" },
            new() { Label = "Formula danno", Passed = damageType == 0 || (!string.IsNullOrWhiteSpace(formula) && formula.Trim() != "0"), Details = damageType == 0 ? "Nessun danno diretto" : formula },
        ];
    }

    private static void AddYatoDiagnostics(
        int id,
        string name,
        bool isHex,
        int stypeId,
        int explicitClassId,
        string cooldownLevel,
        double? reload,
        ParsedNote notes,
        bool placeholder,
        List<FusionSkillDiagnostic> diagnostics)
    {
        // Sui placeholder le lacune sono attese: restano visibili ma non come avvisi.
        var authoringSeverity = placeholder ? FusionSkillDiagnosticSeverity.Info : FusionSkillDiagnosticSeverity.Warning;
        if (explicitClassId <= 0)
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "skill.class-implicit",
                Severity = authoringSeverity,
                SkillId = id,
                Message = $"{name} è nella sezione di una classe, ma non dichiara <fhd_class>.",
                Details = "FHD_ClassData indicizza solo le skill con <fhd_class:N>.",
            });
        }
        if (isHex && stypeId != 3)
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "skill.hex-stype",
                Severity = authoringSeverity,
                SkillId = id,
                Message = $"{name} ha <tpu_cost> ma stypeId {stypeId}: FHD_SkillData la classificherà come Classe/Astrale.",
            });
        }
        if (CooldownBands.TryGetValue(cooldownLevel, out var band) && reload is { } seconds && Math.Abs(band - seconds) > 0.001)
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "skill.cooldown-band",
                Severity = FusionSkillDiagnosticSeverity.Info,
                SkillId = id,
                Message = $"{name}: fascia \"{cooldownLevel}\" ({band:0.##}s) ≠ reloadTime ABS {seconds:0.##}s.",
                Details = "In gioco vale reloadTime; la fascia è solo descrittiva.",
            });
        }
        foreach (var tag in notes.Inline.Keys.Where(StateOnlyTags.Contains))
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "skill.state-only-tag",
                Severity = FusionSkillDiagnosticSeverity.Info,
                SkillId = id,
                Message = $"{name} usa <{tag}>, che VisuMZ_1_SkillsStatesCore legge solo sugli stati.",
                Details = "Sulla skill non ha effetto.",
            });
        }
    }

    private static void AddSlotDiagnostics(IReadOnlyList<FusionSkill> skills, List<FusionSkillDiagnostic> diagnostics)
    {
        foreach (var group in skills
                     .Where(skill => skill.IsYato && skill.ClassId > 0 && skill.Slot is not null)
                     .GroupBy(skill => (skill.ClassId, skill.Slot))
                     .Where(group => group.Count() > 1))
        {
            var first = group.First();
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "skill.slot-duplicate",
                Severity = FusionSkillDiagnosticSeverity.Warning,
                SkillId = first.Id,
                Message = $"{first.ClassName}: slot {first.Slot} usato da {group.Count()} abilità.",
                Details = string.Join(" · ", group.Select(skill => $"{skill.IdText} {skill.Name}")),
            });
        }
    }

    /// <summary>
    /// Valori che Arsenale non sa interpretare e che il gioco calcola diversamente: vanno detti, non mostrati
    /// come buoni. Il workspace Classi li risolve dal contratto di authoring di Fusion.
    /// </summary>
    private static void AddOutdatedInterpretationWarnings(ParsedNote notes, int id, string name, List<FusionSkillDiagnostic> diagnostics)
    {
        void Warn(string code, string message) => diagnostics.Add(new FusionSkillDiagnostic
        {
            Code = code,
            Severity = FusionSkillDiagnosticSeverity.Warning,
            SkillId = id,
            Message = $"{name}: {message}",
            Details = "Usa Database → Classi. Le baseline di Reuef non sono ancora bloccate in Arsenale (blocco previsto in FCA.2).",
        });

        if (notes.Has("FHD_B2_STAT"))
        {
            Warn("skill.b2-not-interpreted", "Arsenale non interpreta la scala B2: danno periodico e Spirito mostrati qui non sono quelli del gioco.");
        }
        if (notes.Has("FHD_DAMAGE_ATK_RATE") || notes.Has("FHD_DAMAGE_MHP_RATE"))
        {
            Warn("skill.formula-unused", "il gioco non usa la formula del danno mostrata qui.");
        }
        if (notes.Has("fhd_class"))
        {
            Warn("skill.checks-outdated", "i controlli di completezza e le precedenze di Arsenale non sono verificati sul gioco attuale.");
        }
    }

    private static FusionSkillDotSpec? ResolveDot(int stateId, ParsedNote skill, SystemTerms terms)
    {
        if (!terms.StateNotes.TryGetValue(stateId, out var state))
        {
            return null;
        }
        var family = state.Tag("FHD_DOT");
        if (string.IsNullOrWhiteSpace(family))
        {
            return null;
        }

        (double Value, string Source) Positive(string key, double fallback)
        {
            if (ParseDouble(skill.Tag(key)) is > 0 and var skillValue)
            {
                return (skillValue, $"skill <{key}>");
            }
            if (ParseDouble(state.Tag(key)) is > 0 and var stateValue)
            {
                return (stateValue, $"stato <{key}>");
            }
            return (fallback, "default runtime");
        }

        var rate = Positive("FHD_DOT_RATE", 0.1);
        var minimum = Positive("FHD_DOT_MIN", 1);
        var interval = Positive("FHD_DOT_INTERVAL", 1);
        var element = Positive("FHD_DOT_ELEMENT", 2);
        double durationValue;
        string durationSource;
        if (ParseDouble(skill.Tag("FHD_DOT_DURATION")) is > 0 and var dotDuration)
        {
            (durationValue, durationSource) = (dotDuration, "skill <FHD_DOT_DURATION>");
        }
        else if (ParseDouble(skill.Tag("SkillDuration")) is > 0 and var skillDuration)
        {
            (durationValue, durationSource) = (skillDuration, "skill <SkillDuration>");
        }
        else if (terms.StateMaxTurns.TryGetValue(stateId, out var turns) && turns > 0)
        {
            (durationValue, durationSource) = (turns, "stato maxTurns");
        }
        else
        {
            (durationValue, durationSource) = (1, "default runtime");
        }

        var stat = skill.Tag("FHD_DOT_STAT");
        var statSource = "skill <FHD_DOT_STAT>";
        if (string.IsNullOrWhiteSpace(stat))
        {
            stat = state.Tag("FHD_DOT_STAT");
            statSource = "stato <FHD_DOT_STAT>";
        }
        if (string.IsNullOrWhiteSpace(stat))
        {
            stat = "MSH";
            statSource = "default runtime";
        }

        var elementId = (int)Math.Floor(element.Value);
        return new FusionSkillDotSpec
        {
            Family = family,
            Rate = rate.Value,
            Minimum = minimum.Value,
            IntervalSeconds = interval.Value,
            DurationSeconds = durationValue,
            Stat = StatText(stat.Trim().ToUpperInvariant()),
            ElementId = elementId,
            ElementName = terms.Element(elementId),
            Warning = skill.Has("FHD_B2_DOT")
                ? "Danno periodico: valore non affidabile (l'abilità usa la scala B2). Vedi Database → Classi."
                : null,
            RateSource = rate.Source,
            DurationSource = durationSource,
            StatSource = statSource,
        };
    }

    private static IReadOnlyList<FusionSkillFieldGroup> BuildSkillSpecialGroups(
        ParsedNote notes,
        SystemTerms terms,
        IReadOnlyList<FusionSkillStateLink> stateLinks,
        IReadOnlyDictionary<int, string> items)
    {
        var groups = new List<FusionSkillFieldGroup>();

        void AddGroup(string title, string? subtitle, params (string Tag, string Label, Func<string, string>? Format)[] fields)
        {
            var rows = fields
                .Where(field => notes.Has(field.Tag))
                .Select(field =>
                {
                    var raw = notes.Tag(field.Tag);
                    return new FusionSkillField
                    {
                        Label = field.Label,
                        Value = field.Format is null ? raw : field.Format(raw),
                        Raw = $"<{field.Tag}:{raw}>",
                    };
                })
                .ToArray();
            if (rows.Length > 0)
            {
                groups.Add(new FusionSkillFieldGroup { Title = title, Subtitle = subtitle, Fields = rows });
            }
        }

        AddGroup(
            "Classe Fusion",
            "FHD_ClassData",
            ("fhd_class", "Classe", null),
            ("fhd_class_slot", "Slot", null),
            ("fhd_class_cost", "Costo sblocco", raw => ParseInt(raw) > 0 ? raw : "0 · appresa allo sblocco"),
            ("fhd_class_unlockItem", "Oggetto sblocco", raw => ParseInt(raw) is > 0 and var itemId ? $"#{itemId} · {items.GetValueOrDefault(itemId, "oggetto mancante")}" : raw));
        AddGroup(
            "Presentazione",
            "FHD_SkillData",
            ("SkillCooldownLevel", "Tempo di rilascio", raw => CooldownBands.TryGetValue(raw, out var band) ? $"{raw} · fascia {band:0.##}s" : raw),
            ("SkillCostLevel", "Costo o consumo", null),
            ("SkillTarget", "Bersaglio", null),
            ("SkillDuration", "Durata", raw => $"{raw} s"),
            ("SkillSubtype", "Sottotipo", null),
            ("SkillRank", "Rango visuale", null),
            ("SkillPreview", "Video preview", raw => $"movies/{raw}"));
        AddGroup(
            "Costo Hex",
            "SRD_TPUpgrade",
            ("tpu_cost", "Costo TP", raw => ParseDouble(raw) is { } cost ? $"{raw} TP · {HexCharges(cost)}" : raw),
            ("tpu_cost_percent", "Costo TP %", raw => $"{raw}%"));

        if (notes.Abs.Count > 0)
        {
            groups.Add(new FusionSkillFieldGroup
            {
                Title = "Alpha ABS",
                Subtitle = "Blocco <ABS>",
                Fields = notes.Abs.Select(pair => new FusionSkillField
                {
                    Label = AbsLabel(pair.Key),
                    Value = AbsValue(pair.Key, pair.Value, stateLinks),
                    Raw = $"{pair.Key}:{pair.Value}",
                }).ToArray(),
            });
        }

        AddGroup(
            "Danno periodico (DoT)",
            "ZDP_FusionCombat_AlphaABS · override sullo stato",
            ("FHD_DOT_DURATION", "Durata DoT", raw => $"{raw} s"),
            ("FHD_DOT_STAT", "Statistica di scaling", raw => StatText(raw.Trim().ToUpperInvariant())),
            ("FHD_DOT_RATE", "Percentuale", raw => ParseDouble(raw) is { } rate ? $"{rate * 100:0.##}%" : raw),
            ("FHD_DOT_MIN", "Minimo", null),
            ("FHD_DOT_INTERVAL", "Intervallo", raw => $"{raw} s"),
            ("FHD_DOT_ELEMENT", "Elemento", raw => ParseInt(raw) is var elementId and > 0 ? terms.Element(elementId) : raw));
        AddGroup(
            "Stato sull'utilizzatore",
            "ZDP_FusionCombat_AlphaABS",
            ("FHD_SELF_STATE", "Stati", raw => string.Join(", ", SplitIds(raw).Select(stateId =>
                $"#{stateId} · {stateLinks.FirstOrDefault(link => link.StateId == stateId)?.State?.Name ?? "mancante"}"))),
            ("FHD_SELF_STATE_DURATION", "Durata", raw => $"{raw} s"));
        AddGroup(
            "Spirito della Fiamma",
            "ZDP_FusionCombat_AlphaABS · override dei valori del marchio",
            ("FHD_SPIRIT_DATA", "Stato marchio", raw => ParseInt(raw) is > 0 and var stateId
                ? $"#{stateId} · {stateLinks.FirstOrDefault(link => link.StateId == stateId)?.State?.Name ?? "mancante"}"
                : raw),
            ("FHD_SPIRIT_REQUIRED_STATE", "Stato richiesto", raw => $"#{raw}"),
            ("FHD_SPIRIT_DAMAGE_PERCENT", "Danno esplosione", raw => $"{raw}%"),
            ("FHD_SPIRIT_CHAIN_RADIUS", "Raggio catena", raw => $"{raw} tile"),
            ("FHD_SPIRIT_STAT", "Statistica", raw => StatText(raw.Trim().ToUpperInvariant())),
            ("FHD_SPIRIT_SPRITE", "Sprite", null));

        var others = notes.Inline
            .Where(tag => !SkillTagsHandled.Contains(tag.Key))
            .Select(tag => new FusionSkillField
            {
                Label = tag.Key,
                Value = tag.Value.Value ?? "attivo",
                Raw = tag.Value.RawText,
                Hint = StateOnlyTags.Contains(tag.Key) ? "Notetag di stato VisuMZ: nessun effetto sulle skill" : "Non interpretato da ZIAP Studio",
            })
            .ToArray();
        if (others.Length > 0)
        {
            groups.Add(new FusionSkillFieldGroup { Title = "Altri notetag", Subtitle = "Preservati, non interpretati", Fields = others });
        }

        return groups;
    }

    private async Task<FusionSkillState> BuildStateAsync(int id, JsonElement record, SystemTerms terms, LoadContext context)
    {
        var rawName = Text(record, "name");
        var note = Text(record, "note");
        var notes = ParseNote(note);
        terms.StateNotes[id] = notes;
        var maxTurns = Int(record, "maxTurns");
        terms.StateMaxTurns[id] = maxTurns;
        var autoRemoval = Int(record, "autoRemovalTiming");

        var rpgMaker = new List<FusionSkillField>
        {
            new() { Label = "Icona", Value = Int(record, "iconIndex").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Priorità", Value = Int(record, "priority").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Restrizione", Value = Int(record, "restriction") switch
            {
                0 => "Nessuna",
                1 => "Attacca un nemico",
                2 => "Attacca chiunque",
                3 => "Attacca un alleato",
                4 => "Non può agire",
                var other => other.ToString(CultureInfo.InvariantCulture),
            } },
            new()
            {
                Label = "Rimozione automatica",
                Value = autoRemoval switch
                {
                    0 => "Nessuna",
                    1 => $"Fine azione · {Int(record, "minTurns")}–{maxTurns} turni",
                    2 => $"Fine turno · {Int(record, "minTurns")}–{maxTurns} turni",
                    var other => other.ToString(CultureInfo.InvariantCulture),
                },
                Hint = "Con Alpha ABS i turni sono secondi; le skill possono sovrascrivere la durata.",
            },
            new() { Label = "Rimosso a fine battaglia", Value = YesNo(Bool(record, "removeAtBattleEnd")) },
            new() { Label = "Rimosso da restrizione", Value = YesNo(Bool(record, "removeByRestriction")) },
            new() { Label = "Rimosso dai danni", Value = Bool(record, "removeByDamage") ? $"Sì · {Int(record, "chanceByDamage")}%" : "No" },
            new() { Label = "Rimosso camminando", Value = Bool(record, "removeByWalking") ? $"Sì · {Int(record, "stepsToRemove")} passi" : "No" },
        };

        var traits = new List<FusionSkillField>();
        if (record.TryGetProperty("traits", out var traitsElement) && traitsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var trait in traitsElement.EnumerateArray())
            {
                traits.Add(DescribeTrait(Int(trait, "code"), Int(trait, "dataId"), Double(trait, "value"), terms));
            }
        }

        var groups = new List<FusionSkillFieldGroup>();
        void AddGroup(string title, string? subtitle, params (string Tag, string Label, Func<string, string>? Format)[] fields)
        {
            var rows = fields.Where(field => notes.Has(field.Tag)).Select(field =>
            {
                var raw = notes.Tag(field.Tag);
                return new FusionSkillField
                {
                    Label = field.Label,
                    Value = field.Format is null ? raw : field.Format(raw),
                    Raw = $"<{field.Tag}:{raw}>",
                };
            }).ToArray();
            if (rows.Length > 0)
            {
                groups.Add(new FusionSkillFieldGroup { Title = title, Subtitle = subtitle, Fields = rows });
            }
        }

        AddGroup(
            "Danno periodico (DoT)",
            "Valori dello stato, sovrascrivibili dalla skill",
            ("FHD_DOT", "Famiglia", null),
            ("FHD_DOT_RATE", "Percentuale", raw => ParseDouble(raw) is { } rate ? $"{rate * 100:0.##}%" : raw),
            ("FHD_DOT_MIN", "Minimo", null),
            ("FHD_DOT_INTERVAL", "Intervallo", raw => $"{raw} s"),
            ("FHD_DOT_STAT", "Statistica di scaling", raw => StatText(raw.Trim().ToUpperInvariant())),
            ("FHD_DOT_ELEMENT", "Elemento", raw => ParseInt(raw) is var elementId and > 0 ? terms.Element(elementId) : raw));
        AddGroup(
            "Effetti runtime",
            "ZDP_FusionCombat_AlphaABS",
            ("FHD_CRITICAL_DAMAGE_RATE", "Danno critico", raw => ParseDouble(raw) is { } rate ? $"+{rate * 100:0.##}%" : raw),
            ("FHD_HP_DRAIN_RATE", "Perdita PS", raw => ParseDouble(raw) is { } rate ? $"{rate * 100:0.##}% PS" : raw),
            ("FHD_HP_DRAIN_INTERVAL", "Intervallo perdita PS", raw => $"{raw} s"),
            ("FHD_MP_DRAIN_RATE", "Perdita PT", raw => ParseDouble(raw) is { } rate ? $"{rate * 100:0.##}% PT" : raw),
            ("FHD_MP_DRAIN_INTERVAL", "Intervallo perdita PT", raw => $"{raw} s"),
            ("FHD_RESOURCE_CONVERSION", "Converte le risorse perse", raw => raw.Trim() is "1" or "true" ? "Sì" : "No"),
            ("FHD_HP_CONVERSION_RATE", "Conversione PS persi", raw => ParseDouble(raw) is { } rate ? $"{rate * 100:0.##}%" : raw),
            ("FHD_MP_CONVERSION_RATE", "Conversione PT persi", raw => ParseDouble(raw) is { } rate ? $"{rate * 100:0.##}%" : raw));
        AddGroup(
            "Marchio Spirito",
            "Valori usati quando una skill lo indica con <FHD_SPIRIT_DATA>",
            ("FHD_SPIRIT_MARK", "Marchio", _ => "Sì"),
            ("FHD_SPIRIT_REQUIRED_STATE", "Stato richiesto", raw => $"#{raw}"),
            ("FHD_SPIRIT_DAMAGE_PERCENT", "Danno esplosione", raw => $"{raw}% della statistica"),
            ("FHD_SPIRIT_CHAIN_RADIUS", "Raggio catena", raw => $"{raw} tile"),
            ("FHD_SPIRIT_STAT", "Statistica", raw => StatText(raw.Trim().ToUpperInvariant())),
            ("FHD_SPIRIT_SPRITE", "Sprite", null));
        if (notes.Abs.Count > 0)
        {
            groups.Add(new FusionSkillFieldGroup
            {
                Title = "Alpha ABS",
                Subtitle = "Blocco <ABS>",
                Fields = notes.Abs.Select(pair => new FusionSkillField
                {
                    Label = AbsLabel(pair.Key),
                    Value = pair.Value,
                    Raw = $"{pair.Key}:{pair.Value}",
                }).ToArray(),
            });
        }

        return new FusionSkillState
        {
            Id = id,
            Name = await context.ResolveAsync(rawName),
            RawName = rawName,
            IconIndex = Int(record, "iconIndex"),
            Kind = notes.Tag("zdpstato"),
            TimerType = notes.Tag("zdpstatoType"),
            BriefDescription = notes.Tag("zdpstatodescbrief"),
            Description = notes.Tag("zdpstatodesc"),
            Note = note,
            RpgMakerFields = rpgMaker,
            Traits = traits,
            SpecialGroups = groups,
            UnhandledTags = notes.Inline
                .Where(tag => !StateTagsHandled.Contains(tag.Key))
                .Select(tag => tag.Value.RawText)
                .ToArray(),
        };
    }

    private static async Task<IReadOnlyList<FusionSkillFieldGroup>> BuildRpgMakerGroupsAsync(
        JsonElement record,
        string rawName,
        string name,
        int stypeId,
        int scope,
        JsonElement damage,
        SystemTerms terms,
        LoadContext context)
    {
        var general = new List<FusionSkillField>
        {
            new() { Label = "ID", Value = Int(record, "id").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Nome", Value = string.IsNullOrWhiteSpace(name) ? "—" : name, Raw = rawName },
            new() { Label = "Icona", Value = Int(record, "iconIndex").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Tipo abilità", Value = $"{stypeId} · {terms.SkillType(stypeId)}" },
            new() { Label = "Tipo messaggio", Value = Int(record, "messageType").ToString(CultureInfo.InvariantCulture) },
        };
        var cost = new List<FusionSkillField>
        {
            new() { Label = "Costo PT", Value = Int(record, "mpCost").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Costo TP", Value = Int(record, "tpCost").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "TP guadagnati", Value = Int(record, "tpGain").ToString(CultureInfo.InvariantCulture) },
        };
        var invocation = new List<FusionSkillField>
        {
            new() { Label = "Ambito", Value = ScopeText(scope), Raw = scope.ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Occasione", Value = Int(record, "occasion") switch
            {
                0 => "Sempre",
                1 => "Solo in battaglia",
                2 => "Solo dal menu",
                3 => "Mai",
                var other => other.ToString(CultureInfo.InvariantCulture),
            } },
            new() { Label = "Velocità", Value = Int(record, "speed").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Successo", Value = $"{Int(record, "successRate")}%" },
            new() { Label = "Ripetizioni", Value = Int(record, "repeats").ToString(CultureInfo.InvariantCulture) },
            new() { Label = "Tipo colpo", Value = Int(record, "hitType") switch
            {
                0 => "Successo certo",
                1 => "Attacco fisico",
                2 => "Attacco magico",
                var other => other.ToString(CultureInfo.InvariantCulture),
            } },
            new() { Label = "Animazione", Value = Int(record, "animationId") switch
            {
                -1 => "Attacco normale",
                0 => "Nessuna",
                var other => $"#{other}",
            } },
        };
        var groups = new List<FusionSkillFieldGroup>
        {
            new() { Title = "Generale", Fields = general },
            new() { Title = "Costo", Fields = cost },
            new() { Title = "Invocazione", Fields = invocation },
        };

        if (damage.ValueKind == JsonValueKind.Object)
        {
            var elementId = Int(damage, "elementId");
            groups.Add(new FusionSkillFieldGroup
            {
                Title = "Danno",
                Fields =
                [
                    new() { Label = "Tipo", Value = Int(damage, "type") switch
                    {
                        0 => "Nessuno",
                        1 => "Danno PS",
                        2 => "Danno PT",
                        3 => "Recupero PS",
                        4 => "Recupero PT",
                        5 => "Assorbimento PS",
                        6 => "Assorbimento PT",
                        var other => other.ToString(CultureInfo.InvariantCulture),
                    } },
                    new() { Label = "Elemento", Value = elementId switch
                    {
                        -1 => "Attacco normale",
                        0 => "Nessuno",
                        _ => $"{elementId} · {terms.Element(elementId)}",
                    } },
                    new() { Label = "Formula", Value = Text(damage, "formula") },
                    new() { Label = "Varianza", Value = $"{Int(damage, "variance")}%" },
                    new() { Label = "Critico", Value = YesNo(Bool(damage, "critical")) },
                ],
            });
        }

        var messages = new[] { "message1", "message2" }
            .Select(key => Text(record, key))
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToArray();
        if (messages.Length > 0)
        {
            var resolved = new List<FusionSkillField>();
            for (var index = 0; index < messages.Length; index++)
            {
                resolved.Add(new FusionSkillField
                {
                    Label = $"Messaggio {index + 1}",
                    Value = await context.ResolveAsync(messages[index]),
                    Raw = messages[index],
                });
            }
            groups.Add(new FusionSkillFieldGroup { Title = "Messaggi", Fields = resolved });
        }

        var weapons = new[] { Int(record, "requiredWtypeId1"), Int(record, "requiredWtypeId2") };
        groups.Add(new FusionSkillFieldGroup
        {
            Title = "Requisiti arma",
            Fields = weapons.Select((weaponTypeId, index) => new FusionSkillField
            {
                Label = $"Tipo arma {index + 1}",
                Value = weaponTypeId == 0 ? "Nessuno" : $"{weaponTypeId} · {terms.WeaponType(weaponTypeId)}",
            }).ToArray(),
        });
        return groups;
    }

    private static async Task<FusionSkillField> DescribeEffectAsync(
        int code,
        int dataId,
        double value1,
        double value2,
        SystemTerms terms,
        Func<int, Task<FusionSkillState?>> stateAsync)
    {
        var raw = $"code {code} · dataId {dataId} · value1 {value1.ToString(CultureInfo.InvariantCulture)} · value2 {value2.ToString(CultureInfo.InvariantCulture)}";
        async Task<string> StateNameAsync(int stateId) => stateId == 0
            ? "Attacco normale"
            : $"#{stateId} · {(await stateAsync(stateId))?.Name ?? "mancante"}";

        var (label, value) = code switch
        {
            11 => ("Recupera PS", $"{value1 * 100:0.##}% + {value2:0.##}"),
            12 => ("Recupera PT", $"{value1 * 100:0.##}% + {value2:0.##}"),
            13 => ("Guadagna TP", $"{value1:0.##}"),
            21 => ("Aggiungi stato", $"{await StateNameAsync(dataId)} · {value1 * 100:0.##}%"),
            22 => ("Rimuovi stato", $"{await StateNameAsync(dataId)} · {value1 * 100:0.##}%"),
            31 => ("Buff", $"{terms.Param(dataId)} · {value1:0} turni"),
            32 => ("Debuff", $"{terms.Param(dataId)} · {value1:0} turni"),
            33 => ("Rimuovi buff", terms.Param(dataId)),
            34 => ("Rimuovi debuff", terms.Param(dataId)),
            41 => ("Effetto speciale", dataId == 0 ? "Fuga" : dataId.ToString(CultureInfo.InvariantCulture)),
            42 => ("Crescita", $"{terms.Param(dataId)} +{value1:0.##}"),
            43 => ("Impara abilità", $"#{dataId}"),
            44 => ("Evento comune", $"#{dataId}"),
            _ => ($"Effetto {code}", raw),
        };
        return new FusionSkillField { Label = label, Value = value, Raw = raw };
    }

    private static FusionSkillField DescribeTrait(int code, int dataId, double value, SystemTerms terms)
    {
        var raw = $"code {code} · dataId {dataId} · value {value.ToString(CultureInfo.InvariantCulture)}";
        string Rate() => $"×{value:0.###} ({(value - 1) * 100:+0.##;-0.##;0}%)";
        var (label, text) = code switch
        {
            11 => ($"Efficacia elemento {terms.Element(dataId)}", Rate()),
            12 => ($"Efficacia debuff {terms.Param(dataId)}", Rate()),
            13 => ($"Efficacia stato #{dataId}", Rate()),
            14 => ("Immunità stato", $"#{dataId}"),
            21 => (terms.Param(dataId), Rate()),
            22 => (dataId < ExParamNames.Length ? ExParamNames[dataId] : $"Ex-param {dataId}", $"{value * 100:+0.##;-0.##;0}%"),
            23 => (dataId < SpParamNames.Length ? SpParamNames[dataId] : $"Sp-param {dataId}", Rate()),
            24 => ($"{CustomParamNames.GetValueOrDefault(dataId, $"Parametro custom cp[{dataId}]")}", Rate()),
            31 => ("Elemento d'attacco", terms.Element(dataId)),
            32 => ("Stato d'attacco", $"#{dataId} · {value * 100:0.##}%"),
            33 => ("Velocità d'attacco", $"{value:+0.##;-0.##;0}"),
            34 => ("Colpi aggiuntivi", $"{value:+0.##;-0.##;0}"),
            41 => ("Aggiungi tipo abilità", terms.SkillType(dataId)),
            42 => ("Sigilla tipo abilità", terms.SkillType(dataId)),
            43 => ("Aggiungi abilità", $"#{dataId}"),
            44 => ("Sigilla abilità", $"#{dataId}"),
            61 => ("Azioni aggiuntive", $"{value * 100:0.##}%"),
            62 => ("Flag speciale", dataId switch
            {
                0 => "Battaglia automatica",
                1 => "Guardia",
                2 => "Sostituto",
                3 => "Conserva TP",
                _ => dataId.ToString(CultureInfo.InvariantCulture),
            }),
            _ => ($"Trait {code}", raw),
        };
        return new FusionSkillField { Label = label, Value = text, Raw = raw };
    }

    private static string AbsLabel(string key) => key switch
    {
        "range" => "Gittata (tile)",
        "radius" => "Raggio (tile)",
        "actionStartDelay" => "Ritardo avvio (frame)",
        "reloadTime" => "Ricarica (s)",
        "repeat" => "Ripetizioni",
        "repeatDelay" => "Intervallo ripetizioni",
        "speed" => "Velocità proiettile",
        "noContact" => "Senza contatto",
        "homingProjectile" => "Proiettile a ricerca",
        "multiProjectile" => "Proiettili multipli",
        "impulse" => "Spinta",
        "friendlyEffect" => "Effetto su alleati",
        "opponentsEffect" => "Effetto su avversari",
        "onStart" => "Azione all'avvio",
        "onHit" => "Azione all'impatto",
        "onDone" => "Azione al termine",
        "speedMod" => "Modificatore velocità",
        _ => key,
    };

    private static string AbsValue(string key, string value, IReadOnlyList<FusionSkillStateLink> stateLinks)
    {
        if (key.StartsWith("on", StringComparison.OrdinalIgnoreCase))
        {
            var states = ParseAddStateActions(value).ToArray();
            if (states.Length > 0)
            {
                return string.Join(", ", states.Select(stateId =>
                    $"Applica #{stateId} · {stateLinks.FirstOrDefault(link => link.StateId == stateId)?.State?.Name ?? "stato mancante"} all'utilizzatore"));
            }
            return value;
        }
        return key is "noContact" or "homingProjectile" or "friendlyEffect" or "opponentsEffect"
            ? value.Trim() is "1" or "true" ? "Sì" : "No"
            : value;
    }

    private static IEnumerable<int> ParseAddStateActions(string value) => AddStateActionRegex()
        .Matches(value)
        .Select(match => int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture));

    private static string DescribeCooldown(string level, double? reload)
    {
        var parts = new List<string>();
        if (CooldownBands.TryGetValue(level, out var band))
        {
            parts.Add($"fascia {band:0.##}s");
        }
        if (reload is { } seconds)
        {
            parts.Add($"ABS reloadTime {seconds:0.##}s");
        }
        return string.Join(" · ", parts);
    }

    private static string DescribeCost(string tpuCost, int mpCost, int tpCost)
    {
        if (ParseDouble(tpuCost) is > 0 and var tpu)
        {
            return $"{HexCharges(tpu)} ({tpuCost} TP)";
        }
        if (tpCost > 0)
        {
            return $"{tpCost} TP";
        }
        return mpCost > 0 ? $"{mpCost} PT" : "Nessuno";
    }

    private static string HexCharges(double tp)
    {
        var charges = tp / HexUnit;
        return $"{charges:0.##} {(Math.Abs(charges - 1) < 0.001 ? "carica" : "cariche")} Hex";
    }

    private static string StatText(string stat) => stat switch
    {
        "MSH" => "Maestria Hex",
        "ATK" => "Potere",
        "MHP" => "PS Massimi",
        "MAT" => "Numen",
        "DEF" => "Resistenza",
        _ => stat,
    };

    private static string ScopeText(int scope) => scope switch
    {
        0 => "Nessuno",
        1 => "Un nemico",
        2 => "Tutti i nemici",
        3 => "1 nemico casuale",
        4 => "2 nemici casuali",
        5 => "3 nemici casuali",
        6 => "4 nemici casuali",
        7 => "Un alleato",
        8 => "Tutti gli alleati",
        9 => "Un alleato KO",
        10 => "Tutti gli alleati KO",
        11 => "Utilizzatore",
        12 => "Un alleato (anche KO)",
        13 => "Tutti gli alleati (anche KO)",
        14 => "Tutti",
        _ => scope.ToString(CultureInfo.InvariantCulture),
    };

    private static string YesNo(bool value) => value ? "Sì" : "No";

    private static bool TryParseSectionHeader(string name, out int level, out string title)
    {
        var match = SectionHeaderRegex().Match(name);
        level = 0;
        title = string.Empty;
        if (!match.Success)
        {
            return false;
        }
        var prefix = match.Groups["prefix"].Value;
        level = prefix.StartsWith('>') ? 2 : prefix.EndsWith('>') ? 1 : 0;
        title = name.Trim().Trim('-', '>', '<', ' ').Trim();
        if (title.Length == 0)
        {
            title = name.Trim();
        }
        return true;
    }

    private static int MatchClass(string title, IReadOnlyDictionary<int, string> classes, out bool exact)
    {
        exact = false;
        foreach (var (id, name) in classes)
        {
            if (string.Equals(name, title, StringComparison.OrdinalIgnoreCase))
            {
                exact = true;
                return id;
            }
        }
        foreach (var (id, name) in classes)
        {
            if (name.Length >= 4 && Levenshtein(name.ToLowerInvariant(), title.ToLowerInvariant()) <= 1)
            {
                return id;
            }
        }
        return 0;
    }

    private static int Levenshtein(string left, string right)
    {
        var previous = Enumerable.Range(0, right.Length + 1).ToArray();
        for (var i = 1; i <= left.Length; i++)
        {
            var current = new int[right.Length + 1];
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
            {
                var substitution = previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1);
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), substitution);
            }
            previous = current;
        }
        return previous[right.Length];
    }

    private ParsedNote ParseNote(string note)
    {
        var document = _parser.Parse(note);
        var inline = new Dictionary<string, InlineNotetagNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in document.InlineTags)
        {
            inline.TryAdd(tag.Name, tag);
        }
        var abs = new List<KeyValuePair<string, string>>();
        foreach (var block in document.BlockTags.Where(block => block.Name.Equals("ABS", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var line in block.Body.Split('\n'))
            {
                var separator = line.IndexOf(':');
                if (separator > 0)
                {
                    abs.Add(new(line[..separator].Trim(), line[(separator + 1)..].Trim()));
                }
            }
        }
        return new ParsedNote(inline, abs);
    }

    private static IEnumerable<int> SplitIds(string value) => value
        .Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries)
        .Select(ParseInt)
        .Where(id => id > 0);

    private static int ParseInt(string? value) =>
        int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static double? ParseDouble(string? value) =>
        double.TryParse(value?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int Int(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.TryGetInt32(out var number) ? number : (int)value.GetDouble()
            : 0;

    private static double Double(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : 0;

    private static bool Bool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static IEnumerable<JsonElement> EnumerateRecords(JsonDocument? document)
    {
        if (document?.RootElement.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                yield return element;
            }
        }
    }

    private static Dictionary<int, JsonElement> IndexRecords(JsonDocument? document)
    {
        var result = new Dictionary<int, JsonElement>();
        foreach (var record in EnumerateRecords(document))
        {
            result.TryAdd(Int(record, "id"), record);
        }
        return result;
    }

    private static async Task<Dictionary<int, string>> LoadNamedRecordsAsync(JsonDocument? document, LoadContext context)
    {
        var result = new Dictionary<int, string>();
        foreach (var record in EnumerateRecords(document))
        {
            var name = Text(record, "name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                result.TryAdd(Int(record, "id"), await context.ResolveAsync(name));
            }
        }
        return result;
    }

    private static async Task<SkillReferences> LoadReferencesAsync(
        JsonDocument? classes,
        JsonDocument? weapons,
        JsonDocument? enemies,
        LoadContext context)
    {
        var references = new SkillReferences();
        foreach (var record in EnumerateRecords(classes))
        {
            if (!record.TryGetProperty("learnings", out var learnings) || learnings.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var name = await context.ResolveAsync(Text(record, "name"));
            foreach (var learning in learnings.EnumerateArray())
            {
                references.Add(Int(learning, "skillId"), new FusionSkillReference
                {
                    Kind = "Classe",
                    Id = Int(record, "id"),
                    Name = name,
                    Details = $"appresa al livello {Int(learning, "level")}",
                });
            }
        }
        foreach (var record in EnumerateRecords(weapons))
        {
            if (!record.TryGetProperty("traits", out var traits) || traits.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var trait in traits.EnumerateArray().Where(trait => Int(trait, "code") == 35))
            {
                references.Add(Int(trait, "dataId"), new FusionSkillReference
                {
                    Kind = "Arma",
                    Id = Int(record, "id"),
                    Name = await context.ResolveAsync(Text(record, "name")),
                    Details = "abilità d'attacco",
                });
            }
        }
        foreach (var record in EnumerateRecords(enemies))
        {
            if (!record.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var name = await context.ResolveAsync(Text(record, "name"));
            foreach (var action in actions.EnumerateArray())
            {
                references.Add(Int(action, "skillId"), new FusionSkillReference
                {
                    Kind = "Nemico",
                    Id = Int(record, "id"),
                    Name = name,
                    Details = $"priorità {Int(action, "rating")}",
                });
            }
        }
        return references;
    }

    private static async Task<SystemTerms> LoadTermsAsync(JsonDocument? system, LoadContext context)
    {
        async Task<string[]> ListAsync(JsonElement root, string property)
        {
            if (!root.TryGetProperty(property, out var array) || array.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            var values = new List<string>();
            foreach (var item in array.EnumerateArray())
            {
                var text = item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty;
                values.Add(IconCodeRegex().Replace(await context.ResolveAsync(text), string.Empty).Trim());
            }
            return values.ToArray();
        }

        if (system?.RootElement.ValueKind != JsonValueKind.Object)
        {
            return new SystemTerms([], [], [], FallbackParamNames);
        }
        var root = system.RootElement;
        var parameters = root.TryGetProperty("terms", out var terms) && terms.ValueKind == JsonValueKind.Object
            ? await ListAsync(terms, "params")
            : [];
        return new SystemTerms(
            await ListAsync(root, "skillTypes"),
            await ListAsync(root, "elements"),
            await ListAsync(root, "weaponTypes"),
            parameters.Length >= 8 ? parameters : FallbackParamNames);
    }

    private static JsonDocument? ParseOptional(
        string? json,
        string fileName,
        List<FusionSkillDiagnostic> diagnostics)
    {
        if (json is null)
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "data.missing",
                Severity = FusionSkillDiagnosticSeverity.Warning,
                Message = $"{fileName} non trovato: i riferimenti relativi non sono risolti.",
            });
            return null;
        }
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            diagnostics.Add(new FusionSkillDiagnostic
            {
                Code = "data.invalid",
                Severity = FusionSkillDiagnosticSeverity.Error,
                Message = $"{fileName} non è un JSON valido.",
                Details = exception.Message,
            });
            return null;
        }
    }

    [GeneratedRegex(@"^\s*(?<prefix>-{2,}>?|>{2,})", RegexOptions.CultureInvariant)]
    private static partial Regex SectionHeaderRegex();

    [GeneratedRegex(@"^(hex|classe)\s*\d+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PlaceholderNameRegex();

    [GeneratedRegex(@"\bas_(?<id>\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex AddStateActionRegex();

    [GeneratedRegex(@"<tooltip=[^>]*>(.*?)</tooltip>", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex TooltipRegex();

    [GeneratedRegex(@"\\[Ii]\[\d+\]", RegexOptions.CultureInvariant)]
    private static partial Regex IconCodeRegex();

    private sealed class LoadContext(string projectPath, CompositeLocalizationTextResolver? resolver, CancellationToken cancellationToken)
    {
        private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);

        public async Task<string> ResolveAsync(string raw)
        {
            if (resolver is null || string.IsNullOrEmpty(raw) || !raw.Contains('{'))
            {
                return raw;
            }
            if (!_cache.TryGetValue(raw, out var display))
            {
                try
                {
                    display = (await resolver.ResolveAsync(projectPath, raw, cancellationToken: cancellationToken)).DisplayText;
                }
                catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
                {
                    display = raw;
                }
                _cache[raw] = display;
            }
            return display;
        }
    }

    private sealed record ParsedNote(
        IReadOnlyDictionary<string, InlineNotetagNode> Inline,
        IReadOnlyList<KeyValuePair<string, string>> Abs)
    {
        public bool Has(string tag) => Inline.ContainsKey(tag);

        public string? AbsValue(string key) => Abs
            .Where(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .FirstOrDefault();

        public string Tag(params string[] names)
        {
            foreach (var name in names)
            {
                if (Inline.TryGetValue(name, out var node))
                {
                    return node.Value?.Trim() ?? string.Empty;
                }
            }
            return string.Empty;
        }
    }

    private sealed class SkillReferences
    {
        private readonly Dictionary<int, List<FusionSkillReference>> _bySkill = [];

        public void Add(int skillId, FusionSkillReference reference)
        {
            if (skillId <= 0)
            {
                return;
            }
            if (!_bySkill.TryGetValue(skillId, out var list))
            {
                _bySkill[skillId] = list = [];
            }
            list.Add(reference);
        }

        public IReadOnlyList<FusionSkillReference> For(int skillId) =>
            _bySkill.TryGetValue(skillId, out var list) ? list : [];
    }

    private sealed class SystemTerms(string[] skillTypes, string[] elements, string[] weaponTypes, string[] parameters)
    {
        public Dictionary<int, ParsedNote> StateNotes { get; } = [];

        public Dictionary<int, int> StateMaxTurns { get; } = [];

        public string SkillType(int id) => Lookup(skillTypes, id, $"Tipo {id}");

        public string Element(int id) => Lookup(elements, id, $"Elemento {id}");

        public string WeaponType(int id) => Lookup(weaponTypes, id, $"Tipo arma {id}");

        public FusionSkillLookups BuildLookups(IReadOnlyDictionary<int, string> classes) => new()
        {
            SkillTypes = Options(skillTypes, "Nessuno"),
            Elements =
            [
                new FusionSkillOption("-1", "-1 · Attacco normale"),
                .. Options(elements, "Nessuno"),
            ],
            WeaponTypes = Options(weaponTypes, "Nessuno"),
            Classes =
            [
                new FusionSkillOption(string.Empty, "— assente"),
                .. classes.OrderBy(pair => pair.Key).Select(pair => new FusionSkillOption(
                    pair.Key.ToString(CultureInfo.InvariantCulture),
                    $"{pair.Key} · {pair.Value}")),
            ],
        };

        private static IReadOnlyList<FusionSkillOption> Options(string[] values, string zeroLabel) =>
            Enumerable.Range(0, Math.Max(values.Length, 1))
                .Select(index => new FusionSkillOption(
                    index.ToString(CultureInfo.InvariantCulture),
                    $"{index} · {(index == 0 ? zeroLabel : Lookup(values, index, $"#{index}"))}"))
                .ToArray();

        public string Param(int id) => Lookup(parameters, id, id < FallbackParamNames.Length ? FallbackParamNames[id] : $"Parametro {id}");

        private static string Lookup(string[] values, int id, string fallback) =>
            id >= 0 && id < values.Length && !string.IsNullOrWhiteSpace(values[id]) ? values[id] : fallback;
    }
}
