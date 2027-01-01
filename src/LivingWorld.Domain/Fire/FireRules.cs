using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Fire;

/// <summary>#210: uma causa de incêndio, dado do cenário. <see cref="Kind"/> diz ao motor quem a sorteia: <c>hearth</c> (o fogo de cozinhar, por
/// casa habitada e ano: só pega na hora de cozinhar e onde há alguém acordado em casa), <c>heating</c> (a lareira ou o braseiro da noite fria, por
/// casa habitada e ano: só com gente em casa e abaixo de <see cref="BelowC"/>), <c>lamp</c> (a candeia, por casa habitada e ano: só no mundo da
/// lenha e da luz (#189), na casa que a tem acesa e com alguém acordado), <c>workshop</c> (por oficina aberta e ano), <c>lightning</c> (raio, por km² e dia de tempestade),
/// <c>arson</c> (mão de alguém, por mágoa forte e ano) ou <c>external</c> (ninguém sorteia: outro sistema a acende por
/// <c>Fires.Ignite</c>, como desastre, poder ou impacto).</summary>
public sealed record FireCause(string Id, string Kind, double Rate = 0, int HeatPm = 80)
{
    public const string Hearth = "hearth", Heating = "heating", Workshop = "workshop", Lightning = "lightning", Arson = "arson", External = "external", Lamp = "lamp";
    public static readonly IReadOnlyList<string> Kinds = [Hearth, Heating, Workshop, Lightning, Arson, External, Lamp];

    private static readonly int[] Cooking = [6, 7, 11, 12, 18, 19], Night = [19, 20, 21, 22, 23, 0, 1, 2, 3, 4, 5], Evening = [19, 20, 21, 22];

    /// <summary>As horas do dia (0–23) em que o fogo de casa está aceso; ausente = as de cozinhar (<c>hearth</c>) as da noite (<c>heating</c>) ou as do serão (<c>lamp</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? Hours { get; init; }

    /// <summary>Só acende o fogo de aquecer abaixo desta temperatura de fora (°C).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double BelowC { get; init; }

    [JsonIgnore]
    public IReadOnlyList<int> LitHours => Hours ?? (Kind switch { Heating => Night, Lamp => Evening, _ => Cooking });
}

/// <summary>#210: um tipo de dano que acende (o mesmo id livre dos disparos e das resistências), quanto calor (milésimos) cada ponto de dano deixa
/// na madeira e com que nome de causa o fogo entra na história.</summary>
public sealed record FireSpark(string Type, double HeatPmPerDamage, string Cause = "poder");

/// <summary>#210: o que pega fogo e quanto (milésimos da madeira seca).</summary>
public sealed record FireFuels
{
    public int WoodWallPm { get; init; } = 1000;
    public int StoneWallPm { get; init; } = 550;
    public int RipeCropPm { get; init; } = 1000;
    public int WoodsPm { get; init; } = 450;
    /// <summary>#1338: quanto cada unidade de lenha guardada no prédio soma ao que queima nele, e até quanto.</summary>
    public double FirewoodPmPerUnit { get; init; } = 6;
    public int FirewoodMaxPm { get; init; } = 300;
}

/// <summary>#210: os bombeiros. Sem <see cref="Station"/>, vêm de fora: chegam depois de tantos minutos do aviso e jogam tantos litros por minuto. #748: com ela, são quem está de turno no
/// quartel da cidade: saem de lá, vão pela rua até o foco e a água só começa quando chegam; a cidade sem quartel (ou sem ninguém de turno) depende dos vizinhos.</summary>
public sealed record FireBrigade(int ArrivesMinutes, int LitresPerMinute)
{
    /// <summary>O tipo de lugar do quartel (o mesmo id de <c>Workplaces</c>); nulo = os bombeiros vêm de fora da cidade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Station { get; init; }

    /// <summary>Quantos vão a um foco: a água por minuto é a dos que chegaram, em partes iguais.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Crew { get; init; }

    /// <summary>O tempo de se vestir e sair, em segundos.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TurnoutSeconds { get; init; }

