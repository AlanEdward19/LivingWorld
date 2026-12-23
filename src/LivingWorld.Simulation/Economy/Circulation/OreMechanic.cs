using LivingWorld.Domain.Economy;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;

namespace LivingWorld.Simulation.Economy.Circulation;

/// <summary>#168: de onde vem o ferro (<see cref="OreRules"/>). O dia da turma da oficina se divide entre cavar o minério do brejo da cidade
/// (a água mais perto; a ida come a jornada) e fundir e bater. O minério sai do depósito, que recresce devagar: esgotado, só sai o que
/// recresceu. O minério é cavado e queimado no mesmo dia, então não fica em estoque.</summary>
internal static class OreMechanic
{
    /// <summary>Quanto do ferro <paramref name="wanted"/> a turma faz hoje, com <paramref name="forgeDay"/> = o que ela faria num dia só de
    /// forja; tira o minério do depósito. Sem a regra, tudo o que se queria.</summary>
    public static long Smelt(WorldState world, Workplace workplace, long wanted, long forgeDay, int workers, long now)
    {
        if (wanted <= 0 || world.EconomyRules.Circulation?.Ore is not { } rules || world.FindCity(workplace.City) is not { } city) return wanted;
        long left = Left(world, city, rules, now);
        double digDay = rules.DigPerWorkerDay * Math.Max(1, workers) * WalkShare(world, workplace, rules);
        if (digDay <= 0 || forgeDay <= 0) return 0;
        double dayPerUnit = 1.0 / forgeDay + rules.OrePerIron / digDay;
        long made = Math.Min(wanted, Math.Max(1, (long)Math.Floor(1.0 / dayPerUnit)));
        made = Math.Min(made, (long)Math.Floor(left / rules.OrePerIron));
        if (made <= 0) return 0;
        long ore = (long)Math.Ceiling(made * rules.OrePerIron);
        city.OpenCommons().OreLeft = Math.Max(0, left - ore);
        city.OpenCommons().OreTick = now;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Cities));
        world.PurchaseTally.OreDug += ore;
        return made;
    }

    /// <summary>O minério de hoje. O que recresceu é a diferença entre duas contas inteiras feitas do começo do mundo: com a oficina cavando
    /// todo dia, a fração de um dia entra no seguinte em vez de se perder.</summary>
    private static long Left(WorldState world, LivingWorld.Domain.Cities.City city, OreRules rules, long now)
    {
        if (city.Commons?.OreLeft is not { } left) return rules.Deposit;
        long year = (long)world.Calendar.HoursPerMonth * world.Calendar.MonthsPerYear;
        long Grown(long tick) => (long)((Int128)tick * rules.RegrowthPerYear / year);
        return Math.Min(rules.Deposit, left + Math.Max(0, Grown(now) - Grown(city.Commons.OreTick)));
    }

    /// <summary>A parte da jornada que sobra da ida e volta ao brejo; sem água no raio, a turma cava à porta (o depósito é da cidade).</summary>
    private static double WalkShare(WorldState world, Workplace workplace, OreRules rules)
    {
        double day = Math.Max(1, world.StreetRules.CrewHoursPerDay);
        return NaturalWaterSystem.NearestWater(world, workplace.Location, rules.SearchRadius) is { } bog ? Math.Clamp((day - 2.0 * bog.Ticks) / day, rules.DigShareMin, 1) : 1;
    }
}
