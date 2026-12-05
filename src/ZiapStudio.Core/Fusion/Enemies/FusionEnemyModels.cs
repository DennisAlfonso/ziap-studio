using System.Globalization;

namespace ZiapStudio.Core.Fusion.Enemies;

/// <summary>Quanto un nemico di RPG Maker è collegato al sistema Fusion.</summary>
public enum FusionEnemyLinkState
{
    /// <summary>Slot vuoto di Enemies.json: si può usare per un nuovo nemico.</summary>
    EmptySlot,

    /// <summary>Riga usata come titolo nell'elenco di RPG Maker («--> Umbrexella»).</summary>
    Header,

    /// <summary>Esiste solo in Enemies.json: nessuna voce in FusionCombat.json.</summary>
    RpgMakerOnly,

    /// <summary>Ha una voce in FusionCombat.json ma manca un prefab valido per evocarlo.</summary>
    Linked,

    /// <summary>Voce Fusion e prefab validi: il gioco può evocarlo.</summary>
    Spawnable,
}

public enum FusionEnemyDiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>Un problema o un'informazione su un nemico, in italiano e con il punto da correggere.</summary>
public sealed record FusionEnemyDiagnostic
{
    public FusionEnemyDiagnosticSeverity Severity { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    /// <summary>Il nemico di Enemies.json a cui si riferisce (0 = tutto il database).</summary>
    public int EnemyId { get; init; }

    /// <summary>La chiave Fusion a cui si riferisce, se c'è.</summary>
    public string EntityId { get; init; } = string.Empty;
}

/// <summary>Un punto del progetto in cui il nemico è usato.</summary>
public sealed record FusionEnemyUsage(string Kind, string Label, string Detail);

/// <summary>Il prefab di un nemico: l'evento modello sulla mappa di evocazione.</summary>
public sealed record FusionEnemyPrefab
{
    public int MapId { get; init; }

    public int EventId { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>L'ID nemico scritto nel commento <c>&lt;ABS:n&gt;</c> dell'evento.</summary>
    public int EnemyId { get; init; }

    public string CharacterName { get; init; } = string.Empty;

    public int CharacterIndex { get; init; }

    public int Direction { get; init; } = 2;

    public int Pattern { get; init; } = 1;

    /// <summary>I commenti dell'evento con parametri ABS (<c>&lt;viewRadius:6&gt;</c>…): hanno la precedenza sulla scheda.</summary>
    public IReadOnlyList<string> Overrides { get; init; } = [];
}

/// <summary>Una riga dell'elenco nemici: la scheda di RPG Maker e ciò che Fusion sa di lei.</summary>
public sealed record FusionEnemyRosterEntry
{
    public int EnemyId { get; init; }

    public string Name { get; init; } = string.Empty;

    public FusionEnemyLinkState State { get; init; }

    /// <summary>Il titolo sotto cui RPG Maker elenca il nemico («Umbrexella (RA)»), se c'è.</summary>
    public string Group { get; init; } = string.Empty;

    /// <summary>La chiave in FusionCombat.json (<c>enemies.*</c>).</summary>
    public string EntityId { get; init; } = string.Empty;

    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>I boss di FusionCombat.json che usano questa entità.</summary>
    public IReadOnlyList<string> BossIds { get; init; } = [];

    public FusionEnemyPrefab? Prefab { get; init; }

    public IReadOnlyList<FusionEnemyUsage> Usages { get; init; } = [];

    public IReadOnlyList<FusionEnemyDiagnostic> Diagnostics { get; init; } = [];

    public bool IsEnemy => State is FusionEnemyLinkState.RpgMakerOnly or FusionEnemyLinkState.Linked or FusionEnemyLinkState.Spawnable;

    public bool HasEntity => EntityId.Length > 0;

    public bool IsBoss => BossIds.Count > 0;

    public int ErrorCount => Diagnostics.Count(item => item.Severity == FusionEnemyDiagnosticSeverity.Error);

    public int WarningCount => Diagnostics.Count(item => item.Severity == FusionEnemyDiagnosticSeverity.Warning);

