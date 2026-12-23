using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Crime;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>AD-197h: no passo fino a viagem dura o caminho em ms (um trajeto curto leva minutos) e quem viaja está, para quem
/// percebe, testemunha ou encontra, na célula da rota em que a pose de agora o põe. De hora em hora só a ida de mais de uma hora tem
/// pose (#353); a ida de segundos da vila chega no mesmo tick.</summary>
public class FinePoseTests
{
    private const int Minute = 60_000;

    [Fact]
    public void A_short_trip_with_a_fine_delta_takes_minutes_not_an_hour()
    {
        var arm = Village(101, initialPopulation: 60);
        long? took = null;
        Npc? walker = null;
        long departed = 0;
        for (int i = 0; i < 24 * 60 && took is null; i++)
        {
            arm.Clock.Tick(arm.World, Minute);
            long now = arm.World.CurrentDate.TotalMilliseconds;
            if (walker is null)
            {
                var markets = LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(arm.World);
                walker = arm.World.Npcs.FirstOrDefault(n => n.IsAlive && n.CurrentAction == ActionType.Travel && n.ActionStartedAtMs == now
                    && BehaviorDecisionSystem.TravelArrivalMs(arm.World, n, markets) is { } end && end - now < WorldMillis.PerHour / 2);
                departed = now;
            }
            else if (walker.CurrentAction != ActionType.Travel || walker.ActionStartedAtMs != departed)
            {
                took = now - departed;
            }
        }

        Assert.NotNull(took);
        Assert.InRange(took!.Value, Minute, WorldMillis.PerHour - Minute); // chegou em minutos, dentro da hora
    }

    [Fact]
    public void A_traveller_in_the_middle_of_the_route_is_counted_on_the_path_cell_and_witnesses_there()
    {
        var arm = Village(102, initialPopulation: 60);
        Npc? traveller = null;
        LivingWorld.Domain.Geography.CellCoord pose = default;
        for (int i = 0; i < 24 * 60 * 6 && traveller is null; i++)
        {
            arm.Clock.Tick(arm.World, 10_000);
            foreach (var npc in arm.World.AliveNpcIndex.Alive)
                if (arm.World.AliveNpcIndex.PoseOf(npc) is { } cell && arm.World.AliveNpcIndex.At(cell).Count == 1)
                {
                    traveller = npc;
                    pose = cell;
                    break;
                }
        }
        Assert.NotNull(traveller);
        var index = arm.World.AliveNpcIndex;
        var offender = arm.World.Npcs.First(n => n.IsAlive && n.Id != traveller!.Id && n.CurrentAction != ActionType.Travel);
        var seenAt = (index.At(pose).Contains(traveller!), index.At(traveller!.CurrentLocation).Contains(traveller!));
        offender.MoveTo(pose, arm.World.CurrentDate.TotalHours);

        var outcome = Justice.OnCrime(arm.World, arm.Ctx, CrimeKind.Assault, offender, null, -1, pose, 1, "corpo", "teste", caught: true,
            arm.Ctx.OneShot("pose-witness"));

        Assert.Equal((true, false, 1), (seenAt.Item1, seenAt.Item2, outcome.Seers));
    }

    [Fact]
    public void By_the_hour_and_with_the_ablation_the_seconds_trips_of_the_village_have_no_travel_poses()
    {
        var off = PlayerRules.Default with { Time = TimeRules.Default with { FineDecisions = false } };
        var hourly = Village(103, initialPopulation: 60);
        var ablated = Village(103, rules: off, initialPopulation: 60);
        bool anyHourly = false, anyAblated = false;
        for (int i = 0; i < 48; i++)
        {
            hourly.Clock.Tick(hourly.World);
            anyHourly |= hourly.World.AliveNpcIndex.HasPoses;
        }
        for (int i = 0; i < 6 * 60; i++)
        {
            ablated.Clock.Tick(ablated.World, Minute);
            anyAblated |= ablated.World.AliveNpcIndex.HasPoses;
        }

        Assert.Equal((false, false), (anyHourly, anyAblated));
    }

    /// <summary>AD-197l: a pose refeita só na troca de célula é, tick a tick, a mesma da conta direta pelo tempo.</summary>
    [Fact]
    public void The_pose_refreshed_only_on_cell_change_matches_the_direct_pose_every_tick()
    {
        var arm = Village(105, initialPopulation: 60);
        for (int h = 0; h < 6; h++) arm.Clock.Tick(arm.World); // #406: a manhã da ida ao trabalho (de madrugada só andava a solidão sem destino)
        int compared = 0, differing = 0;
        for (int i = 0; i < 6 * 60 * 6; i++)
        {
            arm.Clock.Tick(arm.World, 10_000);
            long now = arm.World.CurrentDate.TotalMilliseconds;
            foreach (var npc in arm.World.AliveNpcIndex.Alive)
            {
                if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is null) continue;
                compared++;
                var indexed = arm.World.AliveNpcIndex.PoseOf(npc) ?? npc.CurrentLocation;
                if (indexed != TravelPose.CellAt(arm.World, npc, now)) differing++;
            }
        }

        Assert.Equal((true, 0), (compared > 100, differing));
    }

    /// <summary>AD-197i: quem saiu de hora em hora (sem perna) e ainda viaja quando o Δ passa ao passo fino aparece no caminho já
    /// no tick seguinte, e a perna fica gravada (o mesmo mundo ao reabrir).</summary>
    [Fact]
    public void A_traveller_who_left_by_the_hour_shows_on_the_path_on_the_first_fine_tick()
    {
        var arm = Village(104, initialPopulation: 60);
        List<Npc> travelling = [];
        for (int i = 0; i < 24 * 14 && travelling.Count == 0; i++) // #406: sem a ida sem motivo da solidão, a ida de uma hora (ou a terceira do tick) é a que fica sem perna
        {
            arm.Clock.Tick(arm.World);
            var markets = LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(arm.World);
            // #406: só quem tem para onde ir (a ida que o plano de comida desfaz, AD-186, não tem destino nem caminho)
            travelling = arm.World.AliveNpcIndex.Alive.Where(n => n.CurrentAction == ActionType.Travel && n.TravelLegTo is null
                && n.ActionStartedAtTick == arm.World.CurrentDate.TotalHours
                && BehaviorDecisionSystem.TravelDestinationFor(arm.World, n, markets) is { } to && to != n.CurrentLocation).ToList();
        }
        Assert.NotEmpty(travelling);

        arm.Clock.Tick(arm.World, 5_000); // #607: a ida leva segundos e quem chega é decidido na chegada; com um primeiro passo de 10 min a pessoa ficava "em viagem" no destino e a pose no caminho era essa espera

        var index = arm.World.AliveNpcIndex;
        Assert.Contains(travelling, n => n.CurrentAction == ActionType.Travel && n.TravelLegTo is not null
            && index.PoseOf(n) is { } cell && index.At(cell).Contains(n) && !index.At(n.CurrentLocation).Contains(n));
    }
}
