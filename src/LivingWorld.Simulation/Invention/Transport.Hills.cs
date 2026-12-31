using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;

namespace LivingWorld.Simulation.Invention;

/// <summary>#1221: a carga no relevo contínuo. O sobe e desce do meio do caminho entra no que o carro e o animal levam e no tempo; na descida
/// mais íngreme que o rolar, quem puxa segura o carro com a mesma força. Quem leva carga toma a rota mais longa e menos íngreme quando chega antes
/// por ela. Mundo sem <c>Relief</c> não passa por aqui.</summary>
internal static partial class Transport
{
    /// <summary>A mesma saída, com o mesmo tempo do dia, por outra rota.</summary>
    private static Way By(in Way way, GentleRoute other) => way with
    {
        Ground = other.Ground,
        Slope = other.Slope,
        Gentle = null,
        Km = way.Km * Math.Max(1, other.Ground.Total - 1) / Math.Max(1, way.Ground.Total - 1),
    };

    /// <summary>O meio passa pela outra rota: o vau e, para o carro, as células sem caminho.</summary>
    private static bool Fits(InventionRules rules, int offRoad, in Means m, GentleRoute other) =>
        !(m.HasCart && (other.Ground.DepthMm > rules.Haul!.CartFordMm || other.Route.OffNet > offRoad)) && !(m.AnimalId != 0 && other.Ground.DepthMm > rules.Haul!.AnimalFordMm);

    /// <summary>As três partes da rota (plano, subida, descida): que parte das células e com que declive médio (tangente).</summary>
    private static (double Share, double Grade) Part(in Way way, int part)
    {
        var slope = way.Slope!;
        double metres = way.Km * 1000;
        return part switch
        {
            1 => (slope.UpShare, slope.UpShare <= 0 ? 0 : Math.Min(1, slope.UpM / Math.Max(1, metres * slope.UpShare))),
            2 => (slope.DownShare, slope.DownShare <= 0 ? 0 : Math.Min(1, slope.DownM / Math.Max(1, metres * slope.DownShare))),
            _ => (Math.Max(0, 1 - slope.UpShare - slope.DownShare), 0),
        };
    }

    /// <summary>A força (N) por grama de peça e carga neste piso e nesta parte: na subida, o rolar mais o peso; na descida, o que falta para o carro não
    /// correr sozinho (o freio é quem puxa) ou, na suave, o que resta do rolar.</summary>
    private static double HillForceN(InventionRules rules, in Way way, in PullProfile cart, int kind, int part, double grade)
    {
        double roll = cart.ResistancePpm(way.RollPm(rules.Haul!, kind), way.SlidePm) / 1_000_000.0;
        return Math.Abs(part == 2 ? roll - grade : roll + grade) / 1000.0 * rules.GravityMmS2 / 1000.0;
    }

    /// <summary>O que o meio leva pela melhor das rotas (g).</summary>
    private static long HillCapacityG(InventionRules rules, in Means m, in Way way)
    {
        long most = HillLoadG(rules, m, way);
        foreach (var other in way.Gentle ?? []) if (Fits(rules, way.OffRoad, m, other)) most = Math.Max(most, HillLoadG(rules, m, By(way, other)));
        return most;
    }

    private static long HillLoadG(InventionRules rules, in Means m, in Way way)
    {
        var haul = rules.Haul!;
        double pull = PullN(rules, m), rough = haul.ShortEffortPm / 1000.0;
        if (!m.HasCart)
        {
            if (m.Animal is not { } pack) return 0;
            // o lombo sobe a carga e o próprio corpo com a força que o animal tem
            var (share, grade) = Part(way, 1);
            double most = pack.PackKg * 1000.0;
            if (grade > 0) most = Math.Min(most, (share * 1000 <= haul.ShortSharePm ? pull * rough : pull) / (grade / 1000.0 * rules.GravityMmS2 / 1000.0) - pack.MassKg * 1000.0);
            return (long)Math.Max(0, most * m.TrainedPm / 1000);
        }
        double best = m.Cart.HoldsG;
        for (int part = 0; part < 3; part++)
        {
            var (share, grade) = Part(way, part);
            if (share <= 0) continue;
            for (int kind = 0; kind < way.Ground.Cells.Length; kind++)
            {
                int cells = way.Ground.Cells[kind];
                if (cells == 0) continue;
                double effort = cells * share * 1000 <= (double)haul.ShortSharePm * way.Ground.Total ? pull * rough : pull;
                best = Math.Min(best, effort / Math.Max(1e-9, HillForceN(rules, way, m.Cart, kind, part, grade)) - m.Cart.MassG);
            }
        }
        return (long)Math.Max(0, best * m.CartQualityPm / 1000);
    }

