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