    internal string? Problem() =>
        ArrivesMinutes is < 0 or > 1440 || LitresPerMinute is < 0 or > 100000 ? "ArrivesMinutes em [0,1440] e LitresPerMinute em [0,100000]"
        : Station is < 1 ? "Station: tipo de lugar a partir de 1"
        : Crew is < 0 or > 100 || Station is not null && Crew == 0 ? "Crew em [1,100] com Station"
        : TurnoutSeconds is < 0 or > 3600 ? "TurnoutSeconds em [0,3600]" : null;
}

/// <summary>#210: incêndio do cenário (bloco opcional <c>Fire</c>; ausente = o mundo não pega fogo e nada muda no hash). Tudo por passo de
/// <see cref="StepMinutes"/> e só com fogo aceso. Fontes e confiança em <c>docs/domain/fire.md</c>.</summary>
public sealed record FireRules
{
    public bool Enabled { get; init; } = true;
    public int StepMinutes { get; init; } = 5;

    /// <summary>Focos acesos ao mesmo tempo: teto de custo (o fogo que passaria disso não pega).</summary>
    public int MaxActive { get; init; } = 120;

    public IReadOnlyList<FireCause> Causes { get; init; } =
    [
        new("cozinha", FireCause.Hearth, 0.007, 80),
        new("lareira", FireCause.Heating, 0.005, 100) { BelowC = 12 },
        new("candeia", FireCause.Lamp, 0.002, 60),
        new("oficina", FireCause.Workshop, 0.015, 120),
        new("raio", FireCause.Lightning, 0.07, 200),
        new("criminoso", FireCause.Arson, 0.0005, 160),
    ];

    /// <summary>Os tipos de dano que acendem o que atingem (poder, arma, o que vier): os de fora desta lista só quebram.</summary>
    public IReadOnlyList<FireSpark> Igniting { get; init; } = [new("calor", 10)];

    public FireFuels Fuels { get; init; } = new();

    // -------------------------------------------------- queima
    /// <summary>Crescimento do fogo por passo (fração do calor, antes de combustível e secura).</summary>
    public double GrowthPerStep { get; init; } = 0.9;
    /// <summary>Milésimos do combustível que o fogo pleno consome por passo.</summary>
    public int BurnPmPerStep { get; init; } = 60;

    /// <summary>A palha da lavoura madura queima tantas vezes mais depressa que a madeira de uma casa.</summary>
    public double CropBurnsFaster { get; init; } = 4;
    public int OutBelowPm { get; init; } = 15;

    // -------------------------------------------------- tempo
    public double DryFactor { get; init; } = 1.5;
    public double WetFactor { get; init; } = 0.3;
    /// <summary>Chuva do dia (mm) que encharca de vez.</summary>
    public double SoakingRainMm { get; init; } = 5;
    /// <summary>Quanto a chuva que encharca tira de um fogo ao ar livre por passo (o de prédio sente um terço).</summary>
    public int RainPmPerStep { get; init; } = 90;

    // -------------------------------------------------- propagação
    public int SpreadFromPm { get; init; } = 250;
    public double SpreadPerStep { get; init; } = 0.06;
    public double SpreadCells { get; init; } = 6;
    /// <summary>De um prédio em chamas ao vizinho, até quantas células o calor irradiado acende a parede com qualquer vento, e quanto ele vale colado a ela
    /// (1 = o mesmo que sem vento): num beco o vento contra não salva a casa do lado.</summary>
    public double RadiantCells { get; init; } = 6;
    public double RadiantPush { get; init; } = 3;
    /// <summary>Quanto cada pessoa que acode segura a propagação: molha a parede do vizinho, apaga a fagulha que cai (com n pessoas o risco é dividido por 1 + n × isto).</summary>
    public double GuardPerHand { get; init; } = 0.5;
    public double SpreadCellsPerWindMs { get; init; } = 0.8;
    public double WindPush { get; init; } = 0.12;

