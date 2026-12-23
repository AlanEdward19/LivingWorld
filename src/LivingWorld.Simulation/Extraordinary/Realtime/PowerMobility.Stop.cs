using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

// ADR-0073: o que interrompe quem está no ar. A viagem voando não tem PowerAir (a altura é conta do plano): parar no meio dela é cair dali.
public static partial class PowerMobility
{
    private const double FallMps = 5; // descida de quem ficou sem o poder que o segurava

    /// <summary>Quem viajava voando para onde está: fica no ar, na altura em que ia, e desce; por cima de um prédio, em arco até a rua. Falso, sem mudar
    /// nada = não ia pelo ar (a pé, ou no trecho de chão da viagem). Chamado antes de quem põe o corpo na célula da pose.</summary>
    internal static bool StopFlight(WorldState world, TickContext? ctx, Npc npc)
    {
        if (!world.Extraordinary.Enabled || !world.FineTime || npc.CurrentAction != ActionType.Travel || AirOf(world, npc) is not null) return false;
        double height = CruiseM(world, npc);
        if (Cm(height) <= 0) return false;
        ctx ??= new TickContext(world, world.Rng, world.Scheduler);
        var here = PlayerGround.PoseOf(world, npc);
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        var carrier = world.CarrierOf(npc.Id)!;
        string power = carrier.PowerIds[0];
        double climb = 0;
        foreach (var descriptor in PowerEffects.Powers(world, carrier))
            foreach (string effect in descriptor.Effects)
                if (AscendMechanic.Ascend.TryParse(effect, out var ascend) && ascend.ClimbMps > climb) (power, climb) = (descriptor.Id, ascend.ClimbMps);
        LetGo(world, ctx, npc, here, null, power, height, climb);
        return true;
    }

