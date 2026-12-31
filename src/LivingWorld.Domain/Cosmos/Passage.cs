namespace LivingWorld.Domain.Cosmos;

/// <summary>#1179: como a viagem acabou: chegou; ficou à deriva e ninguém achou a tempo; quem ia dentro morreu; a nave se desfez.</summary>
public enum PassageEnd { Arrived, Adrift, Died, Destroyed }

public enum PassageStatus { Underway, Adrift, Arrived, Lost }

/// <summary>#1179: o que aconteceu num instante da viagem.</summary>
public enum PassageMomentKind { Departed, Hazard, FuelOut, Found, GivenUp, Ordered, Died, Destroyed, Arrived }

/// <param name="What">O perigo do dado, ou a ordem.</param>
/// <param name="Hull">O que tirou do casco e da saúde (fração do inteiro), do combustível (em vezes o da viagem) e do suporte de vida (anos).</param>
public sealed record PassageMoment(long AtMs, PassageMomentKind Kind, string? What = null, double Hull = 0, double Fuel = 0, double SupportYears = 0,
    double Health = 0, double DelayDays = 0, double OffKm = 0);

/// <summary>#1179: a nave num instante. <paramref name="Fuel"/>: em vezes o que a viagem pedia ao partir. <paramref name="LeftLy"/>: quanto falta.</summary>
public sealed record PassageState(PassageStatus Status, Vec3 PosLy, double LeftLy, double VelocityC, double Fuel, double Hull, double SupportYears, double Health, double AboardYears);

/// <summary>#1179: um futuro que ainda não é o do mundo: o que veio antes de <paramref name="SinceMs"/> é o que houve; dali em diante, sem
/// perigo nenhum (<paramref name="Salt"/> nulo: a previsão) ou com outro sorteio (a chance).</summary>
public sealed record Outlook(long SinceMs, ulong? Salt);

/// <summary>#1179: uma viagem do começo ao fim, com o que acontece no caminho: função pura da semente, do dado e das ordens dadas. Nada
/// anda por tick: o estado num instante se refaz da última mudança antes dele.</summary>
public sealed partial class Passage
{
    private readonly Castaway _who;
    private readonly PassagePilot.Fixed _fixed;
    private readonly IReadOnlyList<CraftLeg> _turns;

    internal Passage(Castaway who, PassagePilot.Fixed constants, IReadOnlyList<CraftLeg> turns, IReadOnlyList<PassageMoment> moments, PassageEnd end, double offKm)
    {
        (_who, _fixed, _turns, Moments, End, OffKm) = (who, constants, turns, moments, end, offKm);
        EndMs = moments[^1].AtMs;
        (Health, AboardYears) = (Math.Clamp(turns[^1].Health, 0, 1), turns[^1].Aboard);
    }

    public PassageEnd End { get; }
    public long EndMs { get; }

    /// <summary>A saúde (0 a 1) e os anos a bordo de quem veio, no fim.</summary>
    public double Health { get; }
    public double AboardYears { get; }

    /// <summary>Quanto a descida se afasta de onde mirava; e, com ordem de desvio, a célula pedida, ou longe do mapa.</summary>
    public double OffKm { get; }
    public (int X, int Y)? Cell { get; internal init; }
    public bool Away { get; internal init; }
    public IReadOnlyList<PassageMoment> Moments { get; }

    public PassageState At(long ms)
    {
        var craft = Leg(ms);
        var status = ms >= EndMs ? End == PassageEnd.Arrived ? PassageStatus.Arrived : PassageStatus.Lost : craft.Route is null ? PassageStatus.Adrift : PassageStatus.Underway;
        return new PassageState(status, craft.Place, (_who.Voyage.ToLy - craft.Place).Length, craft.Speed, craft.Fuel / _fixed.TripFuel, Math.Clamp(craft.Hull, 0, 1),
            Math.Max(0, craft.Support), Math.Clamp(craft.Health, 0, 1), craft.Aboard);
    }

