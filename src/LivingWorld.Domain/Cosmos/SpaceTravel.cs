namespace LivingWorld.Domain.Cosmos;

/// <summary>#688 (gancho da #697): uma viagem entre estrelas como função do tempo: acelera até o meio (ou até a velocidade máxima), segue e
/// freia igual. Relatividade restrita, com c = 1 ano-luz por ano: quem viaja envelhece <see cref="ShipYears"/>.</summary>
public sealed record Voyage(string Id, string FromId, string ToId, Vec3 FromLy, Vec3 ToLy, long DepartMs, double AccelerationG, double MaxVelocityC)
{
    /// <summary>1 g em anos-luz por ano².</summary>
    private const double LyPerYear2 = 9.80665 * 31_557_600.0 * 31_557_600.0 / (CosmosMath.LightYearKm * 1000);
    public const double YearMs = 31_557_600_000;

    public double DistanceLy => (ToLy - FromLy).Length;

    /// <summary>Uma perna de aceleração: distância, tempo de casa, tempo a bordo; e a velocidade de cruzeiro.</summary>
    private (double Ly, double Years, double Aboard, double Speed) Leg()
    {
        double a = AccelerationG * LyPerYear2, gammaMax = 1 / Math.Sqrt(1 - MaxVelocityC * MaxVelocityC);
        double gamma = Math.Min(gammaMax, 1 + a * DistanceLy / 2), momentum = Math.Sqrt(gamma * gamma - 1);
        return ((gamma - 1) / a, momentum / a, CosmosMath.Log(gamma + momentum) / a, momentum / gamma);
    }

    public double Years => Leg() is var (ly, years, _, speed) && speed > 0 ? 2 * years + Math.Max(0, DistanceLy - 2 * ly) / speed : 0;

    public double ShipYears => Leg() is var (ly, _, aboard, speed) && speed > 0
        ? 2 * aboard + Math.Max(0, DistanceLy - 2 * ly) / speed * Math.Sqrt(1 - speed * speed) : 0;

    public long ArriveMs => DepartMs + (long)Math.Ceiling(Years * YearMs);

    /// <summary>#1179: a nave aos <paramref name="years"/> anos de voo previsto: caminho andado, velocidade (c), fator de Lorentz, anos a bordo e
    /// quanta velocidade o motor já deu e tirou (rapidez), que é o que gasta combustível.</summary>
    internal (double Ly, double Speed, double Gamma, double Aboard, double Burned) At(double years)
    {
        var (ly, leg, aboard, speed) = Leg();
        double a = AccelerationG * LyPerYear2, total = Years, cruise = 1 / Math.Sqrt(1 - speed * speed), t = Math.Clamp(years, 0, total);
        if (speed <= 0) return (0, 0, 1, 0, 0);
        (double Ly, double Speed, double Gamma, double Rapidity) From(double y)
        {
            double momentum = a * y, gamma = Math.Sqrt(1 + momentum * momentum);
            return ((gamma - 1) / a, momentum / gamma, gamma, CosmosMath.Log(gamma + momentum));
        }
        if (t < leg) return From(t) is var up ? (up.Ly, up.Speed, up.Gamma, up.Rapidity / a, up.Rapidity) : default;
        if (t <= total - leg) return (ly + (t - leg) * speed, speed, cruise, aboard + (t - leg) / cruise, aboard * a);
        var down = From(total - t);
        return (DistanceLy - down.Ly, down.Speed, down.Gamma, ShipYears - down.Rapidity / a, 2 * aboard * a - down.Rapidity);
    }

    /// <summary>#1181: aos <paramref name="years"/> anos de voo já freia (o motor aponta para o destino)?</summary>
    internal bool Brakes(double years) => Leg() is var (_, leg, _, speed) && speed > 0 && years >= Years - leg;

    /// <summary>A rapidez que a viagem inteira pede: acelerar e frear.</summary>
    internal double Burn => 2 * Leg().Aboard * AccelerationG * LyPerYear2;

    /// <summary>Em que ano do voo passa pelo ponto a <paramref name="ly"/> da partida.</summary>
    internal double YearsAt(double ly)
    {
        var (reach, leg, _, speed) = Leg();
        double a = AccelerationG * LyPerYear2, total = Years, left = DistanceLy - ly;
        double Started(double d) => Math.Sqrt(Math.Max(0, (1 + a * d) * (1 + a * d) - 1)) / a;
        return ly <= 0 || speed <= 0 ? 0 : left <= 0 ? total : ly < reach ? Started(ly) : left < reach ? total - Started(left) : leg + (ly - reach) / speed;
    }

    /// <summary>Em que ano do voo o motor já deu a rapidez <paramref name="burned"/>; nulo = a viagem não chega a pedir tanto.</summary>
    internal double? YearsWhenBurned(double burned)
    {
        double a = AccelerationG * LyPerYear2, all = Burn;
        if (burned >= all - 1e-9) return null;
        double Sinh(double x) => (CosmosMath.Exp(x) - CosmosMath.Exp(-x)) / 2;
        return burned < all / 2 ? Sinh(Math.Max(0, burned)) / a : Years - Sinh(all - burned) / a;
    }

    /// <summary>Frear do fator de Lorentz <paramref name="gamma"/> até parar: a segunda metade de uma viagem simétrica à volta do ponto.</summary>
    internal static Voyage Braking(Voyage of, Vec3 at, Vec3 along, double gamma)
    {
        double ly = (gamma - 1) / (of.AccelerationG * LyPerYear2);
        return of with { FromLy = at - along * ly, ToLy = at + along * ly };
    }

    /// <summary>Onde está no instante (anos-luz, a partir do centro da galáxia).</summary>
    public Vec3 PositionLy(long ms)
    {
        double total = Years, t = Math.Clamp((ms - DepartMs) / YearMs, 0, total), distance = DistanceLy;
        if (distance <= 0) return ToLy;
        var (ly, years, _, speed) = Leg();
        double a = AccelerationG * LyPerYear2;
        double Started(double y) => (Math.Sqrt(1 + a * y * a * y) - 1) / a;
        double done = t < years ? Started(t) : t > total - years ? distance - Started(total - t) : ly + (t - years) * speed;
        return FromLy + (ToLy - FromLy) * (done / distance);
    }
}