    /// <summary>O corpo solto nesta célula e altura, sem nada que o segure.</summary>
    private static void LetGo(WorldState world, TickContext ctx, Npc npc, CellCoord cell, (long X, long Y)? exact, string powerId, double heightM, double climbMps)
    {
        Place(world, ctx, npc, cell, exact);
        long now = world.CurrentDate.TotalMilliseconds;
        int cm = Math.Max(1, Cm(heightM));
        var carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with
        {
            Runtime = PowerEnergy.Settled(world, carrier) with { Air = new PowerAir(powerId, PowerAir.Flight, now, now, cm, cm) { ClimbMps = climbMps > 0 ? climbMps : FallMps } },
        });
        ForceDown(world, ctx, npc);
    }

    /// <summary>Põe já no chão seguro mais perto quem está no ar ou num telhado.</summary>
    internal static void Land(WorldState world, TickContext ctx, Npc npc)
    {
        if (AirOf(world, npc) is null) return;
        var (x, y) = PlayerCombat.Where(world, npc);
        var here = new CellCoord((int)Math.Floor(x), (int)Math.Floor(y));
        var spot = new LandingGround(world, here).Spot;
        var carrier = world.CarrierOf(npc.Id)!;
        PowerEnergy.Commit(world, npc, carrier with { Runtime = PowerEnergy.Settled(world, carrier) with { Air = null } });
        Place(world, ctx, npc, spot, spot == here ? ((long)Math.Round(x * FinePose.PerCell), (long)Math.Round(y * FinePose.PerCell)) : null);
    }

    /// <summary>#984: quem vai sair deste universo desce antes, até a rua: do telhado, da parede, do ar ou do meio de uma viagem voando.</summary>
    internal static void StepDown(WorldState world, TickContext ctx, Npc npc)
    {
        StopFlight(world, ctx, npc);
        Land(world, ctx, npc);
    }

    /// <summary>#984: o corpo que ficou aqui (<paramref name="left"/>) estava na rua? O que cobre a célula dele pode ter sido erguido depois que ele saiu.
    /// Num mundo salvo antes de <see cref="StepDown"/> ele ainda está por cima da casa. <paramref name="inAddedRoom"/>: ao sair, <see cref="InAddedRoom"/>.</summary>
    internal static bool LeftOutdoors(WorldState world, Npc left, bool inAddedRoom)
    {
        if (world.CarrierOf(left.Id)?.Runtime?.Air is not null || BuildingGroundIndex.Covering(world, left.CurrentLocation) is not { Position: { } at } building) return true;
        if (left.AwaySinceMs is { } since && building.CompletedAtTick > WorldMillis.ToHourFloor(since)) return true;
        // a célula é do que o morador acrescentou à casa, e ele não estava dentro dela
        return !inAddedRoom && left.Interior is null && !BuildingLayoutCache.BaseOf(building).CoversGround(new CellCoord(left.CurrentLocation.X - at.X, left.CurrentLocation.Y - at.Y));
    }

    /// <summary>#984: está dentro de um prédio, num cômodo que o morador acrescentou à planta dele?</summary>
    internal static bool InAddedRoom(WorldState world, Npc npc)
    {
        var here = PlayerGround.PoseOf(world, npc);
        return BuildingGroundIndex.Covering(world, here) is { Position: { } at } building && PlayerGround.InsideBuilding(world, npc) == building.Id.Value
            && !BuildingLayoutCache.BaseOf(building).CoversGround(new CellCoord(here.X - at.X, here.Y - at.Y));
    }

    /// <summary>#984: de volta à rua que deixou; se algo se ergueu ali ou a cercou, ou se é água, ao chão seguro mais perto.</summary>
    internal static void ToTheStreet(WorldState world, TickContext ctx, Npc npc)
    {
        var spot = new LandingGround(world, npc.CurrentLocation).Spot;
        if (spot != npc.CurrentLocation) Place(world, ctx, npc, spot, null);
    }

    /// <summary>Está no ar, por salto, teia ou voo, ou no trecho alto de uma viagem voando.</summary>
    internal static bool Aloft(WorldState world, Npc npc) => AirOf(world, npc) is not null || HeightM(world, npc) > 0;

    /// <summary>O instante do pouso de quem salta, se balança ou desce; 0 = no chão ou voando por vontade. O NPC que subiu numa parede fica lá em cima até a
    /// hora virar (<see cref="CheckHold"/>).</summary>
    internal static long DownAtMs(WorldState world, Npc npc) => AirOf(world, npc) is not { } air ? 0
        : air.ToCm == 0 || Arcs(air) ? air.EndMs
        : air.Kind == PowerAir.Climb && npc.ControllerId is null ? WorldMillis.FromHours(world.CurrentDate.TotalHours + 1) : 0;

    /// <summary>O caminho do corpo no ar ainda está livre? Se algo se ergueu nele, ou onde ele pousaria, cai de onde está.</summary>
    internal static void Unstick(WorldState world, TickContext ctx, Npc npc)
    {
        if (AirOf(world, npc) is not { } air) return;
        if (air.Kind == PowerAir.Climb)
        {
            HoldClimb(world, ctx, npc, air, hourly: false);
            return;
        }
        long now = world.CurrentDate.TotalMilliseconds;
        var (x, y) = PlayerCombat.Where(world, npc);
        double height = HeightM(air, now);
        bool blocked;
        if (air.Kind == PowerAir.Flight) blocked = Stuck(x, y, Math.Min(height, air.ToCm / 100.0));
        else
        {
            const int Steps = 64;
            double toX = air.ToX / (double)FinePose.PerCell, toY = air.ToY / (double)FinePose.PerCell, from = Fraction(air, now);
            blocked = air.ToCm == 0 && Stuck(toX, toY, 0);
            for (int i = 0; !blocked && i < Steps; i++)
            {
                double t = from + (1 - from) * i / Steps;
                blocked = Stuck((air.FromX + (air.ToX - air.FromX) * t) / FinePose.PerCell, (air.FromY + (air.ToY - air.FromY) * t) / FinePose.PerCell,
                    ArcM(air.FromCm, air.ToCm, air.ApexCm, t) / 100);
            }
        }
        if (!blocked) return;
        LetGo(world, ctx, npc, new CellCoord((int)Math.Floor(x), (int)Math.Floor(y)),
            ((long)Math.Round(x * FinePose.PerCell), (long)Math.Round(y * FinePose.PerCell)), air.PowerId, height, air.ClimbMps);

        bool Stuck(double atX, double atY, double heightM) => TopM(world, new CellCoord((int)Math.Floor(atX), (int)Math.Floor(atY))) is > 0 and var top && top >= heightM;
    }
}
