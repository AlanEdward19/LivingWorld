using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1163: o corpo em alta velocidade (<c>Players.Fast</c>): acima da corrida comum (<see cref="PlayerRules.RunMaxMps"/>) ele não para de uma vez, bate no que
/// não desvia, gasta fome conforme corre e quem está na rua mal o vê. Precisa de <see cref="PlayerRules.Impact"/>, que é a regra do choque. Bloco ausente = a
/// corrida por poder de antes.</summary>
public sealed record FastBodyRules
{
    /// <summary>#1383: a corrida de um mundo novo que não declara a sua: a fome, o sono, o frio, a curva e o chão pesam, e a arrancada e a freada têm distância.</summary>
    public static readonly FastBodyRules NewWorld = new()
    {
        WeakHunger = 40,
        FaintHunger = 4,
        QuickHands = true,
        TurnM = 2,
        SkidDeg = 60,
        FallDeg = 130,
        SkidLoss = 0.6,
        ScrapeShare = 0.25,
        WeakSleep = 30,
        SleepShare = 0.25,
        PaceCost = 1200,
        RampS = 0.15,
        StopM = 14,
        StiffBelowC = 8,
        StiffSpanC = 30,
        ColdDamage = "frio",
        CeilingSpread = 0.1,
        CeilingGain = 0.5,
        Strain = 2.6,
        StrainPower = 6,
    };

    /// <summary>A partir daqui (m/s) o olho comum só vê um rastro. Quem reage N vezes mais rápido enxerga até N vezes isto.</summary>
    public double BlurMps { get; init; } = 15;

    /// <summary>Quanto freia ao parar de correr, em vezes a gravidade da Terra.</summary>
    public double BrakeG { get; init; } = 4;

    /// <summary>A fome da corrida, em vezes a energia que o corpo gastaria (o passo e o ar que empurra); 0 = correr não dá fome.</summary>
    public double HungerShare { get; init; } = 1;

    /// <summary>#1361: o mundo desacelera aos poucos entre um degrau e outro de <c>time.scale</c>, e nunca tanto que, para quem corre, ir mais depressa pareça ir mais devagar; falso = em degraus.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SmoothTime { get; init; }

    /// <summary>#1361: abaixo desta fome (0–100, 100 = saciado) a corrida por poder perde velocidade, até a de qualquer pessoa no zero; 0 = a fome não pesa na corrida.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double WeakHunger { get; init; }

    /// <summary>#1361: quem insiste em correr com a fome até aqui desmaia; 0 = ninguém desmaia de correr.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double FaintHunger { get; init; }

    /// <summary>#1361: os braços acompanham as pernas: quem corre N vezes mais que uma pessoa se recupera do golpe e da guarda, e revida, em até N vezes menos tempo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool QuickHands { get; init; }

    /// <summary>#1361: o raio (m) da curva mais fechada que o pé segura em chão firme, no passo de quem corre: a aceleração de lado que ele aguenta é a velocidade ao
    /// quadrado sobre este raio, e chão ruim a encolhe na medida da aderência. O que passa disso soma, comando após comando, até o chão dar conta. 0 = a curva nunca
    /// derruba, e o chão não muda a freada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double TurnM { get; init; }

    /// <summary>#1361: com quantos graus de curva por segurar ele começa a derrapar e a perder velocidade; só conta o que passa da corrida de uma pessoa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? SkidDeg { get; init; }

    /// <summary>#1361: com quantos ele cai, se insistir quando já derrapa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FallDeg { get; init; }

    /// <summary>#1361: quanto da velocidade a derrapagem tira no limite da queda (0 a 1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? SkidLoss { get; init; }

    /// <summary>#1361: quanto da velocidade do tombo vira choque no corpo (0 a 1); o resto ele leva até o que houver adiante.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? ScrapeShare { get; init; }

    /// <summary>#1361: em quantos metros, no máximo, quem corre para em chão firme, por mais depressa que vá: quem tem pernas para arrancar assim freia assim. 0 = só a
    /// <see cref="BrakeG"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double StopM { get; init; }

    /// <summary>#1361: a aderência (0,05 a 1, 1 = firme) de um terreno do mapa, pelo id: areia, cascalho, gelo de lago. O tempo (lama, neve, gelo) é <see cref="DayGrip"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<int, double>? TerrainGrip { get; init; }

    /// <summary>#1361: a aderência do chão conforme o tempo do dia; nulo = a de costume.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DayGripRules? DayGrip { get; init; }

    /// <summary>#1361: abaixo deste sono (0–100, 100 = descansado) o cansaço tira velocidade da corrida por poder e ela pesa mais; 0 = quem corre por poder não cansa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double WeakSleep { get; init; }

    /// <summary>#1361: quanto de sono a corrida gasta para cada ponto de fome que ela custa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double SleepShare { get; init; }

    /// <summary>#1361: o que cada metro custa a mais (joules) na raiz do que ele passa da corrida de uma pessoa, no lugar do ar empurrado; 0 = o ar, com o quadrado da
    /// velocidade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double PaceCost { get; init; }

    /// <summary>#1361: abaixo desta sensação (°C) o frio enrijece o corpo e tira velocidade da corrida por poder; nulo = o frio não pesa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? StiffBelowC { get; init; }

    /// <summary>#1361: quantos graus abaixo dali só sobra a corrida de qualquer pessoa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double StiffSpanC { get; init; }

    /// <summary>#1361: o tipo de dano que é frio nos poderes deste mundo: quem resiste a ele enrijece menos. Nulo = ninguém resiste.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ColdDamage { get; init; }

    /// <summary>#1361: quanto o teto de uma pessoa foge, para mais ou para menos, da velocidade que o poder diz (0 a 0,9): ninguém nasce igual. 0 = todos iguais.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double CeilingSpread { get; init; }

