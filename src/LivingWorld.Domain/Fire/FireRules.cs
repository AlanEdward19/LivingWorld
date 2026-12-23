using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Fire;

/// <summary>#210: uma causa de incêndio, dado do cenário. <see cref="Kind"/> diz ao motor quem a sorteia: <c>hearth</c> (fogo de cozinha e
/// lareira, por casa habitada e ano), <c>workshop</c> (por oficina aberta e ano), <c>lightning</c> (raio, por km² e dia de tempestade),
/// <c>arson</c> (mão de alguém, por mágoa forte e ano) ou <c>external</c> (ninguém sorteia: outro sistema a acende por
/// <c>Fires.Ignite</c>, como desastre, poder ou impacto).</summary>
public sealed record FireCause(string Id, string Kind, double Rate = 0, int HeatPm = 80)
{
    public const string Hearth = "hearth", Workshop = "workshop", Lightning = "lightning", Arson = "arson", External = "external";
    public static readonly IReadOnlyList<string> Kinds = [Hearth, Workshop, Lightning, Arson, External];
}

/// <summary>#210: o que pega fogo e quanto (milésimos da madeira seca).</summary>
public sealed record FireFuels
{
    public int WoodWallPm { get; init; } = 1000;
    public int StoneWallPm { get; init; } = 550;
    public int RipeCropPm { get; init; } = 1000;
    public int WoodsPm { get; init; } = 450;
}

/// <summary>#210: quem vem de fora apagar (bombeiros): chega depois de tantos minutos do aviso e joga tantos litros por minuto.</summary>
public sealed record FireBrigade(int ArrivesMinutes, int LitresPerMinute);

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
        new("cozinha", FireCause.Hearth, 0.01, 80),
        new("oficina", FireCause.Workshop, 0.015, 120),
        new("raio", FireCause.Lightning, 0.07, 200),
        new("criminoso", FireCause.Arson, 0.0005, 160),
    ];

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
    public double SpreadCellsPerWindMs { get; init; } = 0.8;
    public double WindPush { get; init; } = 0.12;

    // -------------------------------------------------- gente
    /// <summary>Chance, por passo, de quem dorme no prédio em chamas acordar com a fumaça (cresce com o calor).</summary>
    public double WakePerStep { get; init; } = 0.1;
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
    public string? FirstError()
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
        }

        if (Fuels is null) return "Fire.Fuels: bloco inválido";
        foreach (var (name, value) in new[] { ("Fuels.WoodWallPm", Fuels.WoodWallPm), ("Fuels.StoneWallPm", Fuels.StoneWallPm), ("Fuels.RipeCropPm", Fuels.RipeCropPm),
            ("Fuels.WoodsPm", Fuels.WoodsPm), ("RainPmPerStep", RainPmPerStep), ("SpreadFromPm", SpreadFromPm), ("DangerPm", DangerPm) })
            if (value is < 0 or > 1000) return $"Fire.{name}: fora de [0,1000]";
        if (BurnPmPerStep is < 1 or > 1000) return "Fire.BurnPmPerStep: fora de [1,1000]";
        if (OutBelowPm is < 1 or > 500) return "Fire.OutBelowPm: fora de [1,500]";
        if (ImpactHeatPm is < 1 or > 1000) return "Fire.ImpactHeatPm: fora de [1,1000]";
        if (RuinPm is < 1 or > 1000) return "Fire.RuinPm: fora de [1,1000]";
        foreach (var (name, value) in new[] { ("SpreadPerStep", SpreadPerStep), ("WakePerStep", WakePerStep), ("HearPerStep", HearPerStep), ("ArsonExecutionShare", ArsonExecutionShare), ("HelpWill", HelpWill), ("HelpWillAltruism", HelpWillAltruism) })
            if (value is not (>= 0 and <= 1)) return $"Fire.{name}: fora de [0,1]";
        foreach (var (name, value) in new[] { ("GrowthPerStep", GrowthPerStep), ("DryFactor", DryFactor), ("WetFactor", WetFactor), ("SoakingRainMm", SoakingRainMm),
            ("BucketLitres", BucketLitres), ("RunMps", RunMps), ("LitresPerStockUnit", LitresPerStockUnit), ("CropBurnsFaster", CropBurnsFaster) })
            if (value is not (> 0 and <= 100)) return $"Fire.{name}: precisa ser maior que 0 e até 100";
        if (WetFactor > DryFactor) return "Fire.WetFactor: maior que DryFactor";
        foreach (var (name, value) in new[] { ("SpreadCells", SpreadCells), ("SpreadCellsPerWindMs", SpreadCellsPerWindMs), ("WindPush", WindPush), ("HeatPmPerLitre", HeatPmPerLitre),
            ("BeatPm", BeatPm), ("PipedLitresPerMinute", PipedLitresPerMinute), ("RepairHoursPerDay", RepairHoursPerDay) })
            if (value is not (>= 0 and <= 1000)) return $"Fire.{name}: fora de [0,1000]";
        if (HarmMin < 0 || HarmMax < HarmMin || HarmMax > 100) return "Fire.HarmMax: HarmMin e HarmMax em [0,100], em ordem";
        foreach (var (name, value) in new[] { ("NoticeCells", NoticeCells), ("AlarmCells", AlarmCells), ("ShoutCells", ShoutCells), ("MaxCrew", MaxCrew), ("WaterCells", WaterCells),
            ("FillSeconds", FillSeconds), ("RiseSeconds", RiseSeconds), ("HelperMinAge", HelperMinAge), ("ArsonGrudge", ArsonGrudge) })
            if (value is < 0 or > 1000) return $"Fire.{name}: fora de [0,1000]";
        if (HelperMaxAge < HelperMinAge) return "Fire.HelperMaxAge: menor que HelperMinAge";
        if (MaxHoldMinutes is < 1 or > 1440) return "Fire.MaxHoldMinutes: fora de [1,1440]";
        if (RepairHours is < 1 or > 100000) return "Fire.RepairHours: fora de [1,100000]";
        if (Brigade is { } b && (b.ArrivesMinutes is < 0 or > 1440 || b.LitresPerMinute is < 0 or > 100000)) return "Fire.Brigade: ArrivesMinutes em [0,1440] e LitresPerMinute em [0,100000]";
        return null;
    }
}
