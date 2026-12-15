using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ZiapStudio.Core.Editing;
using ZiapStudio.Core.Fusion.Combat;
using ZiapStudio.Core.Notetags;

namespace ZiapStudio.Services.Fusion.Combat;

/// <summary>Impronta di un record: SHA-256 della sua riga in data/*.json, senza la virgola finale (come tools/build_combat_baselines.js).</summary>
public static class RecordFingerprints
{
    public static Dictionary<int, string> Map(string? text)
    {
        var map = new Dictionary<int, string>();
        foreach (var raw in (text ?? string.Empty).Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("{\"id\":", StringComparison.Ordinal)) continue;
            var comma = line.IndexOf(',');
            if (comma < 0 || !int.TryParse(line.AsSpan(6, comma - 6), out var id)) continue;
            map[id] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(line.EndsWith(',') ? line[..^1] : line)));
        }
        return map;
    }
}

/// <summary>
/// D4: protegge le baseline approvate. Calcola i record protetti (l'abilità, le sue dipendenze e gli stati che
/// applica, consuma o richiede), rifiuta ogni modifica che li tocca finché la baseline è bloccata e tiene lo
/// sblocco intenzionale. Non scrive nulla.
/// </summary>
public sealed class CombatBaselineService : IEditGuard
{
    private static readonly string[] ReadOnlyClassPaths = ["params", "expParams", "traits", "learnings"];
    private readonly HashSet<string> _unlocked = new(StringComparer.Ordinal);
    private CombatContract? _contract;
    private BaselineScope _scope = BaselineScope.Unavailable("Progetto non aperto.");
    private Dictionary<int, string> _skillPrints = [];
    private Dictionary<int, string> _statePrints = [];
    private bool _fusion;

    public event EventHandler? Changed;

    public BaselineScope Scope => _scope;

    public CombatContract? Contract => _contract;

    public IReadOnlyCollection<string> Unlocked => _unlocked;

