using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities;

/// <summary>Quem perdeu a casa (#831), <c>Daily</c>, por qualquer causa: vai morar de favor com quem a queira (<see cref="TakingIn"/>); sem ninguém, levanta em algumas horas um abrigo
/// no próprio lote (galho, pano, o que sobrou), ou se recolhe num prédio de trabalho da cidade, se o lote não é mais dela e o dono deixa. Enquanto não tem
/// casa, é para lá que volta: dorme, guarda a água e come ali. Protege do frio só em parte (<see cref="Domain.Cities.ShelterRules.WarmthC"/>) e acaba
/// quando ela volta a morar (<see cref="Household.MoveIn"/>) ou muda de cidade. Sem lugar, ou sem quem o levante, ela fica na rua. O jogador decide o seu
/// (<see cref="LifeRequests"/>).</summary>
[LivingCapability("SHELTER", Consumers = ["behavior.rest", "economy.water", "climate.exposure"])]
public sealed class ShelterSystem : ISimulationSystem
{
    public const string SystemName = "cities-shelter";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        // #1426: quem ficou sem moradia por outro caminho (o casal que não achou onde morar, o mundo salvo antes desta regra) perdeu a casa como quem foi despejado. Já estava assim antes de
        // hoje: o tempo de levantar o abrigo conta como passado, senão a geada desta noite vinha antes de ele poder existir
        if (Groceries.NeedsDwelling(world))
            foreach (var household in world.Households)
                if (household is { Dwelling: null, LostHome: false, IsEmpty: false, PendingRelocationCity: null }) household.Evict(Math.Max(0, ctx.CurrentTick - world.StreetRules.ShelterOf.BuildHours));
        if (!world.StreetRules.ShelterOf.Enabled) return;
        foreach (var household in world.Households)
        {
            if (!household.LostHome || household.IsEmpty || household.PendingRelocationCity is not null) continue;
            if (world.Ground is not null && TakingIn.TryHost(world, ctx, household)) continue; // quem gosta dela a recebe
            if (!LifeOfferActs.Waiting(world, household)) Raise(world, ctx, household);
        }
    }

    /// <summary>Levanta o abrigo da família; o motivo, se não dá.</summary>
    internal static string? Raise(WorldState world, TickContext ctx, Household household)
    {
        if (!household.IsHomeless) return "a família já tem onde dormir";
        long left = world.StreetRules.ShelterOf.BuildHours - (ctx.CurrentTick - (household.EvictedAtTick ?? ctx.CurrentTick));
        if (left > 0) return $"o abrigo ainda não está pronto: {(left == 1 ? "falta 1 hora" : $"faltam {left} horas")} de trabalho";
        var plea = new TakingIn.Plea(world, household);
        if (!SomeoneBuilds(world, household, plea)) return "ninguém da família tem força para levantar o abrigo, e ninguém de fora se ofereceu";
        if (PlaceFor(world, household, plea) is not { } place) return "não há lugar para o abrigo";
        household.TakeShelter(place, ctx.CurrentTick);
        return null;
    }

    /// <summary>Alguém da família de pé, ou, se todos são crianças ou estão de cama, um adulto da cidade que queira fazê-lo por eles.</summary>
    private static bool SomeoneBuilds(WorldState world, Household household, TakingIn.Plea plea)
    {
        foreach (var member in plea.Members)
            if (CanBuild(world, member)) return true;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.City == household.City && npc.ControllerId is null && CanBuild(world, npc) && plea.Wants(world, npc) is not null) return true;
        return false;
    }

    private static bool CanBuild(WorldState world, Npc npc) =>
        npc.IsAlive && npc.Health > AliveNpcIndex.EndangeredHealth && !SickBehavior.IsBedridden(world, npc.Id) && !world.IsHeld(npc.Id)
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Child;

    internal static CellCoord? PlaceFor(WorldState world, Household household) => PlaceFor(world, household, new TakingIn.Plea(world, household));

    /// <summary>O próprio lote, se nenhum prédio de outro está em cima; senão o lote da obra que a família já abriu; senão o prédio de
    /// trabalho mais perto (a forja, o celeiro) cujo dono os quer ali, ou que não tem dono; nulo se não há nenhum.</summary>
    private static CellCoord? PlaceFor(WorldState world, Household household, TakingIn.Plea plea)
    {
        var work = world.Ground?.Builds.Find(b => b.Kind == BuildKind.House && b.Household == household.Id.Value);
        if (BuildingGroundIndex.Covering(world, household.Location) is not { } standing || standing.Id.Value == work?.Building) return household.Location;
        if (work is not null) return new CellCoord(work.X, work.Y);
        CellCoord? best = null;
        long bestDistance = long.MaxValue;
        foreach (var workplace in world.Workplaces) // em ordem de id: no empate, a primeira
        {
            if (workplace.City != household.City || workplace.Building is not { } building || Fires.Uninhabitable(world, building.Value)) continue;
            long distance = Math.Abs(workplace.Location.X - household.Location.X) + Math.Abs(workplace.Location.Y - household.Location.Y);
            if (distance >= bestDistance) continue;
            if (workplace.Owner is { } id && world.FindNpc(id) is { IsAlive: true } owner && owner.Household != household.Id && (owner.ControllerId is not null || plea.Wants(world, owner) is null)) continue;
            (best, bestDistance) = (workplace.Location, distance);
        }
        return best;
    }
}
