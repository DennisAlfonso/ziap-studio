using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ZiapStudio.Core.Documents;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Core.Models;
using ZiapStudio.Core.Notetags;
using ZiapStudio.Services.Integrations;
using ZiapStudio.Services.Localization;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>
/// Costruisce il workspace Classi: legge contratto, database e parametri dei plugin, risolve precedenze
/// e riferimenti. Sola lettura: non scrive nel progetto e non esegue JavaScript.
/// </summary>
public sealed partial class CombatWorkspaceService(FileSystemService fileSystem, CompositeLocalizationTextResolver? textResolver = null)
{
    public const string ResourceUri = "rpgmaker://database/classes";

    private static readonly string[] ParamNames =
        ["PS massimi", "PT massimi", "Potere", "Resistenza", "Numen", "Difesa Numen", "Agilità", "Recupero"];

    public bool IsFusionProject(ZiapProject project) =>
        fileSystem.FileExists(Path.Combine(project.Path, "js", "plugins", "zenkaiDevPlugins", "FHD_ClassData.js"));

    /// <summary>
    /// <paramref name="textSource"/> sostituisce la lettura da disco (lo store porta le modifiche non salvate);
    /// <paramref name="baselines"/> sono gli stati delle baseline con la protezione realmente applicata.
    /// Senza, le baseline sono mostrate come solo informative.
    /// </summary>
    public async Task<FusionClassWorkspaceDocument> LoadAsync(
        ZiapProject project, DocumentDescriptor descriptor, CancellationToken cancellationToken = default,
        Func<string, CancellationToken, Task<string?>>? textSource = null, IReadOnlyList<BaselineStatus>? baselines = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(descriptor);
        _textSource = textSource;
        if (baselines is null)
        {
            var informative = new CombatBaselineService();
            var contractText = await DiskAsync(project, CombatContract.RelativePath, cancellationToken);
            informative.Refresh(IsFusionProject(project), contractText,
                await DiskAsync(project, "data/Skills.json", cancellationToken), await DiskAsync(project, "data/States.json", cancellationToken),
                CombatContract.Parse(contractText).Contract?.BaselineSnapshot is { } approved ? await DiskAsync(project, approved.File, cancellationToken) : null);
            baselines = informative.Statuses([], enforced: false);
        }
        var load = CombatContract.Parse(await ReadAsync(project, CombatContract.RelativePath, cancellationToken));
        var builder = new Builder(load, baselines)
        {
            Skills = await ReadRecordsAsync(project, "data/Skills.json", cancellationToken),
            States = await ReadRecordsAsync(project, "data/States.json", cancellationToken),
            Classes = await ReadRecordsAsync(project, "data/Classes.json", cancellationToken),
            Weapons = await ReadRecordsAsync(project, "data/Weapons.json", cancellationToken),
            Enemies = await ReadRecordsAsync(project, "data/Enemies.json", cancellationToken),
        };
        if (textSource is not null)
        {
            builder.DiskSkills = ParseRecords(await DiskAsync(project, "data/Skills.json", cancellationToken));
            builder.DiskStates = ParseRecords(await DiskAsync(project, "data/States.json", cancellationToken));
        }
        if (load.Contract?.BaselineSnapshot is { } snapshotRef && Root(await ReadAsync(project, snapshotRef.File, cancellationToken)) is { } snapshot)
        {
            var parser = new NotetagParser();
            var snapshotRecords = (snapshot["records"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(entry => (File: entry["file"]?.ToString(), Row: JsonNode.Parse(entry["line"]?.ToString() ?? "null") as JsonObject)).Where(entry => entry.Row is not null).ToArray();
            builder.BaselineSkills = snapshotRecords.Where(entry => entry.File == "Skills").Select(entry => new CombatRecord(entry.Row!, parser)).ToDictionary(record => record.Id);
            builder.BaselineStates = snapshotRecords.Where(entry => entry.File == "States").Select(entry => new CombatRecord(entry.Row!, parser)).ToDictionary(record => record.Id);
        }
        builder.Elements = await ReadElementsAsync(project, cancellationToken);
        builder.ReferenceVersion = Root(await ReadAsync(project, "data/FHD_BalanceReference.json", cancellationToken))?["version"]?.ToString() ?? string.Empty;
        builder.FusionCombat = Root(await ReadAsync(project, "data/FusionCombat.json", cancellationToken));
        var registry = await new RpgMakerPluginRegistryService(fileSystem).LoadAsync(project, cancellationToken);
        var classData = registry.FirstOrDefault(plugin => RpgMakerPluginRegistryService.PluginNameEquals(plugin.Name, "FHD_ClassData"));
        builder.Profiles = ReadProfiles(classData?.Parameters.GetValueOrDefault("abilityProfiles"));
        builder.DefaultUnlockItem = classData?.Parameters.GetValueOrDefault("defaultUnlockItemId") ?? string.Empty;
        builder.Items = await ReadRecordsAsync(project, "data/Items.json", cancellationToken);
        await builder.ResolveNamesAsync(async raw => textResolver is null || !raw.Contains('{')
            ? raw
            : (await textResolver.ResolveAsync(project.Path, raw, cancellationToken: cancellationToken)).DisplayText);

        return new FusionClassWorkspaceDocument
        {
            Descriptor = descriptor,
            ProjectPath = project.Path,
            Workspace = CombatFormulaService.Attach(builder.Build(), load.Contract),
        };
    }

    private Func<string, CancellationToken, Task<string?>>? _textSource;

    private async Task<string?> DiskAsync(ZiapProject project, string relative, CancellationToken ct)
    {
        var path = Path.Combine(project.Path, relative.Replace('/', Path.DirectorySeparatorChar));
        return fileSystem.FileExists(path) ? await fileSystem.ReadAllTextAsync(path, ct) : null;
    }

    private async Task<string?> ReadAsync(ZiapProject project, string relative, CancellationToken ct) =>
        _textSource is null ? await DiskAsync(project, relative, ct) : await _textSource(relative, ct);

    private static JsonObject? Root(string? text) => text is null ? null : JsonNode.Parse(text) as JsonObject;

    private async Task<Dictionary<int, CombatRecord>> ReadRecordsAsync(ZiapProject project, string relative, CancellationToken ct) =>
        ParseRecords(await ReadAsync(project, relative, ct));

    private static Dictionary<int, CombatRecord> ParseRecords(string? text)
    {
        var parser = new NotetagParser();
        return (text is null ? null : JsonNode.Parse(text) as JsonArray)?.OfType<JsonObject>()
            .Select(row => new CombatRecord(row, parser)).Where(record => record.Id > 0)
            .ToDictionary(record => record.Id) ?? [];
    }

    private async Task<IReadOnlyList<string>> ReadElementsAsync(ZiapProject project, CancellationToken ct) =>
        (Root(await ReadAsync(project, "data/System.json", ct))?["elements"] as JsonArray)?
            .Select(node => node?.ToString() ?? string.Empty).ToArray() ?? [];

    private static IReadOnlyList<(int SkillId, int ClassId, int Slot, int Cost, int ItemId)> ReadProfiles(string? parameter)
    {
        if (string.IsNullOrWhiteSpace(parameter)) return [];
        try
        {
            return (JsonNode.Parse(parameter) as JsonArray ?? [])
                .Select(entry => JsonNode.Parse(entry!.GetValue<string>()) as JsonObject)
                .Where(entry => entry is not null)
                .Select(entry => (Number(entry!, "skillId"), Number(entry!, "classId"), Number(entry!, "slot"), Number(entry!, "cost"), Number(entry!, "unlockItemId")))
                .Where(profile => profile.Item1 > 0)
                .ToArray();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return [(-1, 0, 0, 0, 0)];
        }

        static int Number(JsonObject entry, string key) => int.TryParse(entry[key]?.ToString(), out var value) ? value : 0;
    }

    [GeneratedRegex("<tooltip=\"[^\"]*\">(.*?)</tooltip>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Tooltip();

    [GeneratedRegex(@"</?WordWrap>|\\[CI]\[\d+\]", RegexOptions.IgnoreCase)]
    private static partial Regex ControlCodes();

    private sealed class Builder(CombatContractLoad load, IReadOnlyList<BaselineStatus> baselines)
    {
        private readonly CombatContract? _contract = load.Contract;
        private readonly List<CombatDiagnostic> _diagnostics = [];
        private readonly ReferenceIndex _index = new();
        private readonly Dictionary<(CombatRecordKind, int), string> _names = [];
        private readonly Dictionary<(CombatRecordKind, int), string> _descriptions = [];
        private readonly Dictionary<int, List<string>> _baselineStates = [];

        public required Dictionary<int, CombatRecord> Skills { get; init; }
        public required Dictionary<int, CombatRecord> States { get; init; }
        public required Dictionary<int, CombatRecord> Classes { get; init; }
        public required Dictionary<int, CombatRecord> Weapons { get; init; }
        public required Dictionary<int, CombatRecord> Enemies { get; init; }
        public Dictionary<int, CombatRecord> Items { get; set; } = [];
        /// <summary>I record come sono sul disco, per segnalare le modifiche non salvate. Null: nessuna modifica in sospeso.</summary>
        public Dictionary<int, CombatRecord>? DiskSkills { get; set; }
        public Dictionary<int, CombatRecord>? DiskStates { get; set; }
        /// <summary>Le righe del «Primo bilanciamento — V1.0», se il contratto le dichiara e il file esiste.</summary>
        public Dictionary<int, CombatRecord>? BaselineSkills { get; set; }
        public Dictionary<int, CombatRecord>? BaselineStates { get; set; }
        private CombatBindings? _bindings;
        private CombatBindings Bindings => _bindings ??= new CombatBindings(_contract, Elements,
            States.Values.OrderBy(state => state.Id).Select(state => (state.Id, Name(CombatRecordKind.State, state.Id))).ToArray(),
            (file, id) => (file == "Skills" ? DiskSkills : DiskStates)?.GetValueOrDefault(id),
            (file, id) => (file == "Skills" ? BaselineSkills : BaselineStates)?.GetValueOrDefault(id));
        public IReadOnlyList<string> Elements { get; set; } = [];
        public string ReferenceVersion { get; set; } = string.Empty;
        public JsonObject? FusionCombat { get; set; }
        public IReadOnlyList<(int SkillId, int ClassId, int Slot, int Cost, int ItemId)> Profiles { get; set; } = [];
        public string DefaultUnlockItem { get; set; } = string.Empty;
        private string DefaultUnlockItemName { get; set; } = string.Empty;

        public async Task ResolveNamesAsync(Func<string, Task<string>> resolve)
        {
            foreach (var (kind, records) in new[]
            {
                (CombatRecordKind.Class, Classes), (CombatRecordKind.Skill, Skills), (CombatRecordKind.State, States),
                (CombatRecordKind.Weapon, Weapons), (CombatRecordKind.Enemy, Enemies),
            })
            {
                foreach (var record in records.Values.Where(record => record.Name.Length > 0))
                {
                    _names[(kind, record.Id)] = Clean(await resolve(record.Name));
                }
            }
            foreach (var skill in Skills.Values.Where(IsClassSkill))
            {
                _descriptions[(CombatRecordKind.Skill, skill.Id)] = Clean(await resolve(CombatRecord.Text(skill.Row, "description")));
            }
            if (int.TryParse(DefaultUnlockItem, out var itemId) && Items.TryGetValue(itemId, out var item))
            {
                DefaultUnlockItemName = Clean(await resolve(item.Name));
            }
            foreach (var record in Classes.Values)
            {
                if (record.Tag("fhd_class_description") is { } text)
                {
                    _descriptions[(CombatRecordKind.Class, record.Id)] = Clean(await resolve(text));
                }
            }
        }

        private static string Clean(string text) =>
            ControlCodes().Replace(Tooltip().Replace(text ?? string.Empty, "$1"), string.Empty).Replace("\\n", "\n").Trim();

        private string Name(CombatRecordKind kind, int id) => _names.GetValueOrDefault((kind, id), $"#{id}");

        private bool IsClassSkill(CombatRecord skill) => ClassOf(skill) > 0;

        private int ClassOf(CombatRecord skill)
        {
            var profile = Profiles.FirstOrDefault(candidate => candidate.SkillId == skill.Id);
            if (profile.ClassId > 0) return profile.ClassId;
            return int.TryParse(skill.Tag("fhd_class"), out var id) ? id : 0;
        }

        private int SlotOf(CombatRecord skill)
        {
            var profile = Profiles.FirstOrDefault(candidate => candidate.SkillId == skill.Id);
            return profile.Slot > 0 ? profile.Slot : int.TryParse(skill.Tag("fhd_class_slot"), out var slot) ? slot : 0;
        }

        /// <summary>Vero solo se la baseline esiste ed è bloccata: sbloccata, i suoi campi tornano modificabili.</summary>
        private bool Locked(int skillId) => Baseline(skillId) is { Length: > 0 } name && (baselines.FirstOrDefault(status => status.Name == name)?.Protected ?? false);

        private bool StateLocked(int stateId) => _baselineStates.TryGetValue(stateId, out var names)
            && names.Any(name => baselines.FirstOrDefault(status => status.Name == name)?.Protected ?? false);

        private string Baseline(int skillId) => _contract?.Baselines.FirstOrDefault(entry => entry.SkillId == skillId)?.Name ?? string.Empty;

        public CombatWorkspace Build()
        {
            if (load.Status != CombatContractStatus.Loaded)
            {
                _diagnostics.Add(new("warning", "contract." + load.Status.ToString().ToLowerInvariant(), load.Message));
            }
            if (Profiles.Count > 0)
            {
                _diagnostics.Add(new("warning", "plugin.ability-profiles", Profiles.Any(profile => profile.SkillId < 0)
                    ? "Il parametro abilityProfiles di FHD_ClassData è valorizzato ma illeggibile: classe, slot, costo e oggetto di sblocco non sono risolti."
                    : $"Il parametro abilityProfiles di FHD_ClassData prevale sui tag per {Profiles.Count} abilità: è mostrato il valore effettivo."));
            }
            BuildReferences();

            var classIds = _contract?.Scope.ClassIds ?? Skills.Values.Select(ClassOf)
                .Concat(Classes.Values.Where(record => record.Tags.Keys.Any(key => key.StartsWith("fhd_class", StringComparison.OrdinalIgnoreCase))).Select(record => record.Id))
                .Where(id => id > 0).Distinct().Order().ToArray();
            var classes = classIds.Where(Classes.ContainsKey).Select(id => BuildClass(Classes[id])).ToArray();
            var stateIds = classes.SelectMany(entry => entry.StateIds)
                .Concat(_contract?.Scope.StateIds ?? []).Distinct().Order().ToArray();
            return new CombatWorkspace
            {
                ContractStatus = load.Status.ToString(),
                ContractMessage = load.Message,
                ReferenceMessage = ReferenceVersion.Length > 0
                    ? $"Riferimento Normale {ReferenceVersion} · protetto, non modificabile"
                    : "Riferimento Normale non trovato",
                Classes = classes,
                States = stateIds.Where(States.ContainsKey).Select(id => BuildState(States[id])).ToArray(),
                Baselines = baselines,
                Diagnostics = _diagnostics.Distinct().OrderBy(entry => entry.Severity == "error" ? 0 : entry.Severity == "warning" ? 1 : 2)
                    .ThenBy(entry => entry.SkillId ?? entry.StateId ?? 0).ToArray(),
            };
        }

        // ---- Riferimenti ----------------------------------------------------------------------------

        private static readonly (string Tag, CombatRelation Relation, string How)[] StateTags =
        [
            ("FHD_SELF_STATE", CombatRelation.Apply, "su chi usa l'abilità"),
            ("FHD_RESSAW_SELF_STATE", CombatRelation.Apply, "su Yato al rilascio"),
            ("FHD_SPIRIT_DATA", CombatRelation.Apply, "marchio Spirito"),
            ("FHD_WHISPER_DATA", CombatRelation.Apply, "marchio Sussurro"),
            ("FHD_REMOVE_TARGET_STATES", CombatRelation.Consume, "rimosso dal bersaglio"),
        ];

        private void BuildReferences()
        {
            foreach (var record in Classes.Values)
            {
                foreach (var learning in (record.Row["learnings"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    _index.Add(new(CombatRecordKind.Class, record.Id), new(CombatRecordKind.Skill, CombatRecord.Int(learning, "skillId")),
                        CombatRelation.Learns, $"apprende al livello {CombatRecord.Int(learning, "level")}");
                }
            }
            foreach (var skill in Skills.Values)
            {
                var from = new RecordRef(CombatRecordKind.Skill, skill.Id);
                if (ClassOf(skill) is > 0 and var classId)
                {
                    _index.Add(new(CombatRecordKind.Class, classId), from, CombatRelation.Uses, "abilità della classe");
                }
                foreach (var effect in skill.Entries("effects").Where(effect => effect.Code is 21 or 22))
                {
                    _index.Add(from, new(CombatRecordKind.State, effect.DataId),
                        effect.Code == 21 ? CombatRelation.Apply : CombatRelation.Consume, "effetto dell'abilità");
                }
                foreach (var (tag, relation, how) in StateTags)
                {
                    foreach (var id in skill.TagIds(tag)) _index.Add(from, new(CombatRecordKind.State, id), relation, how);
                }
            }
            foreach (var state in States.Values)
            {
                foreach (var tag in new[] { "FHD_SPIRIT_REQUIRED_STATE", "FHD_WHISPER_REQUIRED_STATE" })
                {
                    foreach (var id in state.TagIds(tag))
                    {
                        _index.Add(new(CombatRecordKind.State, state.Id), new(CombatRecordKind.State, id), CombatRelation.Interact, "richiede questo stato");
                    }
                }
            }
            foreach (var link in _contract?.Links ?? [])
            {
                var relation = link.Kind switch { "apply" => CombatRelation.Apply, "consume" => CombatRelation.Consume, _ => CombatRelation.Interact };
                _index.Add(new(CombatRecordKind.Skill, link.SkillId), new(CombatRecordKind.State, link.StateId), relation, link.How);
            }
            foreach (var weapon in Weapons.Values.Where(weapon => weapon.Name.Length > 0))
            {
                var from = new RecordRef(CombatRecordKind.Weapon, weapon.Id);
                foreach (var id in weapon.Entries("traits").Where(trait => trait.Code == 35).Select(trait => trait.DataId)
                             .Concat(weapon.TagIds("meleeComboSkills")).Concat(weapon.TagIds("meleeHeavySkill")))
                {
                    _index.Add(from, new(CombatRecordKind.Skill, id), CombatRelation.Uses, "mossa dell'arma");
                }
            }
            foreach (var enemy in Enemies.Values.Where(enemy => enemy.Name.Length > 0))
            {
                foreach (var action in (enemy.Row["actions"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    _index.Add(new(CombatRecordKind.Enemy, enemy.Id), new(CombatRecordKind.Skill, CombatRecord.Int(action, "skillId")),
                        CombatRelation.Uses, "azione del nemico");
                }
            }
            AddFusionCombatUses(FusionCombat, 0);
            foreach (var skill in Skills.Values.Where(skill => Baseline(skill.Id).Length > 0))
            {
                foreach (var reference in _index.From(new(CombatRecordKind.Skill, skill.Id)).Where(reference => reference.To.Kind == CombatRecordKind.State))
                {
                    if (!_baselineStates.TryGetValue(reference.To.Id, out var names)) _baselineStates[reference.To.Id] = names = [];
                    if (!names.Contains(Baseline(skill.Id))) names.Add(Baseline(skill.Id));
                }
            }
        }

        /// <summary>FusionCombat.json: ogni <c>skillId</c> dentro un nemico o un boss è un uso dell'abilità.</summary>
        private void AddFusionCombatUses(JsonNode? node, int owner)
        {
            switch (node)
            {
                case JsonObject entry:
                    var enemy = CombatRecord.Int(entry, "enemyId");
                    if (enemy > 0) owner = enemy;
                    if (CombatRecord.Int(entry, "skillId") is > 0 and var skill && owner > 0)
                    {
                        _index.Add(new(CombatRecordKind.Boss, owner), new(CombatRecordKind.Skill, skill), CombatRelation.Uses, "FusionCombat.json");
                    }
                    foreach (var child in entry) AddFusionCombatUses(child.Value, owner);
                    break;
                case JsonArray array:
                    foreach (var child in array) AddFusionCombatUses(child, owner);
                    break;
            }
        }

        private IReadOnlyList<CombatUse> Uses(RecordRef target) => _index.To(target).Select(reference => new CombatUse(
            KindLabel(reference.From.Kind), reference.From.Id,
            Name(reference.From.Kind == CombatRecordKind.Boss ? CombatRecordKind.Enemy : reference.From.Kind, reference.From.Id),
            RelationLabel(reference.Relation), reference.How)).ToArray();

        private static string KindLabel(CombatRecordKind kind) => kind switch
        {
            CombatRecordKind.Class => "Classe",
            CombatRecordKind.Skill => "Abilità",
            CombatRecordKind.State => "Stato",
            CombatRecordKind.Weapon => "Arma",
            CombatRecordKind.Boss => "Boss",
            _ => "Nemico",
        };

        private static string RelationLabel(CombatRelation relation) => relation switch
        {
            CombatRelation.Learns => "apprende",
            CombatRelation.Uses => "usa",
            CombatRelation.Apply => "applica",
            CombatRelation.Consume => "consuma",
            _ => "interagisce",
        };

        // ---- Campi ----------------------------------------------------------------------------------

        private static string StatList(IReadOnlyList<string> stats)
        {
            var names = string.Join(" + ", stats.Select(CombatDamageFormulas.StatName));
            return stats.Count > 1 ? $"({names})" : names;
        }

        private static string Invariant(double value) => value.ToString("0.####", CultureInfo.GetCultureInfo("it-IT"));

        private static bool TryNumber(string? raw, out double number) =>
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out number);

        private string StateName(int id) => States.ContainsKey(id) ? $"{Name(CombatRecordKind.State, id)} ({id})" : $"stato {id} (mancante)";

        private string Format(string? raw, string unit, double? scale = null)
        {
            var text = raw ?? string.Empty;
            if (unit == "flag") return text is "0" or "false" ? "No" : "Sì";
            if (unit is "stat") return CombatDamageFormulas.StatName(text);
            if (unit is "stateIds" or "stateId")
            {
                var ids = Regex.Matches(text, @"\d+").Select(match => int.Parse(match.Value)).ToArray();
                return ids.Length == 0 ? text : string.Join(", ", ids.Select(StateName));
            }
            if (!TryNumber(text, out var number))
            {
                var parts = text.Split(',');
                return unit is "multiplier" or "ratio" or "rate" && parts.Length > 1 && parts.All(part => TryNumber(part, out _))
                    ? string.Join(" · ", parts.Select(part => Format(part, unit, scale))) : text;
            }
            if (scale is > 0) number /= scale.Value;
            return unit switch
            {
                "multiplier" or "ratio" or "rate" => Invariant(number * 100) + "%",
                "percent" => Invariant(number) + "%",
                "seconds" => Invariant(number) + " s",
                "milliseconds" => Invariant(number) + " ms",
                "frames" => Invariant(number) + " fotogrammi",
                "tiles" => Invariant(number) + " caselle",
                "degrees" => Invariant(number) + "°",
                "pixels" => Invariant(number) + " px",
                "hexCharge" => Invariant(number) + (number == 1 ? " carica Hex" : " cariche Hex"),
                "elementId" => number == 0 ? CombatBindings.NoElement : number > 0 && number < Elements.Count ? Elements[(int)number] : Invariant(number),
                _ => Invariant(number),
            };
        }

        private static string NextPhase(bool editable, bool baseline) =>
            !editable ? CombatNextPhase.ReadOnly : baseline ? CombatNextPhase.Protected : CombatNextPhase.Editable;

        /// <summary>Un campo letto da un notetag: provenienza e unità vengono dal contratto, non da Studio.</summary>
        private CombatField TagField(string file, CombatRecord record, string name, bool baseline)
        {
            var tag = _contract?.FindTag(name);
            var table = file.StartsWith("Skills", StringComparison.Ordinal) ? "Skills" : "States";
            var mask = table == "States" ? StateTagMask(record, name) : SkillTagMask(record, name);
            var edit = mask is null ? Bindings.Tag(table, record, name) : null;
            var raw = record.Tag(name) ?? string.Empty;
            var suffix = tag?.Suffix == "stateId" && name.Length > tag.Name.Length ? name[(tag.Name.Length + 1)..] : string.Empty;
            return new CombatField
            {
                Label = tag is null ? name : suffix.Length > 0 && int.TryParse(suffix, out var stateId) ? $"{tag.Label} · {StateName(stateId)}" : tag.Label,
                Value = tag is null ? raw : Format(raw, tag.Unit, tag.Scale),
                Provenance = tag?.Provenance ?? CombatProvenance.Unverified,
                Source = $"{file} #{record.Id} <{name}>",
                Edit = edit,
                Unused = mask is not null,
                NextPhase = NextPhase(edit is not null, baseline),
                Note = mask ?? tag?.Note ?? (tag is null && _contract is not null ? "Tag non dichiarato nel contratto: non certo."
                    : tag is { Unit: "multiplier" } && name.StartsWith("FHD_B2_", StringComparison.OrdinalIgnoreCase)
                        ? "Moltiplicatore sul riferimento Normale (scala B2): non è una percentuale della statistica attuale."
                        : string.Empty),
            };
        }

        /// <summary>
        /// Un campo calcolato o descrittivo. È modificabile soltanto se ha un collegamento di modifica (<paramref name="edit"/>):
        /// il vecchio indicatore <paramref name="editable"/> non basta più, così nessun campo promette ciò che Studio non sa scrivere.
        /// </summary>
        private static CombatField Plain(string label, string value, string provenance, string source, bool editable = false,
            bool baseline = false, string note = "", bool unused = false, IReadOnlyList<PrecedenceStep>? precedence = null,
            CombatEditBinding? edit = null) => new()
        {
            Label = label,
            Value = value,
            Provenance = provenance,
            Source = source,
            Edit = edit,
            NextPhase = NextPhase(edit is not null, baseline),
            Note = note,
            Unused = unused,
            Precedence = precedence ?? [],
        };

        private CombatField? Effective(string ruleId, CombatRecord? skill, CombatRecord state, string unit)
        {
            if (_contract?.Rule(ruleId) is not { } rule) return null;
            var maxTurns = CombatRecord.Int(state.Row, "maxTurns");
            var value = CombatPrecedenceResolver.Resolve(rule, name => skill?.Tag(name), state.Tag, maxTurns, state.Id);
            var winner = value.Source.Split(':');
            var source = winner[0] switch
            {
                "skill" => $"Skills.json #{skill!.Id} <{winner[1]}>",
                "state" => winner[1] == "maxTurns" ? $"States.json #{state.Id} maxTurns" : $"States.json #{state.Id} <{winner[1]}>",
                _ => "valore predefinito del plugin",
            };
            CombatEditBinding? edit = winner[0] switch
            {
                "skill" when skill is not null => Bindings.Tag("Skills", skill, winner[1]),
                "state" when winner[1] == "maxTurns" => Bindings.Prop("States", state, "maxTurns", "integer", "s", 0, 3600),
                "state" => Bindings.Tag("States", state, winner[1]),
                _ => null,
            };
            var owner = winner[0] == "skill" && skill is not null ? Locked(skill.Id) : StateLocked(state.Id);
            return Plain(rule.Label, Format(value.Value, unit), winner[0] == "default" ? CombatProvenance.Code : CombatProvenance.Derived, source,
                precedence: value.Steps, edit: edit, baseline: owner,
                note: winner[0] == "default" ? "Valore predefinito del plugin: nessun dato da modificare." : string.Empty);
        }

        // ---- Classi ---------------------------------------------------------------------------------

        private CombatClass BuildClass(CombatRecord record)
        {
            var file = "Classes.json";
            var name = Name(CombatRecordKind.Class, record.Id);
            var skills = Skills.Values.Where(skill => ClassOf(skill) == record.Id).OrderBy(skill => SlotOf(skill) is > 0 and var slot ? slot : 999)
                .ThenBy(skill => skill.Id).ToArray();
            foreach (var group in skills.GroupBy(SlotOf).Where(group => group.Key > 0 && group.Count() > 1))
            {
                _diagnostics.Add(new("error", "class.slot-duplicate",
                    $"{name}: lo slot {group.Key} è usato da {string.Join(", ", group.Select(skill => Name(CombatRecordKind.Skill, skill.Id)))}.", record.Id));
            }
            var general = new List<CombatField>
            {
                Plain("Nome", name, CombatProvenance.Data, $"{file} #{record.Id} name", note: "Testo: competenza di Localizzazione."),
                Plain("Descrizione", _descriptions.GetValueOrDefault((CombatRecordKind.Class, record.Id), "—"), CombatProvenance.Data,
                    $"{file} #{record.Id} <fhd_class_description>", note: "Testo: competenza di Localizzazione."),
            };
            if (int.TryParse(record.Tag("fhd_class_element"), out var element))
            {
                general.Add(Plain("Elemento", Format(element.ToString(CultureInfo.InvariantCulture), "elementId"), CombatProvenance.Data,
                    $"{file} #{record.Id} <fhd_class_element>"));
            }
            general.Add(Plain("Richiede lo sblocco esplicito", record.Tag("fhd_class_explicit_unlock") is null ? "No" : "Sì", CombatProvenance.Data,
                $"{file} #{record.Id} <fhd_class_explicit_unlock>"));
            var learned = _index.From(new(CombatRecordKind.Class, record.Id)).Where(reference => reference.Relation == CombatRelation.Learns)
                .Select(reference => Name(CombatRecordKind.Skill, reference.To.Id)).ToArray();
            general.Add(Plain("Apprese con la classe RPG Maker", learned.Length == 0 ? "Nessuna" : string.Join(", ", learned),
                CombatProvenance.Data, $"{file} #{record.Id} learnings"));
            general.Add(Plain("Profili abilità del plugin", Profiles.Count == 0 ? "Nessuno" : $"{Profiles.Count} (prevalgono sui tag)",
                CombatProvenance.Param, "plugins.js FHD_ClassData abilityProfiles"));
            general.Add(Plain("Oggetto di sblocco predefinito",
                DefaultUnlockItemName.Length > 0 ? $"{DefaultUnlockItemName} ({DefaultUnlockItem})" : DefaultUnlockItem,
                CombatProvenance.Param, "plugins.js FHD_ClassData defaultUnlockItemId"));

            var abilities = skills.Select(skill => BuildAbility(record.Id, skill)).ToArray();
            var placeholders = abilities.Length > 0 ? [] : PlaceholdersFor(record.Id);
            return new CombatClass
            {
                Id = record.Id,
                Name = name,
                Accent = record.Tag("fhd_class_accent") ?? string.Empty,
                IconIndex = int.TryParse(record.Tag("fhd_class_icon"), out var icon) ? icon : 0,
                General = general,
                Progression = BuildProgression(record),
                Abilities = abilities,
                StateIds = abilities.SelectMany(ability => ability.Effects).Select(effect => effect.StateId).Distinct().Order().ToArray(),
                Placeholders = placeholders,
            };
        }

        /// <summary>I record senza &lt;fhd_class&gt; che il database raccoglie sotto l'intestazione della classe.</summary>
        private IReadOnlyList<string> PlaceholdersFor(int classId)
        {
            var headers = Skills.Values.Where(skill => skill.Name.StartsWith("--->", StringComparison.Ordinal)).OrderBy(skill => skill.Id).ToArray();
            // La sezione di una classe è quella che segue l'ultima abilità di una classe precedente, nell'ordine del database.
            var assigned = Skills.Values.Where(skill => ClassOf(skill) > 0 && ClassOf(skill) < classId).Select(skill => skill.Id).DefaultIfEmpty(0).Max();
            var after = headers.Where(header => header.Id > assigned).ToArray();
            var index = classId - (Skills.Values.Where(skill => ClassOf(skill) > 0 && ClassOf(skill) < classId).Select(ClassOf).DefaultIfEmpty(0).Max() + 1);
            if (index < 0 || index >= after.Length) return [];
            var start = after[index].Id;
            var end = headers.Where(header => header.Id > start).Select(header => header.Id).DefaultIfEmpty(int.MaxValue).Min();
            return Skills.Values.Where(skill => skill.Id > start && skill.Id < end && skill.Name.Length > 0 && ClassOf(skill) == 0)
                .OrderBy(skill => skill.Id)
                .Select(skill => $"#{skill.Id} «{Name(CombatRecordKind.Skill, skill.Id)}» · sezione «{after[index].Name.TrimStart('-', '>', ' ')}»")
                .ToArray();
        }

        private CombatProgression BuildProgression(CombatRecord record)
        {
            var table = record.Row["params"] as JsonArray;
            var length = (table?.FirstOrDefault() as JsonArray)?.Count ?? 0;
            var levels = new[] { 1, 2, 5, 10, 20, 30, 40, 50, 99 }.Where(level => level < length).ToArray();
            var curves = Enumerable.Range(0, table?.Count ?? 0).Select(param => new CombatCurve(
                param < ParamNames.Length ? ParamNames[param] : $"Parametro {param}",
                levels.Select(level => int.TryParse((table![param] as JsonArray)?[level]?.ToString(), out var value) ? value : 0).ToArray())).ToArray();
            var fields = new List<CombatField>();
            if (record.Tag("cp[1]") is { } mastery)
            {
                fields.Add(Plain("Maestria Hex", mastery, CombatProvenance.Unverified, $"Classes.json #{record.Id} <cp[1]>",
                    note: "Curva di JJMENET_CustomParametersPlus, mostrata come è scritta."));
            }
            var exp = record.Row["expParams"] as JsonArray;
            if (exp is not null)
            {
                fields.Add(Plain("Curva esperienza", string.Join(" · ", exp.Select(node => node?.ToString())), CombatProvenance.Data,
                    $"Classes.json #{record.Id} expParams"));
            }
            return new CombatProgression(levels, curves, fields,
                "Sola lettura: da queste curve dipendono il riferimento Normale e lo scaling dei nemici.");
        }

        // ---- Abilità --------------------------------------------------------------------------------

        /// <summary>La formula descritta dal contratto con i coefficienti del database al posto dei nomi dei tag.</summary>
        private string WithValues(CombatDamageOverride entry, CombatRecord skill) => entry.Uses
            .OrderByDescending(name => name.Length)
            .Where(name => skill.Tag(name) is not null)
            .Aggregate(entry.Formula, (text, name) => text.Replace(name, Format(skill.Tag(name), _contract!.FindTag(name)?.Unit ?? "number"), StringComparison.Ordinal));

        private string Raw(CombatRecord skill, string name) => skill.Tag(name) ?? string.Empty;

        private CombatAbility BuildAbility(int classId, CombatRecord skill)
        {
            var baseline = Baseline(skill.Id);
            var locked = Locked(skill.Id);
            var row = skill.Row;
            var source = $"Skills.json #{skill.Id}";
            var damage = row["damage"] as JsonObject;
            var formula = CombatRecord.Text(damage, "formula");
            var damageType = CombatRecord.Int(damage, "type");
            var stypeId = CombatRecord.Int(row, "stypeId");
            var isHex = stypeId == 3 && TryNumber(skill.Tag("tpu_cost"), out var tpu) && tpu == 10000;
            var overridden = _contract?.DamageOverrides.FirstOrDefault(entry => entry.SkillId == skill.Id);
            var hasB2 = skill.Tag("FHD_B2_STAT") is not null && (skill.Tag("FHD_B2_INITIAL") is not null || skill.Tag("FHD_B2_DOT") is not null);
            var direct = damageType != 0 && formula.Trim() is not ("" or "0");
            var m0 = CombatDamageFormulas.RecognizeM0(formula);
            var kind = overridden is not null ? CombatDamageKind.Plugin
                : hasB2 && formula.Contains("BalanceScale", StringComparison.Ordinal) ? CombatDamageKind.B2
                : !direct ? CombatDamageKind.None
                : m0 is not null ? CombatDamageKind.M0
                : CombatDamageKind.Formula;

            var b2Stat = CombatDamageFormulas.StatName(Raw(skill, "FHD_B2_STAT"));
            var impacts = ImpactsOf(skill, kind != CombatDamageKind.None);
            var summary = kind switch
            {
                CombatDamageKind.Plugin => "Calcolato dal plugin: " + WithValues(overridden!, skill),
                CombatDamageKind.B2 => $"B2 {Format(Raw(skill, "FHD_B2_INITIAL"), "multiplier")} · {b2Stat}" + (impacts.Count > 1 ? " per impatto" : string.Empty),
                CombatDamageKind.M0 => $"{Invariant(m0!.Coefficient * 100)}% di {StatList(m0.Stats)} attuale" + (impacts.Count > 1 ? " per impatto" : string.Empty) +
                    (hasB2 ? " (colpo M0; la Combustione è B2)" : string.Empty),
                CombatDamageKind.Formula => "Formula non riconosciuta: " + formula,
                _ => "Nessun danno diretto",
            };

            var damageFields = new List<CombatField>
            {
                Plain("Modello", kind switch
                {
                    CombatDamageKind.Plugin => "Plugin", CombatDamageKind.B2 => "B2", CombatDamageKind.M0 => "M0",
                    CombatDamageKind.Formula => "Formula", _ => "Nessuno",
                }, CombatProvenance.Derived, source),
            };
            if (overridden is not null)
            {
                damageFields.Add(Plain("Calcolo usato dal gioco", overridden.Formula, CombatProvenance.Code, overridden.Consumer));
                damageFields.AddRange(overridden.Uses.Where(name => skill.Tag(name) is not null)
                    .Select(name => TagField("Skills.json", skill, name, locked)));
                _diagnostics.Add(new("info", "skill.formula-unused",
                    $"{Name(CombatRecordKind.Skill, skill.Id)}: la formula di RPG Maker non è usata dal gioco.", classId, skill.Id));
            }
            if (formula.Length > 0 && damageType != 0 || overridden is not null)
            {
                damageFields.Add(Plain("Formula di RPG Maker", formula, overridden is not null ? CombatProvenance.Descriptive : CombatProvenance.Data,
                    $"{source} damage.formula", baseline: locked,
                    unused: overridden is not null,
                    note: overridden is not null ? "Non utilizzata: il plugin calcola il danno." :
                        kind == CombatDamageKind.B2 ? "Richiama la scala B2: i coefficienti sono i tag qui sotto." :
                        "Studio non modifica formule JavaScript: per una formula riconosciuta si cambia il coefficiente."));
            }
            if (m0 is not null && overridden is null)
            {
                damageFields.Add(Plain("Coefficiente M0", $"{Invariant(m0.Coefficient * 100)}% di {StatList(m0.Stats)} attuale, minimo {Invariant(m0.Minimum)}",
                    CombatProvenance.Derived, $"{source} damage.formula", baseline: locked, edit: Bindings.M0(skill, m0),
                    note: "Percentuale diretta della statistica attuale del lanciatore al momento del colpo."));
            }
            damageFields.AddRange(skill.Tags.Keys.Where(name => name.StartsWith("FHD_B2_", StringComparison.OrdinalIgnoreCase))
                .Select(name => TagField("Skills.json", skill, name, locked)));
            if (hasB2 && skill.Tag("FHD_B2_WEIGHT") is null)
            {
                damageFields.Add(Plain("B2 · peso della statistica", "50%", CombatProvenance.Code, "FHD_BalanceScale (predefinito)"));
            }
            damageFields.Add(Plain("Il coefficiente vale per", impacts.Count > 1
                    ? $"ogni impatto: {impacts.Text}" : "un colpo singolo", CombatProvenance.Derived, source,
                note: impacts.Count > 1 ? "Gli impatti sono quelli configurati nei dati: quanti ne riceve un bersaglio dipende da bersagli, distribuzione, evasione e immunità." : string.Empty));
            if (damageType != 0)
            {
                damageFields.Add(Plain("Tipo di colpo", CombatRecord.Int(row, "hitType") switch { 1 => "Fisico", 2 => "Magico", _ => "Certo" },
                    CombatProvenance.Data, $"{source} hitType", baseline: locked,
                    edit: Bindings.Prop("Skills", skill, "hitType", "select", string.Empty, null, null,
                        [new("0", "Certo"), new("1", "Fisico"), new("2", "Magico")])));
                damageFields.Add(Plain("Elemento", Format(Invariant(CombatRecord.Int(damage, "elementId")), "elementId"), CombatProvenance.Data,
                    $"{source} damage.elementId", baseline: locked,
                    edit: Bindings.Prop("Skills", skill, "damage.elementId", "select", string.Empty, null, null, Bindings.ElementChoices())));
                damageFields.Add(Plain("Critico", damage?["critical"]?.ToString() == "true" ? "Sì" : "No", CombatProvenance.Data,
                    $"{source} damage.critical", baseline: locked,
                    edit: Bindings.Prop("Skills", skill, "damage.critical", "boolean", string.Empty, null, null)));
                damageFields.Add(Plain("Varianza", Invariant(CombatRecord.Int(damage, "variance")) + "%", CombatProvenance.Data,
                    $"{source} damage.variance", baseline: locked,
                    edit: Bindings.Prop("Skills", skill, "damage.variance", "integer", "%", 0, 100)));
            }

            var profile = Profiles.FirstOrDefault(candidate => candidate.SkillId == skill.Id);
            var mp = CombatRecord.Int(row, "mpCost");
            var cost = isHex ? Format(Raw(skill, "tpu_cost"), "hexCharge", 10000) : $"{mp} PT";
            var cooldown = skill.Abs.TryGetValue("reloadTime", out var reload) ? Format(reload, "seconds") : "—";
            var costFields = new List<CombatField>
            {
                Plain("Costo PT", $"{mp} PT", CombatProvenance.Data, $"{source} mpCost", baseline: locked,
                    edit: Bindings.Prop("Skills", skill, "mpCost", "integer", "PT", 0, 9999)),
            };
            if (skill.Tag("tpu_cost") is not null) costFields.Add(TagField("Skills.json", skill, "tpu_cost", locked));
            var timingFields = new List<CombatField>();
            var geometryFields = new List<CombatField>();
            foreach (var key in _contract?.AbsKeys ?? skill.Abs.Keys.Select(name => new CombatAbsKey(name, name, "number")).ToArray())
            {
                if (!skill.Abs.TryGetValue(key.Name, out var value)) continue;
                var timing = key.Name is "actionStartDelay" or "reloadTime" or "repeat" or "repeatOnUse" or "repeatDelay";
                (timing ? timingFields : geometryFields).Add(Plain(key.Label, Format(value, key.Unit), _contract is null ? CombatProvenance.Unverified : CombatProvenance.Data,
                    $"{source} <ABS> {key.Name}", baseline: locked, edit: Bindings.Abs(skill, key.Name)));
            }
            foreach (var key in skill.Abs.Keys.Where(key => _contract is not null &&
                         !_contract.AbsKeys.Any(known => known.Name.Equals(key, StringComparison.OrdinalIgnoreCase))))
            {
                geometryFields.Add(Plain(key, skill.Abs[key], CombatProvenance.Unverified, $"{source} <ABS> {key}", note: "Chiave non dichiarata nel contratto."));
                _diagnostics.Add(new("warning", "contract.abs-unverified", $"Chiave ABS non dichiarata: {key}.", classId, skill.Id));
            }

            // Punto frontale libero (FACING_POINT): modalità strutturale in sola lettura; la distanza resta un tag modificabile (gruppo «Mira»).
            if (string.Equals(skill.Tag("FHD_AUTO_TARGET"), "FACING_POINT", StringComparison.OrdinalIgnoreCase))
            {
                var distance = skill.Tag("FHD_AUTO_TARGET_DISTANCE") is { Length: > 0 } configured ? configured : "3";
                var radius = skill.Abs.TryGetValue("radius", out var areaRadius) ? areaRadius : "—";
                var reach = skill.Abs.TryGetValue("range", out var areaRange) ? areaRange : "—";
                geometryFields.Insert(0, Plain("Punto frontale libero",
                    $"area a {distance} caselle davanti a chi lancia · raggio {radius} · portata {reach} · nessun bersaglio obbligatorio",
                    CombatProvenance.Data, $"{source} <FHD_AUTO_TARGET>",
                    note: "La modalità è strutturale e resta in sola lettura; la distanza si modifica da «Mira · distanza del punto frontale»."));
            }

            var unlock = new List<CombatField>
            {
                Plain("Classe", Name(CombatRecordKind.Class, classId), profile.ClassId > 0 ? CombatProvenance.Param : CombatProvenance.Data,
                    profile.ClassId > 0 ? "plugins.js FHD_ClassData abilityProfiles" : $"{source} <fhd_class>",
                    baseline: locked, note: profile.ClassId <= 0 ? "L'assegnazione alla classe si cambia dal database: Studio non la modifica." : string.Empty),
                Plain("Posizione", Invariant(SlotOf(skill)), profile.Slot > 0 ? CombatProvenance.Param : CombatProvenance.Data,
                    profile.Slot > 0 ? "plugins.js FHD_ClassData abilityProfiles" : $"{source} <fhd_class_slot>",
                    baseline: locked, edit: profile.Slot <= 0 ? Bindings.Tag("Skills", skill, "fhd_class_slot") : null,
                    note: profile.Slot > 0 ? "Fissata dal parametro del plugin: il tag dell'abilità non ha effetto." : string.Empty),
            };
            var tagCost = int.TryParse(skill.Tag("fhd_class_cost"), out var parsedCost) ? parsedCost : 0;
            unlock.Add(Plain("Costo di sblocco", (profile.Cost > 0 ? profile.Cost : tagCost) is > 0 and var crystals ? $"{crystals}" : "Gratuita con la classe",
                profile.Cost > 0 ? CombatProvenance.Param : CombatProvenance.Data,
                profile.Cost > 0 ? "plugins.js FHD_ClassData abilityProfiles" : $"{source} <fhd_class_cost>",
                baseline: locked, edit: profile.Cost <= 0 ? Bindings.Tag("Skills", skill, "fhd_class_cost") : null,
                note: profile.Cost > 0 ? $"Il tag dell'abilità ({tagCost}) non ha effetto." : string.Empty));

            var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fhd_class", "fhd_class_slot", "fhd_class_cost", "tpu_cost" };
            handled.UnionWith(overridden?.Uses ?? []);
            var groups = skill.Tags.Keys
                .Where(name => !handled.Contains(name) && !name.StartsWith("FHD_B2_", StringComparison.OrdinalIgnoreCase))
                .GroupBy(FunctionOf)
                .OrderBy(group => Array.IndexOf(GroupOrder, group.Key) is >= 0 and var order ? order : 99)
                .Select(group => new CombatSection(GroupTitle(group.Key), group.Select(name => TagField("Skills.json", skill, name, locked)).ToArray()))
                .ToList();
            foreach (var name in skill.Tags.Keys.Where(name => _contract is not null && _contract.FindTag(name) is null))
            {
                _diagnostics.Add(new("warning", "contract.tag-unverified", $"Tag non dichiarato nel contratto: <{name}>.", classId, skill.Id));
            }
            if (skill.HasUnparsedTag)
            {
                _diagnostics.Add(new("warning", "note.inline-tag",
                    $"{Name(CombatRecordKind.Skill, skill.Id)}: un tag non è su una riga propria e Studio non lo legge.", classId, skill.Id));
            }

            var effects = BuildEffects(classId, skill);
            var sections = new List<CombatSection>
            {
                new("Danno", damageFields),
                new("Costi", costFields),
                new("Tempi", timingFields),
                new("Geometria e area", geometryFields),
            };
            sections.AddRange(groups);
            sections.Add(new CombatSection("Sblocco", unlock));

            var dot = effects.SelectMany(effect => effect.Fields).Any(field => field.Label == "Tick")
                ? string.Join(" · ", effects.Where(effect => effect.Fields.Any(field => field.Label == "Tick")).Select(effect =>
                    $"{effect.Fields.First(field => field.Label == "Tick").Value.Replace(" al secondo ·", "/s ·")} per {effect.Fields.First(field => field.Label.StartsWith("Durata", StringComparison.Ordinal)).Value}"))
                : "—";
            var stateIds = effects.Select(effect => effect.StateId).ToHashSet();
            return new CombatAbility
            {
                Id = skill.Id,
                Name = Name(CombatRecordKind.Skill, skill.Id),
                Description = _descriptions.GetValueOrDefault((CombatRecordKind.Skill, skill.Id), string.Empty),
                IconIndex = CombatRecord.Int(row, "iconIndex"),
                Slot = SlotOf(skill),
                IsHex = isHex,
                DamageModel = kind.ToString(),
                DamageSummary = summary,
                CostSummary = cost,
                CooldownSummary = cooldown,
                DotSummary = dot,
                ImpactSummary = impacts.Text,
                ImpactCount = impacts.Count,
                NoOffensiveHit = impacts.Count == 0,
                Sustain = Sustain(skill, effects),
                Baseline = baseline,
                Sections = sections,
                Effects = effects,
                Rules = (_contract?.CodeRules ?? []).Where(rule => rule.SkillIds?.Contains(skill.Id) == true ||
                        rule.StateIds?.Any(stateIds.Contains) == true && rule.SkillIds is null)
                    .Select(rule => new CombatRule(rule.Title, rule.Text, rule.Consumer)).ToArray(),
                UsedBy = Uses(new(CombatRecordKind.Skill, skill.Id)),
                Unresolved = (_contract?.UnresolvedLinks ?? []).Where(link => link.SkillId == skill.Id).Select(link => link.Note).ToArray(),
                RawNote = skill.Note,
            };
        }

        /// <summary>Impatti o ondate configurati nei dati; non i colpi effettivamente ricevuti da un bersaglio.</summary>
        private (int Count, string Text) ImpactsOf(CombatRecord skill, bool offensive)
        {
            int Number(string? raw) => int.TryParse(raw, out var value) ? value : 0;
            if (Number(skill.Tag("FHD_RANDOM_HIT_COUNT")) is > 0 and var total)
            {
                var waves = Math.Max(Number(skill.Tag("FHD_RANDOM_WAVE_COUNT")), 1);
                return (total, $"{total} impatti totali in {waves} {(waves == 1 ? "ondata" : "ondate")}");
            }
            if (Number(skill.Tag("FHD_BUBBLE_COUNT")) is > 0 and var bubbles) return (bubbles, $"{bubbles} bolle");
            if (skill.Tag("FHD_SWEEP_RADII") is { } radii)
            {
                var count = radii.Split(',').Length;
                return (count, $"{count} cerchi");
            }
            if (skill.Tag("FHD_CONVERGENCE_DELAY") is not null) return (2, "2 istanze (colpo e implosione)");
            var repeat = Math.Max(Number(skill.Abs.GetValueOrDefault("repeat")), Number(skill.Abs.GetValueOrDefault("repeatOnUse")));
            if (!offensive) return (0, "Nessun colpo offensivo");
            return repeat > 1 ? (repeat, $"{repeat} ripetizioni") : (1, "1 impatto");
        }

        /// <summary>
        /// Recuperi, sacrifici, conversioni, immunità e potenziamenti, ognuno con il suo momento (al lancio, per impatto riuscito,
        /// al secondo, in reazione). Sono valori configurati, non risultati garantiti: niente somme teoriche.
        /// </summary>
        private IReadOnlyList<CombatSustainItem> Sustain(CombatRecord skill, IReadOnlyList<CombatEffect> effects)
        {
            var items = new List<CombatSustainItem>();
            var locked = Locked(skill.Id);
            void FromSkill(string tag, string category, string timing)
            {
                if (skill.Tag(tag) is not null) items.Add(new(category, timing, TagField("Skills.json", skill, tag, locked)));
            }
            FromSkill("FHD_CAST_HEAL_MHP_RATE", "Recupero PS", "al lancio");
            FromSkill("FHD_LIFESTEAL_RATE", "Recupero PS", "per impatto riuscito (sul danno inflitto)");
            FromSkill("FHD_LIFESTEAL_FLAT", "Recupero PS", "per impatto riuscito (fisso)");
            FromSkill("FHD_CONVERGENCE_HEAL_RATE", "Recupero PS", "per istanza di danno (sul danno inflitto)");
            FromSkill("FHD_CONVERGENCE_HEAL_FLAT", "Recupero PS", "per istanza di danno (fisso)");
            FromSkill("FHD_HP_SACRIFICE_RATE", "Sacrificio PS", "al lancio");
            FromSkill("FHD_SACRIFICE_MP_FLAT", "Recupero PT", "al primo impatto riuscito entro 15 s dal lancio (limite fissato nel plugin), PT fissi");
            FromSkill("FHD_SACRIFICE_MP_RATE", "Recupero PT", "al primo impatto riuscito entro 15 s dal lancio (limite fissato nel plugin), sui PS sacrificati");
            foreach (var effect in effects.Where(effect => effect.Target == "Yato" && States.ContainsKey(effect.StateId)))
            {
                var state = States[effect.StateId];
                var owner = StateLocked(state.Id);
                var duration = effect.Fields.FirstOrDefault(field => field.Label.StartsWith("Durata", StringComparison.Ordinal));
                var during = duration is null ? "finché lo stato dura" : $"per {duration.Value}";
                void FromState(string tag, string category, string timing)
                {
                    if (state.Tag(tag) is not null) items.Add(new(category, timing, TagField("States.json", state, tag, owner), state.Id));
                }
                FromState("FHD_REACTIVE_HEAL_RATE", "Recupero PS", "reattivo: sul danno subito, " + during);
                FromState("FHD_MP_REGEN_FLAT", "Recupero PT", "al secondo, " + during);
                FromState("FHD_MP_REGEN_RATE", "Recupero PT", "al secondo, " + during);
                FromState("FHD_HP_DRAIN_RATE", "Sacrificio PS", "al secondo, " + during);
                FromState("FHD_MP_DRAIN_RATE", "Sacrificio PT", "al secondo, " + during);
                foreach (var name in state.Tags.Keys.Where(name => name.StartsWith("FHD_CONVERSION", StringComparison.OrdinalIgnoreCase)))
                    items.Add(new("Conversione", during, TagField("States.json", state, name, owner), state.Id));
                foreach (var name in new[] { "FHD_DAMAGE_IMMUNITY", "FHD_DEBUFF_IMMUNITY", "FHD_CLEANSE_DEBUFFS" })
                    FromState(name, "Immunità e pulizia", during);
                foreach (var name in new[] { "FHD_PARAM_PLUS_ATK", "FHD_PARAM_PLUS_DEF", "FHD_PARAM_PLUS_LUK", "FHD_CUSTOM_PLUS_1", "FHD_CRITICAL_DAMAGE_RATE", "FHD_CRITICAL_OVERFLOW_MULTIPLIER" })
                    FromState(name, "Potenziamento", during);
                foreach (var (trait, position) in state.Entries("traits").Select((trait, position) => (trait, position)))
                    items.Add(new("Potenziamento", during, TraitField(state, position, trait, owner), state.Id));
                if (duration is not null) items.Add(new("Durata", $"stato «{effect.StateName}»", duration, state.Id));
            }
            return items;
        }

        private static readonly string[] GroupOrder =
            ["damage", "dot", "hits", "aim", "timing", "recovery", "sacrifice", "conversion", "states", "marks", "buff", "control", "visual", "text", "unverified"];

        private static readonly HashSet<string> RecoveryTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "FHD_LIFESTEAL_RATE", "FHD_LIFESTEAL_FLAT", "FHD_CAST_HEAL_MHP_RATE", "FHD_REACTIVE_HEAL_RATE", "FHD_MP_REGEN_FLAT", "FHD_MP_REGEN_RATE",
            "FHD_CONVERGENCE_HEAL_RATE", "FHD_CONVERGENCE_HEAL_FLAT", "FHD_PROPORTIONAL_HP",
        };

        /// <summary>La funzione di un tag per chi bilancia: dove cercarlo nella pagina (danno, impatti, recupero, sacrifici…).</summary>
        private string FunctionOf(string name)
        {
            var group = _contract?.FindTag(name)?.Group ?? "unverified";
            return group switch
            {
                "heal" => RecoveryTags.Contains(name) ? "recovery" : "sacrifice",
                "drain" => name.StartsWith("FHD_CONVERSION", StringComparison.OrdinalIgnoreCase) || name == "FHD_RESOURCE_CONVERSION" ? "conversion" : "sacrifice",
                _ => group,
            };
        }

        private static string GroupTitle(string group) => group switch
        {
            "states" => "Stati", "marks" => "Marchi", "dot" => "Danno periodico", "hits" => "Impatti e bersagli",
            "recovery" => "Recupero", "sacrifice" => "Sacrifici", "conversion" => "Conversione", "damage" => "Danno (parametri del plugin)",
            "buff" => "Potenziamenti", "control" => "Protezioni e controllo", "aim" => "Mira", "timing" => "Durata",
            "visual" => "Presentazione", "text" => "Testi",
            _ => "Non verificati",
        };

        /// <summary>
        /// Perché un tag di stato non conta: ogni abilità che applica lo stato lo sostituisce con il proprio (precedenza del contratto)
        /// o con la scala B2. Un valore così non si offre come modificabile.
        /// </summary>
        /// <summary>PAB.6.13a: se l'abilità dichiara il rimborso fisso (anche 0) la quota dei PS sacrificati non vale e non torna attiva.</summary>
        private static string? SkillTagMask(CombatRecord skill, string name) =>
            name == "FHD_SACRIFICE_MP_RATE" && skill.Tag("FHD_SACRIFICE_MP_FLAT") is not null
                ? "Non usato: l'abilità dichiara PT fissi di rimborso (anche 0), che hanno la precedenza. I due modelli non si sommano e la quota non torna attiva."
                : null;

        private string? StateTagMask(CombatRecord state, string name)
        {
            // PAB.6.12b: se lo stato dichiara i PT fissi (anche 0) la quota percentuale non vale e non torna attiva.
            if (name == "FHD_MP_REGEN_RATE" && state.Tag("FHD_MP_REGEN_FLAT") is not null)
                return "Non usato: lo stato dichiara PT fissi al secondo (anche 0), che hanno la precedenza. I due modelli non si sommano e la quota non torna attiva.";
            var appliers = _index.To(new RecordRef(CombatRecordKind.State, state.Id))
                .Where(reference => reference.From.Kind == CombatRecordKind.Skill && reference.Relation == CombatRelation.Apply)
                .Select(reference => Skills.GetValueOrDefault(reference.From.Id)).Where(skill => skill is not null).Select(skill => skill!).DistinctBy(skill => skill.Id).ToArray();
            if (appliers.Length == 0) return null;
            if (name is "FHD_DOT_RATE" or "FHD_DOT_MIN" or "FHD_DOT_STAT" &&
                appliers.All(skill => skill.Tag("FHD_B2_DOT") is not null && skill.Tag("FHD_B2_STAT") is not null))
            {
                return "Non usato: le abilità che applicano questo stato usano la scala B2.";
            }
            foreach (var rule in _contract?.Precedence ?? [])
            {
                var stateAt = rule.Chain.ToList().IndexOf("state:" + name);
                if (stateAt > 0 && rule.Chain.Take(stateAt).Contains("skill:" + name) && appliers.All(skill => skill.Tag(name) is not null))
                {
                    return $"Nascosto dall'abilità: ogni abilità che applica questo stato definisce già <{name}> e vince su questo valore.";
                }
            }
            return null;
        }

        private IReadOnlyList<CombatEffect> BuildEffects(int classId, CombatRecord skill)
        {
            var references = _index.From(new(CombatRecordKind.Skill, skill.Id)).Where(reference => reference.To.Kind == CombatRecordKind.State).ToArray();
            var effects = new List<CombatEffect>();
            var friendly = CombatRecord.Int(skill.Row, "scope") is >= 7 and <= 11;
            var selfIds = skill.TagIds("FHD_SELF_STATE").ToHashSet();
            var ressawIds = skill.TagIds("FHD_RESSAW_SELF_STATE").ToHashSet();
            var effectIds = skill.Entries("effects").Where(effect => effect.Code == 21).Select(effect => effect.DataId).ToHashSet();
            foreach (var group in references.GroupBy(reference => reference.To.Id).OrderBy(group => group.Key))
            {
                var stateId = group.Key;
                if (!States.TryGetValue(stateId, out var state) || state.Name.Length == 0 && state.Note.Length == 0)
                {
                    _diagnostics.Add(new("error", "state.missing", $"{Name(CombatRecordKind.Skill, skill.Id)} richiama lo stato {stateId}, che non esiste.", classId, skill.Id, stateId));
                    continue;
                }
                var relation = group.Any(reference => reference.Relation == CombatRelation.Apply) ? CombatRelation.Apply
                    : group.Any(reference => reference.Relation == CombatRelation.Consume) ? CombatRelation.Consume : CombatRelation.Interact;
                var onSelf = selfIds.Contains(stateId) || ressawIds.Contains(stateId) || friendly && effectIds.Contains(stateId);
                var fields = relation == CombatRelation.Apply
                    ? EffectFields(skill, state, selfIds.Contains(stateId), ressawIds.Contains(stateId), onSelf)
                    : [];
                effects.Add(new CombatEffect
                {
                    StateId = stateId,
                    StateName = Name(CombatRecordKind.State, stateId),
                    Relation = RelationLabel(relation),
                    Target = relation == CombatRelation.Interact ? "—" : onSelf ? "Yato" : "Bersaglio",
                    How = string.Join(" · ", group.Select(reference => reference.How).Distinct()),
                    Fields = fields,
                });
            }
            return effects;
        }

        private IReadOnlyList<CombatField> EffectFields(CombatRecord skill, CombatRecord state, bool self, bool ressaw, bool onSelf)
        {
            var locked = Locked(skill.Id);
            var fields = new List<CombatField>();
            var isDot = state.Tag("FHD_DOT") is not null;
            var rule = self ? "selfState.duration"
                : ressaw ? "ressawSelfState.duration"
                : onSelf ? null
                : state.Tag("FHD_DOT_EXPLOSION_MHP_RATE") is not null ? "drowning.duration"
                : isDot ? "dot.duration"
                : state.Tag("FHD_DAMAGE_BONUS_RATE") is not null ? "damageBonus.duration"
                : state.Tag("FHD_CONFUSION") is not null ? "confusion.duration"
                : state.Tag("FHD_SPIRIT_MARK") is not null ? "spirit.duration"
                : null;
            if (rule is not null && Effective(rule, skill, state, "seconds") is { } duration)
            {
                fields.Add(duration);
            }
            else if (state.Tag("FHD_WHISPER_RATE") is not null && Effective("dot.duration", skill, state, "seconds") is { } whisper)
            {
                fields.Add(whisper with { Note = "Il Sussurro dura quanto il periodico dell'abilità." });
            }
            else
            {
                fields.Add(Plain("Durata dello stato", Invariant(CombatRecord.Int(state.Row, "maxTurns")) + " s", CombatProvenance.Data,
                    $"States.json #{state.Id} maxTurns", note: "Timer nativo dello stato."));
            }
            if (state.Tag("FHD_SPIRIT_MARK") is not null && !onSelf)
            {
                var b2Spirit = skill.Tag("FHD_B2_SPIRIT") is not null && skill.Tag("FHD_B2_STAT") is not null;
                if (b2Spirit)
                {
                    fields.Add(Plain("Esplosione", $"B2 {Format(Raw(skill, "FHD_B2_SPIRIT"), "multiplier")} · centro (scala sul riferimento Normale)", CombatProvenance.Data,
                        $"Skills.json #{skill.Id} <FHD_B2_SPIRIT>", baseline: locked, edit: Bindings.Tag("Skills", skill, "FHD_B2_SPIRIT")));
                    if (skill.Tag("FHD_B2_SPIRIT_SPLASH") is not null)
                    {
                        fields.Add(Plain("Ricaduta", $"B2 {Format(Raw(skill, "FHD_B2_SPIRIT_SPLASH"), "multiplier")} · vicini", CombatProvenance.Data,
                            $"Skills.json #{skill.Id} <FHD_B2_SPIRIT_SPLASH>", baseline: locked, edit: Bindings.Tag("Skills", skill, "FHD_B2_SPIRIT_SPLASH")));
                    }
                }
                if (Effective("spirit.percent", skill, state, "percent") is { } spirit)
                {
                    fields.Add(b2Spirit ? spirit with { Label = "Ripiego dello stato (danno)", Edit = null, NextPhase = CombatNextPhase.ReadOnly, Unused = true, Provenance = CombatProvenance.Descriptive, Note = "Non usato: l'abilità ha la scala B2." } : spirit);
                }
                if (Effective("spirit.radius", skill, state, "tiles") is { } radius) fields.Add(radius);
            }
            if (!isDot || onSelf) return fields;

            var b2 = skill.Tag("FHD_B2_DOT") is not null && skill.Tag("FHD_B2_STAT") is not null;
            var interval = Effective("dot.interval", skill, state, "seconds");
            if (b2)
            {
                var tick = Format(Raw(skill, "FHD_B2_DOT"), "multiplier");
                fields.Add(Plain("Tick", $"B2 {tick} al secondo · {CombatDamageFormulas.StatName(Raw(skill, "FHD_B2_STAT"))}",
                    CombatProvenance.Data, $"Skills.json #{skill.Id} <FHD_B2_DOT>", baseline: locked, edit: Bindings.Tag("Skills", skill, "FHD_B2_DOT"),
                    note: "Moltiplicatore sul riferimento Normale (scala B2): non è una percentuale della statistica attuale."));
                if (Effective("dot.rate", skill, state, "ratio") is { } fallback)
                {
                    fields.Add(fallback with
                    {
                        Label = "Ripiego dello stato", Edit = null, NextPhase = CombatNextPhase.ReadOnly, Unused = true, Provenance = CombatProvenance.Descriptive,
                        Note = "Non usato: l'abilità ha la scala B2.",
                    });
                }
            }
            else if (Effective("dot.rate", skill, state, "ratio") is { } rate && Effective("dot.stat", skill, state, "stat") is { } stat)
            {
                fields.Add(rate with { Label = "Tick", Value = $"{rate.Value} di {stat.Value} attuale", Note = "Percentuale diretta della statistica del lanciatore." });
            }
            if (interval is not null) fields.Add(interval);
            if (!b2 && Effective("dot.minimum", skill, state, "flat") is { } minimum) fields.Add(minimum);
            return fields;
        }

        // ---- Stati ----------------------------------------------------------------------------------

        private CombatState BuildState(CombatRecord state)
        {
            var locked = StateLocked(state.Id);
            var fields = new List<CombatField>
            {
                Plain("Durata dello stato", Invariant(CombatRecord.Int(state.Row, "maxTurns")) + " s", CombatProvenance.Data,
                    $"States.json #{state.Id} maxTurns", baseline: locked, edit: Bindings.Prop("States", state, "maxTurns", "integer", "s", 0, 3600),
                    note: "Timer nativo dello stato: un tag durata dell'abilità che lo applica può avere la precedenza."),
            };
            foreach (var (trait, position) in state.Entries("traits").Select((trait, position) => (trait, position)))
            {
                fields.Add(TraitField(state, position, trait, locked));
            }
            fields.AddRange(state.Tags.Keys.Where(name => !name.StartsWith("zdpstato", StringComparison.OrdinalIgnoreCase))
                .Select(name => TagField("States.json", state, name, locked)));
            foreach (var name in state.Tags.Keys.Where(name => _contract is not null && _contract.FindTag(name) is null))
            {
                _diagnostics.Add(new("warning", "contract.tag-unverified", $"Tag non dichiarato nel contratto: <{name}>.", StateId: state.Id));
            }
            var target = new RecordRef(CombatRecordKind.State, state.Id);
            return new CombatState
            {
                Id = state.Id,
                Name = Name(CombatRecordKind.State, state.Id),
                IconIndex = CombatRecord.Int(state.Row, "iconIndex"),
                Fields = fields,
                UsedBy = Uses(target),
                Baselines = _index.To(target).Where(reference => reference.From.Kind == CombatRecordKind.Skill && Baseline(reference.From.Id).Length > 0)
                    .Select(reference => Baseline(reference.From.Id)).Distinct().ToArray(),
                Rules = (_contract?.CodeRules ?? []).Where(rule => rule.StateIds?.Contains(state.Id) == true)
                    .Select(rule => new CombatRule(rule.Title, rule.Text, rule.Consumer)).ToArray(),
                RawNote = state.Note,
            };
        }

        private CombatField TraitField(CombatRecord state, int position, (int Code, int DataId, double Value) trait, bool locked)
        {
            var (label, value) = trait.Code switch
            {
                21 => (trait.DataId < ParamNames.Length ? ParamNames[trait.DataId] : $"Parametro {trait.DataId}", "×" + Invariant(trait.Value)),
                22 => (trait.DataId switch { 1 => "Evasione", 2 => "Tasso critico", _ => $"Parametro extra {trait.DataId}" },
                    (trait.Value >= 0 ? "+" : string.Empty) + Invariant(trait.Value * 100) + " punti"),
                23 => (trait.DataId switch { 1 => "RES Guardia", 5 => "Ricarica Hex", _ => $"Parametro speciale {trait.DataId}" }, "×" + Invariant(trait.Value)),
                24 => ($"Parametro personalizzato {trait.DataId}{(trait.DataId == 1 ? " (Maestria Hex)" : string.Empty)}", "×" + Invariant(trait.Value)),
                _ => ($"Tratto {trait.Code}/{trait.DataId}", Invariant(trait.Value)),
            };
            var known = trait.Code is 21 or 22 or 23 or 24;
            return Plain(label, value, known ? CombatProvenance.Data : CombatProvenance.Unverified, $"States.json #{state.Id} traits[{position}] (codice {trait.Code}, dataId {trait.DataId})",
                baseline: locked, edit: known ? Bindings.Trait(state, position, trait.Code, trait.DataId) : null,
                note: trait.Code == 22 ? "Bonus additivo in punti percentuali: 0,1 nei dati = +10 punti." : known ? "Moltiplicatore: 1 = nessun effetto." : "Codice del tratto non gestito da Studio.");
        }
    }
}