    /// <summary>Ricalcola dai file su disco (all'apertura e dopo ogni salvataggio).</summary>
    public void Refresh(bool fusionProject, string? contractJson, string? skillsText, string? statesText)
    {
        _fusion = fusionProject;
        var load = CombatContract.Parse(contractJson);
        _contract = load.Contract;
        _skillPrints = RecordFingerprints.Map(skillsText);
        _statePrints = RecordFingerprints.Map(statesText);
        _scope = !fusionProject ? BaselineScope.Unavailable("Non è un progetto Fusion.")
            : _contract is null ? BaselineScope.Unavailable(load.Message + " Senza il contratto non si sa quali record siano protetti: le modifiche alle abilità e agli stati sono rifiutate.")
            : Build(_contract, ReadRecords(skillsText), ReadRecords(statesText));
        _unlocked.IntersectWith(_scope.Members.Keys);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Dictionary<int, CombatRecord> ReadRecords(string? text)
    {
        var parser = new NotetagParser();
        return (text is null ? null : JsonNode.Parse(text) as JsonArray)?.OfType<JsonObject>()
            .Select(row => new CombatRecord(row, parser)).Where(record => record.Id > 0).ToDictionary(record => record.Id) ?? [];
    }

    private static readonly string[] StateTags = ["FHD_SELF_STATE", "FHD_RESSAW_SELF_STATE", "FHD_SPIRIT_DATA", "FHD_WHISPER_DATA", "FHD_REMOVE_TARGET_STATES"];

    private static BaselineScope Build(CombatContract contract, Dictionary<int, CombatRecord> skills, Dictionary<int, CombatRecord> states)
    {
        var members = new Dictionary<string, List<string>>();
        var records = new Dictionary<string, List<string>>();
        var unresolved = new List<string>();
        void Add(string baseline, string key)
        {
            if (!members.TryGetValue(baseline, out var list)) members[baseline] = list = [];
            if (!list.Contains(key)) list.Add(key);
            if (!records.TryGetValue(key, out var names)) records[key] = names = [];
            if (!names.Contains(baseline)) names.Add(baseline);
        }

        foreach (var baseline in contract.Baselines)
        {
            if (!skills.TryGetValue(baseline.SkillId, out var skill))
            {
                unresolved.Add($"{baseline.Name}: l'abilità {baseline.SkillId} non esiste in Skills.json.");
                continue;
            }
            Add(baseline.Name, $"Skills:{baseline.SkillId}");
            foreach (var dependency in contract.BaselineDependencies)
            {
                if (skills.ContainsKey(dependency.SkillId)) Add(baseline.Name, $"Skills:{dependency.SkillId}");
                else unresolved.Add($"{baseline.Name}: la dipendenza tecnica {dependency.SkillId} non esiste.");
            }
            if (skill.HasUnparsedTag)
            {
                unresolved.Add($"{baseline.Name}: la nota dell'abilità {baseline.SkillId} ha un tag che Studio non legge.");
            }
            var queue = new Queue<int>(skill.Entries("effects").Where(effect => effect.Code is 21 or 22).Select(effect => effect.DataId)
                .Concat(StateTags.SelectMany(skill.TagIds))
                .Concat(contract.Links.Where(link => link.SkillId == baseline.SkillId).Select(link => link.StateId)));
            var seen = new HashSet<int>();
            while (queue.Count > 0)
            {
                var id = queue.Dequeue();
                if (id <= 0 || !seen.Add(id)) continue;
                if (!states.TryGetValue(id, out var state))
                {
                    unresolved.Add($"{baseline.Name}: lo stato {id} richiamato dall'abilità {baseline.SkillId} non esiste.");
                    continue;
                }
                Add(baseline.Name, $"States:{id}");
                foreach (var required in state.TagIds("FHD_SPIRIT_REQUIRED_STATE").Concat(state.TagIds("FHD_WHISPER_REQUIRED_STATE"))) queue.Enqueue(required);
            }
        }
        return new BaselineScope
        {
            Records = records.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value),
            Members = members.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)pair.Value),
            Unresolved = unresolved,
            Message = unresolved.Count == 0 ? string.Empty : string.Join(" ", unresolved),
        };
    }

    // ---- Sblocco -------------------------------------------------------------------------------------

    /// <summary>Sblocca le baseline indicate. Va confermato; vale fino alla chiusura del progetto o al riblocco.</summary>
    public IReadOnlyList<string> Unlock(IEnumerable<string> baselines, bool confirmed)
    {
        if (!confirmed) throw new InvalidOperationException("Lo sblocco di una baseline richiede una conferma esplicita.");
        var names = baselines.Where(_scope.Members.ContainsKey).Distinct().ToArray();
        foreach (var name in names) _unlocked.Add(name);
        Changed?.Invoke(this, EventArgs.Empty);
        return names;
    }

    public void Relock(IEnumerable<string>? baselines = null)
    {
        if (baselines is null) _unlocked.Clear();
        else foreach (var name in baselines) _unlocked.Remove(name);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---- Protezione ----------------------------------------------------------------------------------

    public EditDecision Evaluate(DocumentEditSession session, int recordId, string propertyPath, JsonNode? oldValue, JsonNode? newValue)
    {
        if (!_fusion) return EditDecision.Allow;
        var resource = session.Descriptor.ResourceId.AbsolutePath.Trim('/').ToLowerInvariant();
        if (resource == "classes")
        {
            var root = propertyPath.Split('[')[0];
            return ReadOnlyClassPaths.Contains(root, StringComparer.Ordinal)
                ? EditDecision.Deny("Curve e progressione delle classi sono in sola lettura (D7): da esse dipendono il riferimento Normale e lo scaling dei nemici.")
                : EditDecision.Allow;
        }
        if (resource is not ("skills" or "states")) return EditDecision.Allow;
        if (!_scope.Available) return EditDecision.Deny(_scope.Message);
        var key = (resource == "skills" ? "Skills:" : "States:") + recordId;
        if (_scope.Records.TryGetValue(key, out var names))
        {
            var locked = names.Where(name => !_unlocked.Contains(name)).ToArray();
            if (locked.Length > 0)
            {
                return EditDecision.Deny($"Il record {key.Replace(':', ' ')} fa parte di baseline approvate e bloccate: {string.Join(", ", locked)}. Sbloccale di proposito per modificarlo.", locked);
            }
        }
        // Una dipendenza non risolta non si autorizza da sola: lo sblocco di tutte le baseline la supera in modo esplicito.
        if (_scope.Unresolved.Count > 0 && _unlocked.Count < _scope.Members.Count)
        {
            return EditDecision.Deny("Alcune dipendenze delle baseline non sono risolte con certezza: " + _scope.Message);
        }
        return EditDecision.Allow;
    }

    // ---- Stato ---------------------------------------------------------------------------------------

    public IReadOnlyList<BaselineStatus> Statuses(IReadOnlyCollection<DocumentEditSession> sessions, bool enforced = true)
    {
        if (_contract is null) return [];
        var touched = new HashSet<string>();
        foreach (var session in sessions)
        {
            var resource = session.Descriptor.ResourceId.AbsolutePath.Trim('/').ToLowerInvariant();
            if (resource is not ("skills" or "states")) continue;
            foreach (var change in session.ChangeSet.Changes) touched.Add($"{(resource == "skills" ? "Skills" : "States")}:{change.Target[(change.Target.LastIndexOf('/') + 1)..]}");
        }
        var approved = _contract.BaselineRecords.ToDictionary(record => $"{record.File}:{record.Id}", record => record.Fingerprint);
        return _contract.Baselines.Select(baseline =>
        {
            var members = _scope.Members.GetValueOrDefault(baseline.Name) ?? [];
            var known = approved.Count > 0;
            var misaligned = known && members.Any(key =>
            {
                var (file, id) = Split(key);
                var disk = (file == "Skills" ? _skillPrints : _statePrints).GetValueOrDefault(id);
                return !approved.TryGetValue(key, out var print) || !string.Equals(print, disk, StringComparison.OrdinalIgnoreCase);
            });
            return new BaselineStatus
            {
                Name = baseline.Name,
                SkillId = baseline.SkillId,
                Enforced = enforced,
                Locked = !_unlocked.Contains(baseline.Name),
                Misaligned = misaligned,
                FingerprintsKnown = known,
                UnsavedChanges = members.Any(touched.Contains),
                Members = members,
            };
        }).ToArray();
    }

    private static (string File, int Id) Split(string key)
    {
        var parts = key.Split(':');
        return (parts[0], int.Parse(parts[1]));
    }
}