    /// <summary>Quanto o meio alonga a ida de sempre com esta carga, pela rota que ele toma (<see cref="Chosen"/>).</summary>
    private static double HillPace(WorldState world, in Means m, in Way way, long grams) => Chosen(world, m, way, grams) is { } by
        ? by.Ratio * HillPaceOn(world, m, By(way, by), grams)
        : HillPaceOn(world, m, way, grams);

    /// <summary>O tempo por carga entregue: o que não cabe no meio nem nas costas pede outra ida.</summary>
    private static double PerLoad(WorldState world, in Means m, in Way way, long grams)
    {
        double takes = HillLoadG(world.InventionRules!, m, way) + world.StreetRules.CarryMaxKg * 1000.0;
        return HillPaceOn(world, m, way, grams) * Math.Max(1, grams / Math.Max(1, takes));
    }

    private static double HillPaceOn(WorldState world, in Means m, in Way way, long grams)
    {
        var rules = world.InventionRules!;
        long on = Math.Min(grams, HillLoadG(rules, m, way));
        double back = world.StreetsOn ? Mobility.LoadFactorOfKg(world.StreetRules, (grams - on) / 1000.0) : 1.0;
        double walk = WorldScale.ReferenceWalkMps * 1000, free = FreeMmS(m), power = (double)PullN(rules, m) * PullSpeed(rules, m);
        // o que a mesma rota custa a quem anda sem carga (km de chão bom): o plano, piso a piso, e as horas da subida
        double plain = 0, time = 0, perCell = way.Km / Math.Max(1, way.Ground.Total), climb = way.Slope!.UpM * world.Map.Cost.AltitudeWeight * WalkKmPerHour;
        for (int kind = 0; kind < way.Ground.Cells.Length; kind++)
        {
            int cells = way.Ground.Cells[kind];
            if (cells == 0) continue;
            double factor = StreetRoutes.FactorOf(world.StreetRules, SurfaceOf(kind)) * (kind < 3 ? way.SoftWalk : way.HardWalk);
            plain += cells * factor * perCell;
            for (int part = 0; part < 3; part++)
            {
                var (share, grade) = Part(way, part);
                if (share <= 0) continue;
                double least = factor * walk / free;
                if (m.HasCart) least = Math.Max(least, walk * HillForceN(rules, way, m.Cart, kind, part, grade) * (m.Cart.MassG + on) / Math.Max(1e-9, power));
                time += cells * share * least * perCell;
            }
        }
        // quem não puxa carro sobe a própria carga: o animal, com a potência dele; o carro já a pagou na força
        double lifted = m.HasCart || m.Animal is not { } pack || way.Slope.UpM <= 0 ? 0
            : way.Slope.UpM * (pack.MassKg + on / 1000.0) * rules.GravityMmS2 / 1000.0 / Math.Max(1e-9, power / 1000.0) / 3600.0 * WalkKmPerHour;
        time = m.HasCart ? Math.Max(time, plain + climb) : Math.Max(time, plain) + Math.Max(climb, lifted);
        return Math.Max(back, plain + climb <= 0 ? 1.0 : Math.Max(1.0, time / (plain + climb)));
    }

    /// <summary>A rota que este meio toma com esta carga: a que leva a carga em menos tempo; nulo = a de sempre. Não olha a chuva de hoje: o caminho de
    /// quem já saiu não muda no meio da ida.</summary>
    private static GentleRoute? Chosen(WorldState world, in Means m, in Way today, long grams)
    {
        if (today.Slope is null || today.Gentle is not { Length: > 0 } others || !m.Any) return null;
        var way = today with { WeatherRollPm = 1000, SnowRollPm = 1000, SlidePm = 1000, SoftWalk = 1, HardWalk = 1 };
        GentleRoute? by = null;
        double best = PerLoad(world, m, way, grams);
        foreach (var other in others)
        {
            if (!Fits(world.InventionRules!, way.OffRoad, m, other)) continue;
            double time = other.Ratio * PerLoad(world, m, By(way, other), grams);
            if (time < best - 1e-9) (best, by) = (time, other);
        }
        return by;
    }

    private static Way Taken(WorldState world, in Means m, in Way way, long grams) => Chosen(world, m, way, grams) is { } other ? By(way, other) : way;

    /// <summary>As células da ida de quem leva carga por outra rota; nulo quando vai pela de sempre.</summary>
    internal static IReadOnlyList<CellCoord>? CellsFor(WorldState world, Npc npc, CellCoord from, CellCoord to, bool stairs) =>
        PathFor(world, npc, from, to) is { } by ? StreetRoutes.PathOf(world, from, to, stairs, by) : null;

    /// <summary>A rota de quem leva carga, quando não é a de sempre: o corpo anda por onde o tempo foi contado.</summary>
    internal static StreetRoute? PathFor(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (world.Map.Geology is null || !Laden(world, npc.Id.Value) || from == to) return null;
        var held = HeldBy(world, npc);
        return held.Any ? Chosen(world, held, WayOf(world, from, to), LoadGrams(world, npc))?.Route : null;
    }
}