    // -------------------------------------------------- gente
    /// <summary>Chance, por passo, de quem dorme no prédio em chamas acordar com a fumaça (cresce com o calor).</summary>
    public double WakePerStep { get; init; } = 0.1;
    /// <summary>Chance, por passo, de o grito de quem já acordou, dali do lado, acordar quem dorme no prédio (cai com a distância).</summary>
    public double VoiceWake { get; init; } = 0.6;
    /// <summary>Quanto do sono leve de um adulto a criança (menos de <see cref="ChildAge"/> anos) tem: ela dorme no meio do barulho.</summary>
    public double ChildWake { get; init; } = 0.4;
    public int ChildAge { get; init; } = 13;
    /// <summary>Calor (milésimos) a partir do qual ninguém mais entra para buscar quem ficou.</summary>
    public int RescueBelowPm { get; init; } = 850;
    /// <summary>O passo de quem sai com alguém no colo ou nos ombros.</summary>
    public double CarryMps { get; init; } = 1.4;
    /// <summary>#1018: quanto leva arrombar cada parede de dentro para quem ficou sem passagem, e a saúde que o esforço tira (nunca a última). Nulos = o de costume,
    /// e fora do save: o mundo gravado antes deles reabre com o mesmo hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? BreachSeconds { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? BreachHarm { get; init; }
    [JsonIgnore] public int BreachTime => BreachSeconds ?? 60;
    [JsonIgnore] public int BreachHurt => BreachHarm ?? 6;
    /// <summary>Calor (milésimos) a partir do qual ficar dentro fere, e o dano à saúde por passo.</summary>
    public int DangerPm { get; init; } = 450;
    public int HarmMin { get; init; } = 15;
    public int HarmMax { get; init; } = 45;
    /// <summary>Até onde (células) se vê o fogo pequeno; o fogo pleno se vê a três vezes isso.</summary>
    public int NoticeCells { get; init; } = 40;
    public int AlarmCells { get; init; } = 160;
    /// <summary>Até onde o grito acorda quem dorme.</summary>
    public int ShoutCells { get; init; } = 50;
    /// <summary>Chance, por passo, de o grito acordar quem dorme ali perto, e quanto essa pessoa leva para se vestir e achar um balde.</summary>
    public double HearPerStep { get; init; } = 0.25;
    public int RiseSeconds { get; init; } = 240;
    public int MaxCrew { get; init; } = 24;
    public int HelperMinAge { get; init; } = 14;
    public int HelperMaxAge { get; init; } = 65;
    public int MaxHoldMinutes { get; init; } = 240;
    /// <summary>#1338: chance, por passo e no fogo pleno, de a brasa ou a telha que cai ferir quem apaga, a saúde que isso tira, e a parte desses ferimentos que mata
    /// (o telhado que desaba em cima).</summary>
    public double HelperHurtPerStep { get; init; } = 0.01;
    public int HelperHarm { get; init; } = 10;
    public double HelperFatalShare { get; init; } = 0.005;

