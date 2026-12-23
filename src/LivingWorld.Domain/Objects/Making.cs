using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#304: a peça que anda com alguém em cima, por força humana: a velocidade que a física deu ao desenho (m/s). A peça mora na casa como qualquer móvel; quem sai para a loja vai nela
/// se ninguém a levou.</summary>
public sealed record HomeRide(double Mps, int Wheels);

/// <summary>#304: a invenção no sandbox, tudo em dado (bloco <c>Making</c>, opcional: ausente = ninguém inventa e o mundo é o de antes). Quem tem um ofício de oficina, uma habilidade de <c>Skills</c> a partir de
/// <c>MinSkill</c> e um motivo tenta, com chance <c>DailyChance</c> por dia vezes a força do motivo, a abertura e a aspiração (<c>Aspiration</c>, <c>AspirationFactor</c>). O motivo é uma falta que o mundo mediu: a peça que uma
/// casa quis, podia pagar e não coube (lembrada por <c>RememberDays</c>), ou horas demais andando (<see cref="MakingRide.WalkedHours"/>); a da própria casa pesa inteira e a da freguesia, <c>TradeShare</c>. O protótipo gasta o
/// material pago (<c>Material</c>, a madeira, a <c>MaterialPrice</c>) e horas de bancada (<c>JointHours</c> a mais que as das peças de origem); dá certo com <c>SuccessBase</c> + <c>SuccessPerSkill</c> por ponto.
/// <c>CopyHoursFactor</c>: quantas vezes mais demora a primeira cópia de quem não a inventou. <c>PricePerHour</c> e <c>PricePerUnit</c>: o menor preço da peça feita, pelas horas e pela madeira. <c>MaxKinds</c> e <c>GapDays</c>
/// limitam o ritmo.</summary>
public sealed record MakingRules(
    IReadOnlyList<int> Skills, double MinSkill, double DailyChance, double TradeShare, int RememberDays, string? Aspiration, double AspirationFactor,
    int Material, long MaterialPrice, int JointHours, double SuccessBase, double SuccessPerSkill, double CopyHoursFactor, int MaxKinds, int GapDays, int Hour,
    long PricePerHour, long PricePerUnit, double PracticePerHour, MakingWish Wish, IReadOnlyDictionary<string, string> Texts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MakingRide? Ride = null);

/// <summary>O desejo que a peça nova desperta em quem a vê na loja: a chance do dia (%) e os traços que pesam.</summary>
public sealed record MakingWish(double Chance, IReadOnlyDictionary<string, double> Traits);

/// <summary>#304: a natureza e o corpo para o veículo de força humana. Quem pedala dá <c>PowerW</c> (o que chega às rodas); a roda de 1 m rola com <c>Rolling</c> do peso (cresce com 1/√diâmetro); o ar pesa <c>DragAreaM2</c>;
/// a madeira tem <c>DensityKgM3</c> e aguenta <c>BendMpa</c> com a folga <c>SafetyFactor</c>; cada unidade de material tem <c>KgPerUnit</c>. <c>MinGain</c>: quantas vezes mais rápido que a pé para valer. <c>WalkedHours</c>: horas
/// andando por semana, na casa, que incomodam. <c>JudgmentNoise</c>: o erro de quem não sabe nada ao imaginar a peça.</summary>
public sealed record MakingRide(
    double PowerW, double RiderKg, double Rolling, double DragAreaM2, double DensityKgM3, double BendMpa, double SafetyFactor, double KgPerUnit, double MinGain, double WalkedHours, double JudgmentNoise,
    int Tries, double HoursPerKg, string Color);

/// <summary>#304: o veículo como medidas (m): <c>Wheels</c> rodas de <c>Diameter</c> por <c>Thick</c>, uma trave de <c>Length</c> por <c>Beam</c> (quadrada). Nada diz o que é: a física diz se anda.</summary>
public sealed record RideShape(int Wheels, double Diameter, double Thick, double Length, double Beam)
{
    private const double Gravity = 9.81, AirDensity = 1.2;

    /// <summary>Massa (kg): as rodas maciças e a trave, com um assento e o que prende (a metade da trave a mais).</summary>
    public double MassKg(MakingRide r) => r.DensityKgM3 * (Wheels * Math.PI / 4 * Diameter * Diameter * Thick + 1.5 * Length * Beam * Beam);

    /// <summary>A trave aguenta quem senta no meio: M = P·L/4, W = b³/6.</summary>
    public bool Holds(MakingRide r) => r.RiderKg * Gravity * Length / 4 / (Beam * Beam * Beam / 6) <= r.BendMpa * 1_000_000 / r.SafetyFactor;

    /// <summary>A velocidade em que a força de quem pedala empata com o rolamento e o ar: P = v (Crr·m·g + ½·ρ·CdA·v²), por bisseção.</summary>
    public double Speed(MakingRide r)
    {
        if (Wheels < 2 || Diameter <= 0) return 0;
        double pull = r.Rolling / Math.Sqrt(Diameter) * (MassKg(r) + r.RiderKg) * Gravity, lo = 0, hi = 30;
        for (int i = 0; i < 40; i++)
        {
            double v = (lo + hi) / 2;
            if (v * (pull + 0.5 * AirDensity * r.DragAreaM2 * v * v) < r.PowerW) lo = v; else hi = v;
        }

        return lo;
    }
}
