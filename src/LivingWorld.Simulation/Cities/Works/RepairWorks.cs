using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>ADR-0073: o prédio danificado abre uma obra de reparo no mesmo lote, pela mesma regra das outras obras (material, turma,
/// ajuda, tempo). O prédio segue de pé e em uso. As horas e o material são a parte destruída do que a casa inteira leva; quem é
/// dono paga: os moradores, o dono da oficina ou, no que não tem dono, o tesouro da cidade.</summary>
internal static class RepairWorks
{
    /// <summary>Uma obra por prédio danificado; o dano que vier depois abre outra quando esta acabar.</summary>
    public static void Start(WorldState world, TickContext ctx)
    {
        foreach (var building in world.Buildings.Where(b => b.DamagePm > 0 && b.UnderWork is null && b.Position is not null).OrderBy(b => b.Id.Value).ToList())
        {
            if (world.Ground!.Builds.Exists(w => w.Building == building.Id.Value) || world.FindActiveCity(building.City) is not { } city) continue;
            var (household, owner) = OwnerOf(world, building);
            var rules = world.StreetRules;
            int pm = building.DamagePm;
            long whole = rules.HouseHours + (rules.MaterialOnSite ? 0 : rules.HouseGatherHours);
            long hours = Math.Max(1, (whole * pm + 999) / 1000);
            BuildWorks.Register(world, ctx, new BuildWork
            {
                Id = world.Ground.NextWorkId++,
                City = city.Id.Value,
                Kind = BuildKind.Repair,
                Building = building.Id.Value,
                X = building.Position!.Value.X,
                Y = building.Position.Value.Y,
                Household = household,
                Owner = owner,
                HoursTotal = hours,
                HoursLeft = hours,
                RepairPm = pm,
                StartTick = ctx.CurrentTick,
                LastProgressTick = ctx.CurrentTick,
            }, $"{household}|{hours}|0|0");
        }
    }

    /// <summary>O dano que esta obra cobriu está reposto.</summary>
    public static void Finish(WorldState world, Building building, BuildWork work)
    {
        building.Mend(work.RepairPm);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Buildings));
    }

    /// <summary>A casa e a pessoa donas: a família moradora mais antiga; senão o dono da oficina; senão a cidade.</summary>
    private static (long Household, long Owner) OwnerOf(WorldState world, Building building)
    {
        foreach (var household in world.Households)
            if (household.Dwelling == building.Id && !household.IsEmpty) return (household.Id.Value, household.Head.Value);
        foreach (var shop in world.Workplaces)
            if (shop.Building == building.Id && !shop.Closed && shop.Owner is { } id && world.FindNpc(id) is { IsAlive: true, Household: { } home })
                return (home.Value, id.Value);
        return (BuildWork.CityPays, BuildWork.CityPays);
    }
}
