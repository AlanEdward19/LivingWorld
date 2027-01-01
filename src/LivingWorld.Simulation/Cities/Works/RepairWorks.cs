using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>ADR-0073: o prédio danificado abre uma obra de reparo no mesmo lote, pela mesma regra das outras obras (material, turma,
/// ajuda, tempo). O prédio segue de pé, e em uso até o limite do cenário (#754, <see cref="UnsafeBuildings"/>). As horas e o material são a parte destruída do que a casa inteira leva; quem é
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
            if (world.FindNpc(new NpcId(owner)) is { ControllerId: not null } conducted) // #923, #1065: gastar no conserto é de quem conduz; outro adulto da casa pode encomendar
            {
                if (OtherOf(world, building, conducted) is not { } other)
                {
                    LivingWorld.Simulation.Players.LifeOfferActs.AskRepair(world, conducted, building, CostOf(world, building.DamagePm));
                    if (Stranded(world, building, conducted)) Open(world, ctx, city, building, BuildWork.CityPays, BuildWork.CityPays);
                    else if (Refused(world, building, conducted)) LivingWorld.Simulation.Fire.FireHomes.Release(world, ctx, building, conducted);
                    continue;
                }
                owner = other.Id.Value;
            }
            Open(world, ctx, city, building, household, owner);
        }
    }

    /// <summary>#754: a casa está interditada, quem a conserta recusou (ou deixou vencer a proposta) e há com ele quem não pode encomendar: a cidade conserta, para não esperarem sem prazo.</summary>
    private static bool Stranded(WorldState world, Building building, Npc conducted) =>
        Refused(world, building, conducted) && LivingWorld.Simulation.Fire.FireHomes.Awaits(world, building, conducted.Household) && world.FindHousehold(conducted.Household!.Value) is { } home
        && home.Members.Any(id => id != conducted.Id && world.FindNpc(id) is { IsAlive: true });

    /// <summary>A casa está interditada e quem a conserta disse não, ou deixou vencer a proposta.</summary>
    private static bool Refused(WorldState world, Building building, Npc conducted) =>
        UnsafeBuildings.Closed(world, building.Id.Value) && LivingWorld.Simulation.Players.LifeOffers.Declined(world, conducted, LivingWorld.Simulation.Players.LifeOfferActs.Repair, subject: building.Id.Value);

    private static Npc? OtherOf(WorldState world, Building building, Npc conducted) =>
        conducted.Household is { } h && world.FindHousehold(h) is { } home
            && (home.Dwelling == building.Id || UnsafeBuildings.Closed(world, building.Id.Value) && LivingWorld.Simulation.Fire.FireHomes.Awaits(world, building, h))
            ? home.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && n.ControllerId is null
                && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder).OrderBy(n => n.Id.Value).FirstOrDefault()
            : null;

    /// <summary>#1065: o conserto que <paramref name="orderer"/> mandou fazer no prédio dele; o motivo, se não cabe.</summary>
    internal static string? Order(WorldState world, TickContext ctx, Npc orderer, long buildingId)
    {
        if (!world.StreetsOn || world.FindBuilding(new BuildingId(buildingId)) is not { DamagePm: > 0, UnderWork: null, Position: not null } building
            || world.FindActiveCity(building.City) is not { } city) return "não há o que consertar";
        if (world.Ground!.Builds.Exists(w => w.Building == buildingId)) return "a casa já está em obra";
        var (household, owner) = OwnerOf(world, building);
        if (owner != orderer.Id.Value && orderer.Household?.Value != household) return "a casa não é sua";
        return Open(world, ctx, city, building, household, orderer.Id.Value) ? null : "ninguém da casa pode encomendar a obra";
    }

    private static bool Open(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.City city, Building building, long household, long owner)
    {
        int pm = building.DamagePm;
        long hours = HoursOf(world, pm);
        var work = new BuildWork
        {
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
        };
        if (BuildWorks.OwnerGone(world, work) && UnsafeBuildings.Closed(world, work.Building)) work.Household = work.Owner = BuildWork.CityPays; // #754: fechada e só de crianças: elas não esperam crescer para voltar, a cidade paga
        if (BuildWorks.OwnerGone(world, work)) return false; // casa só de crianças: espera alguém que possa encomendar, sem abrir e desfazer todo dia
        work.Id = world.Ground!.NextWorkId++;
        BuildWorks.Register(world, ctx, work, $"{work.Household}|{hours}|0|0");
        return true;
    }

    /// <summary>O dano que esta obra cobriu está reposto.</summary>
    public static void Finish(WorldState world, TickContext ctx, Building building, BuildWork work)
    {
        building.Mend(work.RepairPm);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Buildings));
        UnsafeBuildings.Repaired(world, ctx, building); // #754: quem saiu volta
    }

    /// <summary>As horas de obra que este dano pede.</summary>
    private static long HoursOf(WorldState world, int damagePm)
    {
        var rules = world.StreetRules;
        long whole = rules.HouseHours + (rules.MaterialOnSite ? 0 : rules.HouseGatherHours);
        return Math.Max(1, (whole * damagePm + 999) / 1000);
    }

    /// <summary>Quanto custa repor este dano na diária de hoje: o que vale o prejuízo (ADR-0073).</summary>
    internal static long CostOf(WorldState world, int damagePm)
    {
        int day = Math.Max(1, world.StreetRules.CrewHoursPerDay);
        return Math.Max(1, (HoursOf(world, damagePm) * Streets.PavingDecision.DayWage(world) + day - 1) / day);
    }

    /// <summary>A casa e a pessoa donas: a família moradora mais antiga (ou a que espera voltar); senão o dono da oficina; senão a cidade.</summary>
    internal static (long Household, long Owner) OwnerOf(WorldState world, Building building)
    {
        foreach (var household in world.Households)
            if (household.Dwelling == building.Id && !household.IsEmpty) return (household.Id.Value, household.Head.Value);
        if (UnsafeBuildings.Closed(world, building.Id.Value) && LivingWorld.Simulation.Fire.FireHomes.AwaitingOf(world, building) is { } away) // #754: a interdição a tirou de lá
            return LivingWorld.Simulation.Fire.FireHomes.Payer(world, away, building);
        foreach (var shop in world.Workplaces)
            if (shop.Building == building.Id && !shop.Closed && shop.Owner is { } id && world.FindNpc(id) is { IsAlive: true, Household: { } home })
                return (home.Value, id.Value);
        return (BuildWork.CityPays, BuildWork.CityPays);
    }
}
