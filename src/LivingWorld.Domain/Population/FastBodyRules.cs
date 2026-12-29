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

    /// <summary>O primeiro campo fora do limite, ou nulo.</summary>
    public string? Validate(bool impact) =>
        !impact ? "Players.Fast: precisa de Players.Impact"
        : !(BlurMps is >= 1 and <= 10_000) ? "Players.Fast.BlurMps: deve ficar entre 1 e 10000"
        : !(BrakeG is >= 0.2 and <= 100) ? "Players.Fast.BrakeG: deve ficar entre 0.2 e 100"
        : !(HungerShare is >= 0 and <= 10) ? "Players.Fast.HungerShare: deve ficar entre 0 e 10"
        : !(WeakHunger is >= 0 and <= 100) ? "Players.Fast.WeakHunger: deve ficar entre 0 e 100"
        : !(FaintHunger >= 0 && (FaintHunger == 0 || FaintHunger < WeakHunger)) ? "Players.Fast.FaintHunger: deve ficar entre 0 e WeakHunger" : null;
}