    public string StateLabel => State switch
    {
        FusionEnemyLinkState.EmptySlot => "Slot libero",
        FusionEnemyLinkState.Header => "Titolo",
        FusionEnemyLinkState.RpgMakerOnly => "Solo RPG Maker",
        FusionEnemyLinkState.Linked => "Fusion · non evocabile",
        _ => "Fusion · evocabile",
    };
}

/// <summary>Nomi del database di gioco usati dalla pagina nemici.</summary>
public sealed record FusionEnemyLookups
{
    private static readonly IReadOnlyDictionary<int, string> NoNames = new Dictionary<int, string>();

    public IReadOnlyDictionary<int, string> Items { get; init; } = NoNames;

    public IReadOnlyDictionary<int, string> Weapons { get; init; } = NoNames;

    public IReadOnlyDictionary<int, string> Armors { get; init; } = NoNames;

    public IReadOnlyDictionary<int, string> Skills { get; init; } = NoNames;

    public IReadOnlyDictionary<int, string> Animations { get; init; } = NoNames;

    /// <summary>Elementi di System.json (indice = ID).</summary>
    public IReadOnlyDictionary<int, string> Elements { get; init; } = NoNames;

    /// <summary>Le sfere bonus configurate in Alpha_ABSZ_Ext_FlyingBonuses.</summary>
    public IReadOnlyDictionary<int, string> FlyingBonuses { get; init; } = NoNames;

    /// <summary>I profili di livello dichiarati in FusionCombat.json.</summary>
    public IReadOnlyList<string> ScalingProfiles { get; init; } = [];

    public IReadOnlyDictionary<int, string> ForDrop(string type) => type.ToLowerInvariant() switch
    {
        "weapon" => Weapons,
        "armor" => Armors,
        _ => Items,
    };

    public static string NameOf(IReadOnlyDictionary<int, string> names, int id) =>
        names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"#{id}");
}

/// <summary>Quali plugin del gioco leggono i dati dei nemici: decide cosa la pagina può promettere.</summary>
public sealed record FusionEnemyPluginFacts
{
    public bool FusionCombat { get; init; }

    public bool AlphaAbs { get; init; }

    public bool FlyingBonuses { get; init; }

    public bool ExtendedLoot { get; init; }

    /// <summary>VisuMZ_3_EnemyLevels o YEP_EnemyLevels attivi: i tag &lt;Level&gt; hanno effetto.</summary>
    public bool EnemyLevels { get; init; }

    public bool AttackTelegraph { get; init; }

