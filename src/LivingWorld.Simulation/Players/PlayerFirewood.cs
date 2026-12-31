using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;

namespace LivingWorld.Simulation.Players;

/// <summary>#1338: o corpo conduzido cata a lenha que aquece a casa (a de <see cref="Domain.Hearth.HearthRules.FuelResourceId"/>, que não é a madeira da obra), pela
/// regra dos vizinhos (<see cref="HearthSystem"/>): sai da mesma mata comum da cidade, no mesmo ritmo por dia de trabalho, com a mesma fome, e não com temporal nem neve
/// funda. Vai nas mãos; guardada na despensa de casa, o fogo da noite a queima como a de qualquer família.</summary>
internal static class PlayerFirewood
{
    public const string Kind = "woods", Verb = "gather_fuel";

    /// <summary>Quanto se cata num dia de trabalho e o tempo de cada unidade; nulo se não dá agora (mundo sem a regra, mata vazia, mãos cheias, fome, mau tempo).</summary>
    internal static (long Units, long PerUnitMs)? Session(WorldState world, Npc npc, long? wanted)
    {
        if (world.HearthRules is not { GatherUnitsPerDay: > 0 } rules || world.Hearth is not { } ledger || npc.HungerAt(world.CurrentDate.TotalHours) <= rules.GatherHunger
            || !HearthSystem.WoodsOpen(world, npc.CurrentLocation)) return null;
        long standing = (ledger.City(npc.City.Value)?.StandingMilli ?? 0) / 1000;
        long units = Math.Min(Math.Min(standing, PlayerTasks.Room(world, npc, new ResourceType(rules.FuelResourceId))), Math.Min(rules.GatherUnitsPerDay, wanted ?? long.MaxValue));
        return units <= 0 ? null : (units, Math.Max(1, Math.Max(1, world.StreetRules.CrewHoursPerDay) * WorldMillis.PerHour / rules.GatherUnitsPerDay));
    }

    internal static long Take(WorldState world, Npc npc) =>
        world.HearthRules is { } rules && world.Hearth is { } ledger ? Moved(world, HearthSetup.TakeFromWoods(world, rules, ledger, npc.City, 1)) : 0;

    internal static void Give(WorldState world, Npc npc)
    {
        if (world.Hearth?.City(npc.City.Value) is not { } woods) return;
        woods.StandingMilli += 1000;
        Moved(world, 1);
    }

    /// <summary>A fome a mais do dia de mata, na parte desta unidade.</summary>
    internal static void Tire(WorldState world, Npc npc)
    {
        var rules = world.HearthRules!;
        long now = world.CurrentDate.TotalHours;
        npc.SetHunger((int)Math.Max(0, npc.HungerAt(now) - rules.GatherHunger / rules.GatherUnitsPerDay), now);
    }

    private static long Moved(WorldState world, long units)
    {
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Hearth));
        return units;
    }
}
