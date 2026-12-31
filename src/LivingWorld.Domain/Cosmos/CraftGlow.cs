using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#1181: a luz do motor de quem vem freando, vista daqui (<c>Cosmos.Events.Exodus.Craft.Glow</c>). É tudo o que alguém deste mundo pode
/// saber de uma nave a caminho; sem o bloco, ninguém a vê chegar. Fontes em <c>docs/domain/cosmos-voyages.md</c>.</summary>
public sealed record GlowRules
{
    /// <summary>A nave sem combustível (kg), a parte da potência do jato que vira luz e a metade da abertura do facho (graus; 180 = para todo lado).</summary>
    public double DryKg { get; init; } = 5000;
    public double Share { get; init; } = 0.01;
    public double BeamDeg { get; init; } = 180;

    /// <summary>Onde se vê mais fraco que a olho nu: os lugares do cenário que servem de observatório.</summary>
    public IReadOnlyList<SkyAid> Aids { get; init; } = [];
}

/// <summary>#1181: um observatório: o tipo de local (<c>LocationType</c> do cenário) que o é, com alguém trabalhando nele, e a magnitude mais fraca que
/// mostra. Quem o usa mede também distância, velocidade e quando chega.</summary>
public sealed record SkyAid
{
    public int LocationType { get; init; }
    public double Magnitude { get; init; }
}

/// <summary>#1181: a luz que chega aqui num instante: saiu da nave em <paramref name="SentMs"/>, quando ela estava em <paramref name="PosLy"/>.</summary>
/// <param name="Magnitude">Magnitude bolométrica aparente: quanto menor, mais forte.</param>
public sealed record CraftGlow(long SentMs, Vec3 PosLy, double LeftLy, double VelocityC, double Magnitude);

public sealed partial class Passage
{
    private const double C = 299_792_458, G = 9.80665, LyM = CosmosMath.LightYearKm * 1000;

    /// <summary>W/m² de um astro de magnitude bolométrica zero (UAI, resolução B2 de 2015).</summary>
    private const double ZeroMagnitude = 2.518021002e-8;

    /// <summary>A luz da nave que chega ao destino em <paramref name="ms"/>; nulo quando o que chega é de antes de frear, ou de motor parado.</summary>
    public CraftGlow? Glow(GlowRules rules, long ms)
    {
        // a luz que chega agora saiu quando faltava, em anos-luz, o tempo que ela leva: a nave é mais lenta que a luz, então é um instante só
        long low = _who.Voyage.DepartMs, high = Math.Min(ms, EndMs - 1);
        if (high < low) return null;
        bool Here(long sent) => sent + (_who.Voyage.ToLy - Leg(sent).Place).Length * Voyage.YearMs <= ms;
        if (!Here(low)) return null;
        while (high - low > 1)
        {
            long mid = low + (high - low) / 2;
            if (Here(mid)) low = mid; else high = mid;
        }
        var craft = Leg(low);
        if (craft.Route is not { } route || !route.Brakes(craft.Tau)) return null;
        double left = Math.Max((_who.Voyage.ToLy - craft.Place).Length, 1e-12), speed = craft.Speed, gamma = route.At(craft.Tau).Gamma;
        double exhaust = _fixed.ExhaustC, slip = Math.Sqrt(Math.Max(0, 1 - exhaust * exhaust));
        // potência do jato = empuxo × c × (γ − 1) ÷ (γβ), que é o próprio c para luz; o facho e o efeito Doppler juntam a luz para cá
        double power = rules.DryKg * (1 + craft.Fuel) * route.AccelerationG * G * C * (1 - slip) / exhaust * rules.Share;
        double beam = 2 * Math.PI * (1 - DeterministicMath.CosTurns(rules.BeamDeg / 360)), doppler = gamma * (1 + speed);
        double flux = power / (beam * left * LyM * left * LyM) * doppler * doppler * doppler * doppler;
        return flux > 0 ? new CraftGlow(low, craft.Place, left, speed, -2.5 * CosmosMath.Log10(flux / ZeroMagnitude)) : null;
    }

    /// <summary>Desde quando se vê daqui, sem parar até o fim; nulo = nunca. A luz só cresce no fim da viagem: basta recuar até ela sumir.</summary>
    public long? SeenFromMs(GlowRules rules, double limit)
    {
        bool Seen(long at) => Glow(rules, at) is { } g && g.Magnitude <= limit;
        long high = EndMs - 1, step = 3_600_000, low = high;
        if (End != PassageEnd.Arrived || !Seen(high)) return null;
        while (Seen(low))
        {
            high = low;
            if (low <= _who.Voyage.DepartMs) return low;
            (low, step) = (Math.Max(_who.Voyage.DepartMs, low - step), step * 2);
        }
        while (high - low > 1000)
        {
            long mid = low + (high - low) / 2;
            if (Seen(mid)) high = mid; else low = mid;
        }
        return high;
    }
}
