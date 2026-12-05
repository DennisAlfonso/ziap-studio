namespace ZiapStudio.Core.Fusion.Skills;

public enum FusionSkillEditorKind
{
    Text,
    MultilineText,
    Integer,
    Decimal,
    Choice,
    Toggle,
}

public enum FusionSkillFieldTarget
{
    // Proprietà diretta del record di Skills.json.
    Property,
    // Membro dell'oggetto damage, riscritto come oggetto intero.
    Damage,
    // Notetag inline nella nota (<Tag:valore>).
    NoteTag,
    // Riga chiave:valore dentro il blocco <ABS>.
    AbsKey,
}

public enum FusionSkillOptionSource
{
    None,
    SkillTypes,
    Elements,
    Classes,
    WeaponTypes,
}

public sealed record FusionSkillOption(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record FusionSkillLookups
{
    public IReadOnlyList<FusionSkillOption> SkillTypes { get; init; } = [];
    public IReadOnlyList<FusionSkillOption> Elements { get; init; } = [];
    public IReadOnlyList<FusionSkillOption> Classes { get; init; } = [];
    public IReadOnlyList<FusionSkillOption> WeaponTypes { get; init; } = [];

    public IReadOnlyList<FusionSkillOption> For(FusionSkillOptionSource source) => source switch
    {
        FusionSkillOptionSource.SkillTypes => SkillTypes,
        FusionSkillOptionSource.Elements => Elements,
        FusionSkillOptionSource.Classes => Classes,
        FusionSkillOptionSource.WeaponTypes => WeaponTypes,
        _ => [],
    };
}

public sealed record FusionSkillEditorFieldDefinition
{
    public required string Key { get; init; }
    public required string Group { get; init; }
    public required string Label { get; init; }
    public required FusionSkillEditorKind Kind { get; init; }
    public required FusionSkillFieldTarget Target { get; init; }

    // Nome della proprietà, del membro damage, del notetag o della chiave ABS.
    public required string Name { get; init; }
    public string? Hint { get; init; }
    public double? Minimum { get; init; }
    public double? Maximum { get; init; }

    // Le scelte numeriche (stypeId, scope, …) sono salvate come numeri JSON.
    public bool IsNumericChoice { get; init; }
    public IReadOnlyList<FusionSkillOption> Options { get; init; } = [];
    public FusionSkillOptionSource OptionSource { get; init; }

    // Fattore tra valore mostrato e valore salvato (cariche Hex → TP).
    public double Scale { get; init; } = 1;

    // Mostrato solo per le abilità di Yato o quando il dato è già presente.
    public bool YatoOnly { get; init; }

    public bool IsNote => Target is FusionSkillFieldTarget.NoteTag or FusionSkillFieldTarget.AbsKey;

    public string SourceText => Target switch
    {
        FusionSkillFieldTarget.Property => Name,
        FusionSkillFieldTarget.Damage => $"damage.{Name}",
        FusionSkillFieldTarget.NoteTag => $"<{Name}>",
        _ => $"<ABS> {Name}",
    };
}

public static class FusionSkillEditorCatalog
{
    public const string GeneralGroup = "Generale";
    public const string CostGroup = "Costo";
    public const string InvocationGroup = "Invocazione";
    public const string DamageGroup = "Danno";
    public const string ClassGroup = "Classe Fusion";
    public const string PresentationGroup = "Presentazione";
    public const string AbsGroup = "Alpha ABS";
    public const string DotGroup = "Danno periodico e stati";
    public const string SpiritGroup = "Marchio Spirito";
    public const string FlagsGroup = "Flag";

    private static readonly FusionSkillOption Absent = new(string.Empty, "— assente");

    public static IReadOnlyList<FusionSkillEditorFieldDefinition> Fields { get; } =
    [
        Property("name", GeneralGroup, "Nome", FusionSkillEditorKind.Text, "Testo o riferimento di localizzazione {…}."),
        Property("description", GeneralGroup, "Descrizione", FusionSkillEditorKind.MultilineText, "Supporta <tooltip=\"chiave\">testo</tooltip>."),
        Property("iconIndex", GeneralGroup, "Icona", FusionSkillEditorKind.Integer, minimum: 0, maximum: 9999),
        Choice("stypeId", GeneralGroup, "Tipo abilità", FusionSkillOptionSource.SkillTypes, hint: "Le Hex usano il tipo 3."),

        Property("mpCost", CostGroup, "Costo PT", FusionSkillEditorKind.Integer, minimum: 0, maximum: 9999),
        Property("tpCost", CostGroup, "Costo TP", FusionSkillEditorKind.Integer, minimum: 0, maximum: 100),
        Property("tpGain", CostGroup, "TP guadagnati", FusionSkillEditorKind.Integer, minimum: 0, maximum: 100),
        new FusionSkillEditorFieldDefinition
        {
            Key = "note:tpu_cost",
            Group = CostGroup,
            Label = "Costo Hex (cariche)",
            Kind = FusionSkillEditorKind.Decimal,
            Target = FusionSkillFieldTarget.NoteTag,
            Name = "tpu_cost",
            Minimum = 0,
            Maximum = 100,
            Scale = 10000,
            Hint = "Salvato come <tpu_cost> in TP (1 carica = 10000). Vuoto rimuove il notetag.",
            YatoOnly = true,
        },

        Choice("scope", InvocationGroup, "Ambito", options: NumericOptions(
            "Nessuno", "Un nemico", "Tutti i nemici", "1 nemico casuale", "2 nemici casuali", "3 nemici casuali",
            "4 nemici casuali", "Un alleato", "Tutti gli alleati", "Un alleato KO", "Tutti gli alleati KO",
            "Utilizzatore", "Un alleato (anche KO)", "Tutti gli alleati (anche KO)", "Tutti")),
        Choice("occasion", InvocationGroup, "Occasione", options: NumericOptions("Sempre", "Solo in battaglia", "Solo dal menu", "Mai")),
        Property("speed", InvocationGroup, "Velocità", FusionSkillEditorKind.Integer, minimum: -2000, maximum: 2000),
        Property("successRate", InvocationGroup, "Successo %", FusionSkillEditorKind.Integer, minimum: 0, maximum: 100),
        Property("repeats", InvocationGroup, "Ripetizioni", FusionSkillEditorKind.Integer, minimum: 1, maximum: 9),
        Choice("hitType", InvocationGroup, "Tipo colpo", options: NumericOptions("Successo certo", "Attacco fisico", "Attacco magico")),
        Property("animationId", InvocationGroup, "Animazione", FusionSkillEditorKind.Integer, "-1 = attacco normale, 0 = nessuna.", minimum: -1, maximum: 9999),

        Damage("type", "Tipo", FusionSkillEditorKind.Choice, options: NumericOptions(
            "Nessuno", "Danno PS", "Danno PT", "Recupero PS", "Recupero PT", "Assorbimento PS", "Assorbimento PT")),
        Damage("elementId", "Elemento", FusionSkillEditorKind.Choice, source: FusionSkillOptionSource.Elements),
        Damage("formula", "Formula", FusionSkillEditorKind.Text),
        Damage("variance", "Varianza %", FusionSkillEditorKind.Integer, minimum: 0, maximum: 100),
        Damage("critical", "Critico", FusionSkillEditorKind.Toggle),

        Tag("fhd_class", ClassGroup, "Classe", FusionSkillEditorKind.Choice, source: FusionSkillOptionSource.Classes, yatoOnly: true,
            hint: "Necessario perché FHD_ClassData mostri l'abilità."),
        Tag("fhd_class_slot", ClassGroup, "Slot", FusionSkillEditorKind.Integer, minimum: 1, maximum: 99, yatoOnly: true,
            hint: "Hex: 1–2 · Classe: 3–8."),
        Tag("fhd_class_cost", ClassGroup, "Costo sblocco", FusionSkillEditorKind.Integer, minimum: 0, maximum: 999, yatoOnly: true,
            hint: "0 = appresa allo sblocco della classe."),
        Tag("fhd_class_unlockItem", ClassGroup, "Oggetto sblocco", FusionSkillEditorKind.Integer, minimum: 1, maximum: 9999, yatoOnly: true,
            hint: "ID oggetto speso per lo sblocco; vuoto usa la valuta di default."),

        Tag("SkillCooldownLevel", PresentationGroup, "Tempo di rilascio", FusionSkillEditorKind.Choice, yatoOnly: true,
            options: [Absent, new("Basso", "Basso · 3s"), new("Medio", "Medio · 7s"), new("Alto", "Alto · 13s"), new("Molto alto", "Molto alto · 18s")],
            hint: "Fascia descrittiva: in gioco vale reloadTime del blocco ABS."),
        Tag("SkillCostLevel", PresentationGroup, "Costo o consumo", FusionSkillEditorKind.Choice, yatoOnly: true,
            options: [Absent, new("Basso", "Basso"), new("Medio", "Medio"), new("Medio/Alto", "Medio/Alto"), new("Alto", "Alto"), new("Molto alto", "Molto alto")]),
        Tag("SkillTarget", PresentationGroup, "Bersaglio", FusionSkillEditorKind.Text, yatoOnly: true),
        Tag("SkillDuration", PresentationGroup, "Durata (s)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 999, yatoOnly: true),
        Tag("SkillSubtype", PresentationGroup, "Sottotipo", FusionSkillEditorKind.Text, yatoOnly: true),
        Tag("SkillRank", PresentationGroup, "Rango visuale", FusionSkillEditorKind.Integer, minimum: 1, maximum: 5, yatoOnly: true),
        Tag("SkillPreview", PresentationGroup, "Video preview", FusionSkillEditorKind.Text, yatoOnly: true, hint: "Nome file in movies/."),

        Abs("range", "Gittata (tile)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 99),
        Abs("radius", "Raggio (tile)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 99),
        Abs("actionStartDelay", "Ritardo avvio (frame)", FusionSkillEditorKind.Integer, minimum: 0, maximum: 600),
        Abs("reloadTime", "Ricarica (s)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 999),
        Abs("repeat", "Ripetizioni", FusionSkillEditorKind.Integer, minimum: 1, maximum: 99),
        Abs("repeatDelay", "Intervallo ripetizioni", FusionSkillEditorKind.Integer, minimum: 0, maximum: 9999),
        Abs("speed", "Velocità proiettile", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 99),
        Abs("multiProjectile", "Proiettili multipli", FusionSkillEditorKind.Integer, minimum: 1, maximum: 99),
        Abs("impulse", "Spinta", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 99),
        Abs("noContact", "Senza contatto", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("homingProjectile", "Proiettile a ricerca", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("friendlyEffect", "Effetto su alleati", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("opponentsEffect", "Effetto su avversari", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("onStart", "Azione all'avvio", FusionSkillEditorKind.Text, hint: "Es. as_115 applica lo stato 115 all'utilizzatore."),

        Tag("FHD_DOT_DURATION", DotGroup, "Durata DoT (s)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 999,
            hint: "Sovrascrive la durata dello stato DoT applicato."),
        Tag("FHD_DOT_STAT", DotGroup, "Statistica DoT", FusionSkillEditorKind.Choice, options: StatOptions()),
        Tag("FHD_DOT_RATE", DotGroup, "Percentuale DoT", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 100,
            hint: "Frazione: 0.1 = 10%. Vuoto usa il valore dello stato."),
        Tag("FHD_SELF_STATE", DotGroup, "Stati sull'utilizzatore", FusionSkillEditorKind.Text, hint: "ID separati da virgola."),
        Tag("FHD_SELF_STATE_DURATION", DotGroup, "Durata stati utilizzatore (s)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 999),
        Tag("FHD_SPIRIT_DATA", SpiritGroup, "Stato marchio", FusionSkillEditorKind.Integer, minimum: 1, maximum: 9999,
            hint: "ID dello stato con <FHD_SPIRIT_MARK>; senza, la skill non applica marchi."),
        Tag("FHD_SPIRIT_REQUIRED_STATE", SpiritGroup, "Stato richiesto", FusionSkillEditorKind.Integer, minimum: 1, maximum: 9999,
            hint: "Override: il bersaglio deve già averlo (default dello stato, poi 101)."),
        Tag("FHD_SPIRIT_DAMAGE_PERCENT", SpiritGroup, "Danno esplosione %", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 100000,
            hint: "Override della percentuale dello stato (500 = 500% della statistica)."),
        Tag("FHD_SPIRIT_CHAIN_RADIUS", SpiritGroup, "Raggio catena (tile)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 99,
            hint: "Override del raggio dello stato."),
        Tag("FHD_SPIRIT_STAT", SpiritGroup, "Statistica esplosione", FusionSkillEditorKind.Choice, options: StatOptions()),
        Tag("FHD_SPIRIT_SPRITE", SpiritGroup, "Sprite", FusionSkillEditorKind.Text, hint: "Percorso in img/characters, es. spirits/!$flame_spirits."),

        Abs("direction", "Direzione", FusionSkillEditorKind.Integer, minimum: 0, maximum: 1, hint: "1 = il colpo segue la direzione dell'utilizzatore."),
        Abs("targetLimit", "Limite bersagli", FusionSkillEditorKind.Integer, minimum: 0, maximum: 99, hint: "0 = nessun limite."),
        Abs("repeatOnUse", "Ripetizioni all'uso", FusionSkillEditorKind.Integer, minimum: 0, maximum: 99),
        Abs("pierce", "Perforante", FusionSkillEditorKind.Choice, options: Flag(), hint: "Solo per i proiettili."),
        Abs("pierceContinues", "Perforazione continua", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("impulseJump", "Spinta con salto", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("animationOnMap", "Animazione sulla mappa", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("hideOutsideABS", "Nascosta fuori dall'ABS", FusionSkillEditorKind.Choice, options: Flag()),
        Abs("weaponMotion", "Animazione arma", FusionSkillEditorKind.Integer, minimum: 0, maximum: 99, hint: "0 = nessuna."),
        Abs("skillImg", "Immagine proiettile", FusionSkillEditorKind.Text, hint: "Es. umbrabullet(3,5)."),
        Abs("castingTime", "Tempo di lancio (s)", FusionSkillEditorKind.Decimal, minimum: 0, maximum: 999),
        Abs("onHit", "Azione all'impatto", FusionSkillEditorKind.Text),
        Abs("onDone", "Azione al termine", FusionSkillEditorKind.Text),

        new FusionSkillEditorFieldDefinition
        {
            Key = "note:No Recover All Clear",
            Group = FlagsGroup,
            Label = "No Recover All Clear",
            Kind = FusionSkillEditorKind.Toggle,
            Target = FusionSkillFieldTarget.NoteTag,
            Name = "No Recover All Clear",
            Hint = "Notetag VisuMZ letto solo sugli stati: sulle skill non ha effetto.",
            YatoOnly = true,
        },
    ];

    // Raggruppa i notetag e le chiavi ABS non catalogati, generati per ogni abilità.
    public const string OtherGroup = "Altri notetag";

    public static bool IsCatalogued(FusionSkillFieldTarget target, string name) => Fields.Any(field =>
        field.Target == target && field.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static FusionSkillEditorFieldDefinition Uncatalogued(FusionSkillFieldTarget target, string name, bool isFlag) => new()
    {
        Key = target == FusionSkillFieldTarget.AbsKey ? $"abs:{name}" : $"note:{name}",
        Group = OtherGroup,
        Label = name,
        Kind = isFlag ? FusionSkillEditorKind.Toggle : FusionSkillEditorKind.Text,
        Target = target,
        Name = name,
        Hint = isFlag ? "Flag senza valore: disattivalo per rimuoverlo." : "Non interpretato da ZIAP Studio. Svuota il valore per rimuoverlo.",
    };

    private static FusionSkillEditorFieldDefinition Property(
        string name,
        string group,
        string label,
        FusionSkillEditorKind kind,
        string? hint = null,
        double? minimum = null,
        double? maximum = null) => new()
    {
        Key = name,
        Group = group,
        Label = label,
        Kind = kind,
        Target = FusionSkillFieldTarget.Property,
        Name = name,
        Hint = hint,
        Minimum = minimum,
        Maximum = maximum,
    };

    private static FusionSkillEditorFieldDefinition Choice(
        string name,
        string group,
        string label,
        FusionSkillOptionSource source = FusionSkillOptionSource.None,
        IReadOnlyList<FusionSkillOption>? options = null,
        string? hint = null) => new()
    {
        Key = name,
        Group = group,
        Label = label,
        Kind = FusionSkillEditorKind.Choice,
        Target = FusionSkillFieldTarget.Property,
        Name = name,
        Hint = hint,
        IsNumericChoice = true,
        Options = options ?? [],
        OptionSource = source,
    };

    private static FusionSkillEditorFieldDefinition Damage(
        string name,
        string label,
        FusionSkillEditorKind kind,
        FusionSkillOptionSource source = FusionSkillOptionSource.None,
        IReadOnlyList<FusionSkillOption>? options = null,
        double? minimum = null,
        double? maximum = null) => new()
    {
        Key = $"damage.{name}",
        Group = DamageGroup,
        Label = label,
        Kind = kind,
        Target = FusionSkillFieldTarget.Damage,
        Name = name,
        IsNumericChoice = kind == FusionSkillEditorKind.Choice,
        Options = options ?? [],
        OptionSource = source,
        Minimum = minimum,
        Maximum = maximum,
    };

    private static FusionSkillEditorFieldDefinition Tag(
        string name,
        string group,
        string label,
        FusionSkillEditorKind kind,
        FusionSkillOptionSource source = FusionSkillOptionSource.None,
        IReadOnlyList<FusionSkillOption>? options = null,
        double? minimum = null,
        double? maximum = null,
        bool yatoOnly = false,
        string? hint = null) => new()
    {
        Key = $"note:{name}",
        Group = group,
        Label = label,
        Kind = kind,
        Target = FusionSkillFieldTarget.NoteTag,
        Name = name,
        Options = options ?? [],
        OptionSource = source,
        Minimum = minimum,
        Maximum = maximum,
        YatoOnly = yatoOnly,
        Hint = hint,
    };

    private static FusionSkillEditorFieldDefinition Abs(
        string name,
        string label,
        FusionSkillEditorKind kind,
        IReadOnlyList<FusionSkillOption>? options = null,
        double? minimum = null,
        double? maximum = null,
        string? hint = null) => new()
    {
        Key = $"abs:{name}",
        Group = AbsGroup,
        Label = label,
        Kind = kind,
        Target = FusionSkillFieldTarget.AbsKey,
        Name = name,
        Options = options ?? [],
        Minimum = minimum,
        Maximum = maximum,
        Hint = hint,
    };

    private static IReadOnlyList<FusionSkillOption> NumericOptions(params string[] labels) =>
        labels.Select((label, index) => new FusionSkillOption(
            index.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"{index} · {label}")).ToArray();

    private static IReadOnlyList<FusionSkillOption> StatOptions() =>
        [Absent, new("MSH", "Maestria Hex"), new("ATK", "Potere"), new("MHP", "PS Massimi"), new("MAT", "Numen"), new("DEF", "Resistenza")];

    private static IReadOnlyList<FusionSkillOption> Flag() =>
        [Absent, new("1", "Sì"), new("0", "No")];
}