    public bool Encyclopedia { get; init; }
}

public enum FusionEnemyAbsKind
{
    Integer,
    Toggle,
    Text,
}

/// <summary>Una chiave del blocco <c>&lt;ABS&gt;</c> nella nota del nemico (Alpha ABS Z).</summary>
public sealed record FusionEnemyAbsField(
    string Key,
    string Label,
    FusionEnemyAbsKind Kind,
    string Default,
    string Hint,
    string Unit = "");

/// <summary>
/// I parametri di Alpha ABS Z per un nemico, con i valori predefiniti del motore
/// (costruttore di <c>AAEnemyModelData</c>). Una chiave assente dalla nota usa il predefinito.
/// </summary>
public static class FusionEnemyAbsCatalog
{
    public static IReadOnlyList<FusionEnemyAbsField> Fields { get; } =
    [
        new("viewRadius", "Raggio di vista", FusionEnemyAbsKind.Integer, "5", "A che distanza si accorge del giocatore.", "caselle"),
        new("returnRadius", "Raggio di ritorno", FusionEnemyAbsKind.Integer, "12", "Quanto si allontana dal punto di partenza prima di tornare indietro.", "caselle"),
        new("notAgressive", "Non aggressivo", FusionEnemyAbsKind.Toggle, "0", "Non attacca finché non viene colpito."),
        new("noMoveInBattle", "Fermo in combattimento", FusionEnemyAbsKind.Toggle, "0", "Non si muove mai mentre combatte."),
        new("noApproach", "Non insegue", FusionEnemyAbsKind.Toggle, "0", "Non si avvicina al bersaglio; il resto del movimento rimane."),
        new("heavy", "Pesante", FusionEnemyAbsKind.Toggle, "0", "Le abilità con spinta non lo spostano."),
        new("hitAnimationId", "Animazione quando è colpito", FusionEnemyAbsKind.Integer, "1", "ID dell'animazione mostrata a ogni colpo subito."),
        new("UIInfo", "Mostra il riquadro bersaglio", FusionEnemyAbsKind.Toggle, "1", "Nome e vita compaiono quando il giocatore lo punta."),
        new("activeOutOfScreen", "Attivo fuori schermo", FusionEnemyAbsKind.Toggle, "0", "Continua ad agire anche quando non è inquadrato."),
        new("eraseOnDead", "Sparisce alla morte", FusionEnemyAbsKind.Toggle, "1", "L'evento viene rimosso dalla mappa quando è sconfitto."),
        new("shatterEffect", "Effetto frantumi", FusionEnemyAbsKind.Toggle, "1", "Lo sprite si frantuma alla sconfitta."),
        new("lootDropOnDeath", "Lascia il bottino a terra", FusionEnemyAbsKind.Toggle, "1", "Con Extended Loot gli oggetti compaiono sulla mappa."),
        new("autoExp", "Esperienza automatica", FusionEnemyAbsKind.Toggle, "1", "Alpha ABS assegna da solo l'esperienza della scheda."),
        new("teamId", "Squadra", FusionEnemyAbsKind.Integer, "1", "I nemici della stessa squadra non si attaccano tra loro."),
        new("onDeathVar", "Variabile +1 alla morte", FusionEnemyAbsKind.Integer, "0", "ID di una variabile aumentata di 1 quando muore (0 = nessuna)."),
        new("bonusOnDeadIds", "Sfere bonus alla morte (vecchio metodo)", FusionEnemyAbsKind.Text, "", "ID separati da virgola. Le sfere si configurano ora nelle ricompense Fusion."),
        new("onDeath", "Azione alla morte", FusionEnemyAbsKind.Text, "", "Azione Alpha ABS, ad esempio ce_18 per un evento comune."),
        new("onSeeTarget", "Azione quando vede il bersaglio", FusionEnemyAbsKind.Text, "", "Azione Alpha ABS, ad esempio ba_1."),
        new("onHit", "Azione quando è colpito", FusionEnemyAbsKind.Text, "", "Azione Alpha ABS eseguita a ogni colpo subito."),
        new("approachMoveData", "Avvicinamento", FusionEnemyAbsKind.Text, "3,5,4", "Distanza di partenza, frequenza, velocità."),
        new("inBattleMoveData", "Movimento in combattimento", FusionEnemyAbsKind.Text, "1,3,3,0", "Distanza minima, frequenza, velocità, passo casuale (0/1)."),
    ];

    public static FusionEnemyAbsField? Find(string key) =>
        Fields.FirstOrDefault(field => field.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Un'abilità che il nemico può usare (voce di <c>actions</c> in Enemies.json).</summary>
public sealed record FusionEnemyAction(int SkillId, int Rating);

/// <summary>Le ricompense dichiarate in un punto di FusionCombat.json (nemico, tag o regola globale).</summary>
public sealed record FusionEnemyRewardSource
{
    /// <summary><c>global</c>, <c>tag:umbra</c> oppure <c>enemy:chiave</c>, come li nomina il gioco.</summary>
    public string Id { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    /// <summary>Il puntatore JSON dell'oggetto ricompense in FusionCombat.json.</summary>
    public string Pointer { get; init; } = string.Empty;

    public double Experience { get; init; }

    public double Gold { get; init; }

    public double Tp { get; init; }

    public int TpVariableId { get; init; }

    public IReadOnlyList<Bosses.FusionBossDrop> Drops { get; init; } = [];

    public IReadOnlyList<Bosses.FusionBossFlyingBonus> FlyingBonuses { get; init; } = [];
}
