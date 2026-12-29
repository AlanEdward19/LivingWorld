using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1163: o corpo em alta velocidade (<c>Players.Fast</c>): acima da corrida comum (<see cref="PlayerRules.RunMaxMps"/>) ele não para de uma vez, bate no que
/// não desvia, gasta fome conforme corre e quem está na rua mal o vê. Precisa de <see cref="PlayerRules.Impact"/>, que é a regra do choque. Bloco ausente = a
/// corrida por poder de antes.</summary>
public sealed record FastBodyRules
{
    /// <summary>A partir daqui (m/s) o olho comum só vê um rastro. Quem reage N vezes mais rápido enxerga até N vezes isto.</summary>
    public double BlurMps { get; init; } = 15;

    /// <summary>Quanto freia ao parar de correr, em vezes a gravidade da Terra.</summary>
    public double BrakeG { get; init; } = 4;

    /// <summary>A fome da corrida, em vezes a energia que o corpo gastaria (o passo e o ar que empurra); 0 = correr não dá fome.</summary>
    public double HungerShare { get; init; } = 1;

    /// <summary>#1361: o mundo desacelera aos poucos, na reta entre um degrau e outro de <c>time.scale</c>, conforme o corpo vai mais depressa; falso = em degraus.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SmoothTime { get; init; }

    /// <summary>#1361: abaixo desta fome (0–100, 100 = saciado) a corrida por poder perde velocidade, até a de qualquer pessoa no zero; 0 = a fome não pesa na corrida.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double WeakHunger { get; init; }

    /// <summary>#1361: quem insiste em correr com a fome até aqui desmaia; 0 = ninguém desmaia de correr.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double FaintHunger { get; init; }

    /// <summary>#1361: os braços acompanham as pernas: quem corre N vezes mais que uma pessoa se recupera do golpe e da guarda, e revida, em até N vezes menos tempo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool QuickHands { get; init; }

    /// <summary>#1361: quantos graus o corpo muda de rumo de uma vez, em chão firme, sem perder o pé; chão ruim encolhe isto na medida da aderência. Passou, ele cai na
    /// velocidade em que ia. 0 = a curva nunca derruba, e o chão não muda a freada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double TurnDeg { get; init; }

    /// <summary>#1361: em quantos metros, no máximo, quem corre para em chão firme, por mais depressa que vá: quem tem pernas para arrancar assim freia assim. 0 = só a
    /// <see cref="BrakeG"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double StopM { get; init; }

    /// <summary>#1361: a aderência (0,05 a 1, 1 = firme) de um terreno do mapa, pelo id: areia, cascalho, gelo de lago. O tempo (lama, neve, gelo) já conta sozinho.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<int, double>? TerrainGrip { get; init; }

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

    /// <summary>O primeiro campo fora do limite, ou nulo.</summary>
    public string? Validate(bool impact) =>
        !impact ? "Players.Fast: precisa de Players.Impact"
        : !(BlurMps is >= 1 and <= 10_000) ? "Players.Fast.BlurMps: deve ficar entre 1 e 10000"
        : !(BrakeG is >= 0.2 and <= 100) ? "Players.Fast.BrakeG: deve ficar entre 0.2 e 100"
        : !(HungerShare is >= 0 and <= 10) ? "Players.Fast.HungerShare: deve ficar entre 0 e 10"
        : !(WeakHunger is >= 0 and <= 100) ? "Players.Fast.WeakHunger: deve ficar entre 0 e 100"
        : !(FaintHunger >= 0 && (FaintHunger == 0 || FaintHunger < WeakHunger)) ? "Players.Fast.FaintHunger: deve ficar entre 0 e WeakHunger"
        : !(TurnDeg is >= 0 and <= 180) ? "Players.Fast.TurnDeg: deve ficar entre 0 e 180"
        : !(StopM is >= 0 and <= 10_000) ? "Players.Fast.StopM: deve ficar entre 0 e 10000"
        : TerrainGrip?.Values.Any(grip => !(grip is >= 0.05 and <= 1)) == true ? "Players.Fast.TerrainGrip: a aderência deve ficar entre 0.05 e 1"
        : StiffBelowC is { } cold && !(cold is >= -100 and <= 60) ? "Players.Fast.StiffBelowC: deve ficar entre -100 e 60"
        : !(StiffSpanC is >= 0 and <= 100) || StiffBelowC is not null && StiffSpanC <= 0 ? "Players.Fast.StiffSpanC: deve ficar acima de 0 e até 100"
        : !(CeilingSpread is >= 0 and <= 0.9) ? "Players.Fast.CeilingSpread: deve ficar entre 0 e 0.9"
        : !(CeilingGain is >= 0 and <= 10) ? "Players.Fast.CeilingGain: deve ficar entre 0 e 10"
        : !(Strain is >= 0 and <= 100) ? "Players.Fast.Strain: deve ficar entre 0 e 100" : null;
}