    // -------------------------------------------------- água
    public double BucketLitres { get; init; } = 10;
    public double RunMps { get; init; } = 2.2;
    public int FillSeconds { get; init; } = 30;
    public int WaterCells { get; init; } = 200;
    public double LitresPerStockUnit { get; init; } = 1;
    /// <summary>Calor (milésimos) que um litro tira de um fogo a um quinto do pleno; do pequeno tira mais, do pleno bem menos.</summary>
    public double HeatPmPerLitre { get; init; } = 0.35;
    /// <summary>Sem água: abafar, bater e abrir aceiro, por pessoa e passo.</summary>
    public double BeatPm { get; init; } = 3;
    /// <summary>Água encanada por pessoa e minuto (0 = não há).</summary>
    public double PipedLitresPerMinute { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FireBrigade? Brigade { get; init; }

    // -------------------------------------------------- perda e volta
    /// <summary>Queimado a partir disso o prédio está perdido: a casa vira obra de novo, a oficina para até o conserto.</summary>
    public int RuinPm { get; init; } = 450;
    public int RepairHours { get; init; } = 480;
    public double RepairHoursPerDay { get; init; } = 2;
    public double ArsonExecutionShare { get; init; } = 0.3;
    /// <summary>Força da mágoa (0–100) a partir da qual alguém pode pôr fogo na casa do outro.</summary>
    public int ArsonGrudge { get; init; } = 60;

    // -------------------------------------------------- o que fica em quem viveu
    public LifeEventImpact HomeLost { get; init; } = new(90, Grief: 0.7, Fear: 0.5, Anger: 0.2);
    public LifeEventImpact Escaped { get; init; } = new(60, Fear: 0.7);

    // -------------------------------------------------- vontade e impacto
    /// <summary>Chance de um vizinho acudir: a de qualquer um, mais a parte que vem do altruísmo (0–100) de cada um.</summary>
    public double HelpWill { get; init; } = 0.3;
    public double HelpWillAltruism { get; init; } = 0.7;
    /// <summary>Calor com que começa a casa que o calor de um impacto do céu alcança (#688).</summary>
    public int ImpactHeatPm { get; init; } = 700;

    /// <summary>A causa declarada com este id, ou nula.</summary>
    public FireCause? Cause(string id)
    {
        foreach (var cause in Causes)
            if (cause.Id == id) return cause;
        return null;
    }

    /// <summary>O primeiro campo fora do domínio (com o nome dele), ou nulo quando o bloco vale.</summary>
    public string? Problem()
    {
        if (StepMinutes is < 1 or > 60 || 60 % StepMinutes != 0) return "Fire.StepMinutes: divisor de 60, de 1 a 60";
        if (MaxActive is < 1 or > 1000) return "Fire.MaxActive: fora de [1,1000]";
        if (Causes is null) return "Fire.Causes: lista inválida";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cause in Causes)
        {
            if (cause is null || string.IsNullOrWhiteSpace(cause.Id) || cause.Id.Contains('|')) return "Fire.Causes[].Id: obrigatório e sem \"|\"";
            if (!seen.Add(cause.Id)) return $"Fire.Causes: id {cause.Id} duplicado";
            if (!FireCause.Kinds.Contains(cause.Kind)) return $"Fire.Causes[{cause.Id}].Kind: um de {string.Join(", ", FireCause.Kinds)}";
            if (!double.IsFinite(cause.Rate) || cause.Rate is < 0 or > 100) return $"Fire.Causes[{cause.Id}].Rate: fora de [0,100]";
            if (cause.HeatPm is < 1 or > 1000) return $"Fire.Causes[{cause.Id}].HeatPm: fora de [1,1000]";
            if (cause.Hours is { } lit && (lit.Count == 0 || lit.Any(h => h is < 0 or > 23))) return $"Fire.Causes[{cause.Id}].Hours: horas de 0 a 23, ao menos uma";
            if (cause.BelowC is not (>= -100 and <= 100)) return $"Fire.Causes[{cause.Id}].BelowC: fora de [-100,100]";
        }

        if (Igniting is null) return "Fire.Igniting: lista inválida";
        seen.Clear();
        foreach (var spark in Igniting)
        {
            if (spark is null || string.IsNullOrWhiteSpace(spark.Type)) return "Fire.Igniting[].Type: obrigatório";
            if (!seen.Add(spark.Type)) return $"Fire.Igniting: tipo {spark.Type} duplicado";
            if (spark.HeatPmPerDamage is not (> 0 and <= 1000)) return $"Fire.Igniting[{spark.Type}].HeatPmPerDamage: maior que 0 e até 1000";
            if (string.IsNullOrWhiteSpace(spark.Cause) || spark.Cause.Contains('|')) return $"Fire.Igniting[{spark.Type}].Cause: obrigatório e sem \"|\"";
        }

        if (Fuels is null) return "Fire.Fuels: bloco inválido";
        foreach (var (name, value) in new[] { ("Fuels.WoodWallPm", Fuels.WoodWallPm), ("Fuels.StoneWallPm", Fuels.StoneWallPm), ("Fuels.RipeCropPm", Fuels.RipeCropPm),
            ("Fuels.WoodsPm", Fuels.WoodsPm), ("Fuels.FirewoodMaxPm", Fuels.FirewoodMaxPm), ("RainPmPerStep", RainPmPerStep), ("SpreadFromPm", SpreadFromPm), ("DangerPm", DangerPm), ("RescueBelowPm", RescueBelowPm) })
            if (value is < 0 or > 1000) return $"Fire.{name}: fora de [0,1000]";
        if (BurnPmPerStep is < 1 or > 1000) return "Fire.BurnPmPerStep: fora de [1,1000]";
        if (OutBelowPm is < 1 or > 500) return "Fire.OutBelowPm: fora de [1,500]";
        if (ImpactHeatPm is < 1 or > 1000) return "Fire.ImpactHeatPm: fora de [1,1000]";
        if (RuinPm is < 1 or > 1000) return "Fire.RuinPm: fora de [1,1000]";
        foreach (var (name, value) in new[] { ("SpreadPerStep", SpreadPerStep), ("WakePerStep", WakePerStep), ("VoiceWake", VoiceWake), ("ChildWake", ChildWake), ("HearPerStep", HearPerStep), ("HelperHurtPerStep", HelperHurtPerStep), ("HelperFatalShare", HelperFatalShare), ("ArsonExecutionShare", ArsonExecutionShare), ("HelpWill", HelpWill), ("HelpWillAltruism", HelpWillAltruism) })
            if (value is not (>= 0 and <= 1)) return $"Fire.{name}: fora de [0,1]";
        foreach (var (name, value) in new[] { ("GrowthPerStep", GrowthPerStep), ("DryFactor", DryFactor), ("WetFactor", WetFactor), ("SoakingRainMm", SoakingRainMm),
            ("BucketLitres", BucketLitres), ("RunMps", RunMps), ("CarryMps", CarryMps), ("LitresPerStockUnit", LitresPerStockUnit), ("CropBurnsFaster", CropBurnsFaster) })
            if (value is not (> 0 and <= 100)) return $"Fire.{name}: precisa ser maior que 0 e até 100";
        if (WetFactor > DryFactor) return "Fire.WetFactor: maior que DryFactor";
        foreach (var (name, value) in new[] { ("SpreadCells", SpreadCells), ("RadiantCells", RadiantCells), ("RadiantPush", RadiantPush), ("GuardPerHand", GuardPerHand), ("SpreadCellsPerWindMs", SpreadCellsPerWindMs), ("WindPush", WindPush), ("HeatPmPerLitre", HeatPmPerLitre),
            ("BeatPm", BeatPm), ("PipedLitresPerMinute", PipedLitresPerMinute), ("RepairHoursPerDay", RepairHoursPerDay), ("Fuels.FirewoodPmPerUnit", Fuels.FirewoodPmPerUnit) })
            if (value is not (>= 0 and <= 1000)) return $"Fire.{name}: fora de [0,1000]";
        if (HarmMin < 0 || HarmMax < HarmMin || HarmMax > 100) return "Fire.HarmMax: HarmMin e HarmMax em [0,100], em ordem";
        foreach (var (name, value) in new[] { ("NoticeCells", NoticeCells), ("AlarmCells", AlarmCells), ("ShoutCells", ShoutCells), ("MaxCrew", MaxCrew), ("WaterCells", WaterCells),
            ("FillSeconds", FillSeconds), ("RiseSeconds", RiseSeconds), ("BreachSeconds", BreachTime), ("HelperMinAge", HelperMinAge), ("ChildAge", ChildAge), ("ArsonGrudge", ArsonGrudge) })
            if (value is < 0 or > 1000) return $"Fire.{name}: fora de [0,1000]";
        if (HelperHarm is < 0 or > 100) return "Fire.HelperHarm: fora de [0,100]";
        if (BreachHarm is < 0 or > 100) return "Fire.BreachHarm: fora de [0,100]";
        if (HelperMaxAge < HelperMinAge) return "Fire.HelperMaxAge: menor que HelperMinAge";
        if (MaxHoldMinutes is < 1 or > 1440) return "Fire.MaxHoldMinutes: fora de [1,1440]";
        if (RepairHours is < 1 or > 100000) return "Fire.RepairHours: fora de [1,100000]";
        if (Brigade?.Problem() is { } brigade) return $"Fire.Brigade: {brigade}";
        return null;
    }
}