    private CraftLeg Leg(long ms)
    {
        double years = Math.Max(0, (Math.Min(ms, EndMs) - _who.Voyage.DepartMs) / Voyage.YearMs);
        int i = _turns.Count - 1;
        while (i > 0 && _turns[i].Now > years) i--;
        return _turns[i].Until(_fixed, years);
    }

    public static Passage Of(CosmosWorld world, Castaway who, IReadOnlyList<VoyageOrder>? orders = null, Outlook? outlook = null) =>
        new PassagePilot(world, who, orders ?? [], outlook).Fly();

    /// <summary>A chance (0 a 1) de chegar vista de agora, por quem não sabe o futuro: a parte dos outros sorteios em que chega.</summary>
    public static double Chance(CosmosWorld world, Castaway who, IReadOnlyList<VoyageOrder>? orders, long nowMs, int draws = 100)
    {
        int arrived = 0;
        for (int i = 1; i <= draws; i++) if (Of(world, who, orders, new Outlook(nowMs, (ulong)i)).End == PassageEnd.Arrived) arrived++;
        return arrived / (double)draws;
    }
}

/// <summary>#1179: a nave entre uma mudança e a seguinte. Com rota, segue <see cref="Route"/> no ano de voo <see cref="Tau"/>; sem, vai à deriva.</summary>
/// <param name="Start">O ano da viagem em que a perna começou, no ano de voo <paramref name="From"/> dela.</param>
/// <param name="Delayed">O atraso já sofrido nesta perna, e <paramref name="Owed"/> o que falta sofrer: até lá avança à metade do ritmo.</param>
internal sealed record CraftLeg(Voyage? Route, double Start, double From, double Tau, double Delayed, double Owed, Vec3 Drift, Vec3 Along, double DriftSpeed,
    double DriftGamma, double Aboard, double Fuel, double Hull, double Support, double Health)
{
    /// <summary>O ano da viagem, desde a partida.</summary>
    public double Now => Start + (Tau - From) + Delayed;
    public double Arrival => Now + (Route!.Years - Tau) + Owed;
    public Vec3 Place => Route is null ? Drift : Route.FromLy + Along * Route.At(Tau).Ly;
    public double Speed => Route is null ? DriftSpeed : Route.At(Tau).Speed;

    /// <summary>Em que ano da viagem passa pelo ano de voo <paramref name="tau"/>.</summary>
    public double When(double tau) => Now + (tau - Tau) + Math.Min(tau - Tau, Owed);

    /// <summary>Os anos a bordo daqui até lá.</summary>
    public double AboardTo(double tau) => Route!.At(tau) is var there ? there.Aboard - Route.At(Tau).Aboard + Math.Min(tau - Tau, Owed) / there.Gamma : 0;

    public CraftLeg To(PassagePilot.Fixed c, double tau)
    {
        if (tau <= Tau) return this;
        double burned = Route!.At(tau).Burned - Route.At(Tau).Burned, slow = Math.Min(tau - Tau, Owed);
        return Aged(c, AboardTo(tau)) with { Tau = tau, Delayed = Delayed + slow, Owed = Owed - slow, Fuel = Math.Max(0, (1 + Fuel) * CosmosMath.Exp(-burned / c.ExhaustC) - 1) };
    }

    public CraftLeg Until(PassagePilot.Fixed c, double year)
    {
        double wait = year - Now;
        if (wait <= 0) return this;
        if (Route is null) return Aged(c, wait / DriftGamma) with { Delayed = Delayed + wait, Drift = Drift + Along * (DriftSpeed * wait) };
        double tau = Tau + (wait <= 2 * Owed ? wait / 2 : wait - Owed);
        if (tau <= Route.Years) return To(c, tau);
        // já chegou lá em cima e espera o que sobrou do atraso
        var there = To(c, Route.Years);
        double rest = Math.Min(year - there.Now, there.Owed);
        return there.Aged(c, rest) with { Delayed = there.Delayed + rest, Owed = there.Owed - rest };
    }

    private CraftLeg Aged(PassagePilot.Fixed c, double years) => this with { Aboard = Aboard + years, Support = Support - years, Health = Health - years * c.HealthPerYear };
}