    /// <summary>#1361: quanto o domínio inteiro do poder soma ao teto (0,5 = metade a mais). O mesmo ganho deixa sustentar o extremo por mais tempo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double CeilingGain { get; init; }

    /// <summary>#1361: quantas vezes a mais a corrida custa no próprio teto; longe dele, quase nada. 0 = o esforço não conta.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Strain { get; init; }

    /// <summary>#1361: quão de repente o esforço cresce perto do teto (a potência); nulo = 6.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? StrainPower { get; init; }

    /// <summary>#1361: a arrancada: em quantos segundos de mundo a corrida por poder fica 2,7 vezes mais rápida, a partir da de uma pessoa. O teto e o domínio de cada um
    /// a encurtam. 0 = chega à velocidade inteira de uma vez.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double RampS { get; init; }

    /// <summary>O primeiro campo fora do limite, ou nulo.</summary>
    public string? Validate(bool impact) =>
        !impact ? "Players.Fast: precisa de Players.Impact"
        : !(BlurMps is >= 1 and <= 10_000) ? "Players.Fast.BlurMps: deve ficar entre 1 e 10000"
        : !(BrakeG is >= 0.2 and <= 100) ? "Players.Fast.BrakeG: deve ficar entre 0.2 e 100"
        : !(HungerShare is >= 0 and <= 10) ? "Players.Fast.HungerShare: deve ficar entre 0 e 10"
        : !(WeakHunger is >= 0 and <= 100) ? "Players.Fast.WeakHunger: deve ficar entre 0 e 100"
        : !(FaintHunger >= 0 && (FaintHunger == 0 || FaintHunger < WeakHunger)) ? "Players.Fast.FaintHunger: deve ficar entre 0 e WeakHunger"
        : !(TurnM is >= 0 and <= 1000) ? "Players.Fast.TurnM: deve ficar entre 0 e 1000"
        : !((SkidDeg ?? 60) is >= 1 and <= 360) ? "Players.Fast.SkidDeg: deve ficar entre 1 e 360"
        : !((FallDeg ?? 130) <= 720 && (FallDeg ?? 130) > (SkidDeg ?? 60)) ? "Players.Fast.FallDeg: deve ficar acima de SkidDeg e até 720"
        : !((SkidLoss ?? 0) is >= 0 and <= 0.95) ? "Players.Fast.SkidLoss: deve ficar entre 0 e 0.95"
        : !((ScrapeShare ?? 0) is >= 0 and <= 1) ? "Players.Fast.ScrapeShare: deve ficar entre 0 e 1"
        : DayGrip?.Validate() is { } day ? day
        : !(RampS is >= 0 and <= 600) ? "Players.Fast.RampS: deve ficar entre 0 e 600"
        : !(WeakSleep is >= 0 and <= 100) ? "Players.Fast.WeakSleep: deve ficar entre 0 e 100"
        : !(SleepShare is >= 0 and <= 10) ? "Players.Fast.SleepShare: deve ficar entre 0 e 10"
        : !(PaceCost is >= 0 and <= 1_000_000) ? "Players.Fast.PaceCost: deve ficar entre 0 e 1000000"
        : (StrainPower ?? 1) is < 1 or > 12 ? "Players.Fast.StrainPower: deve ficar entre 1 e 12"
        : !(StopM is >= 0 and <= 10_000) ? "Players.Fast.StopM: deve ficar entre 0 e 10000"
        : TerrainGrip?.Values.Any(grip => !(grip is >= 0.05 and <= 1)) == true ? "Players.Fast.TerrainGrip: a aderência deve ficar entre 0.05 e 1"
        : StiffBelowC is { } cold && !(cold is >= -100 and <= 60) ? "Players.Fast.StiffBelowC: deve ficar entre -100 e 60"
        : !(StiffSpanC is >= 0 and <= 100) || StiffBelowC is not null && StiffSpanC <= 0 ? "Players.Fast.StiffSpanC: deve ficar acima de 0 e até 100"
        : !(CeilingSpread is >= 0 and <= 0.9) ? "Players.Fast.CeilingSpread: deve ficar entre 0 e 0.9"
        : !(CeilingGain is >= 0 and <= 10) ? "Players.Fast.CeilingGain: deve ficar entre 0 e 10"
        : !(Strain is >= 0 and <= 100) ? "Players.Fast.Strain: deve ficar entre 0 e 100" : null;
}

/// <summary>#1361: a aderência (0,05 a 1, 1 = chão seco) de cada chão do dia para quem corre por poder. A rua calçada não vira lama.</summary>
public sealed record DayGripRules
{
    public double Wet { get; init; } = 0.85;
    public double Mud { get; init; } = 0.5;
    public double HeavyMud { get; init; } = 0.35;
    public double Snow { get; init; } = 0.45;
    public double DeepSnow { get; init; } = 0.3;
    public double Frozen { get; init; } = 0.7;

    /// <summary>O chão molhado que congelou.</summary>
    public double Ice { get; init; } = 0.15;

    /// <summary>A partir de quantos milímetros (de água) a neve é funda.</summary>
    public int DeepSnowMm { get; init; } = 10;

    internal string? Validate() =>
        new[] { Wet, Mud, HeavyMud, Snow, DeepSnow, Frozen, Ice }.Any(grip => !(grip is >= 0.05 and <= 1)) ? "Players.Fast.DayGrip: a aderência deve ficar entre 0.05 e 1"
        : DeepSnowMm is < 1 or > 10_000 ? "Players.Fast.DayGrip.DeepSnowMm: deve ficar entre 1 e 10000" : null;
}
