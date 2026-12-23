using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities;

/// <summary>Quem perdeu a casa (#831), <c>Daily</c>, por qualquer causa: vai morar de favor com quem a queira (<see cref="Hosting"/>); sem ninguém, levanta em algumas horas um abrigo
/// no próprio lote (galho, pano, o que sobrou), ou se recolhe num prédio de trabalho da cidade se o lote não é mais dela. Enquanto não tem
/// casa, é para lá que volta: dorme, guarda a água e come ali. Protege do frio só em parte (<c>WeatherRules.ShelterWarmthC</c>) e acaba
/// quando ela volta a morar (<see cref="Household.MoveIn"/>) ou muda de cidade.</summary>
[LivingCapability("SHELTER", Consumers = ["behavior.rest", "economy.water", "climate.exposure"])]
public sealed class ShelterSystem : ISimulationSystem
{
    public const string SystemName = "cities-shelter";

    /// <summary>Horas de uma pessoa para levantar o abrigo (um telhado de uma água, de galhos, fica pronto em meio dia).</summary>
    public const int BuildHours = 6;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        foreach (var household in world.Households)
        {
            if (household is { LostHome: true, OnItsOwn: null, IsEmpty: false, PendingRelocationCity: null } && Hosting.TryHost(world, ctx, household)) continue; // quem gosta dela a recebe
            if (!household.IsHomeless || household.IsEmpty || household.PendingRelocationCity is not null
                || ctx.CurrentTick - household.EvictedAtTick < BuildHours || !SomeoneCanBuild(world, household)) continue;
            if (PlaceFor(world, household) is { } place) household.TakeShelter(place, ctx.CurrentTick);
        }
    }

    /// <summary>Alguém da família de pé, ou, se todos são crianças ou estão de cama, um adulto da cidade que o faça por eles.</summary>
    private static bool SomeoneCanBuild(WorldState world, Household household)
    {
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { } member && CanBuild(world, member)) return true;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.City == household.City && CanBuild(world, npc)) return true;
        return false;
    }

    private static bool CanBuild(WorldState world, Npc npc) =>
        npc.IsAlive && npc.Health > AliveNpcIndex.EndangeredHealth && !SickBehavior.IsBedridden(world, npc.Id)
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Child;

    /// <summary>O próprio lote, se nenhum prédio de outro está em cima; senão o lote da obra que a família já abriu; senão o prédio de
    /// trabalho mais perto (a forja, o celeiro); nulo se a cidade não tem nenhum.</summary>
    private static CellCoord? PlaceFor(WorldState world, Household household)
    {
        var work = world.Ground?.Builds.Find(b => b.Kind == BuildKind.House && b.Household == household.Id.Value);
        if (BuildingGroundIndex.Covering(world, household.Location) is not { } standing || standing.Id.Value == work?.Building) return household.Location;
        if (work is not null) return new CellCoord(work.X, work.Y);
        CellCoord? best = null;
        long bestDistance = long.MaxValue;
        foreach (var workplace in world.Workplaces) // em ordem de id: no empate, a primeira
        {
            if (workplace.City != household.City || workplace.Building is null) continue;
            long distance = Math.Abs(workplace.Location.X - household.Location.X) + Math.Abs(workplace.Location.Y - household.Location.Y);
            if (distance >= bestDistance) continue;
            (best, bestDistance) = (workplace.Location, distance);
        }
        return best;
    }
}
