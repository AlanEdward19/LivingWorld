using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#772: a ida que acaba no posto guardado encontra o que mais pode acontecer a quem vai trabalhar: virar no caminho e pagar o trecho (#872), a carga (#1228), a prisão (#165), o dia de ficar
/// em casa (#760) e a ladeira (#700). Em todos o posto largado volta a ficar vago e o corpo segue de onde está.</summary>
[Trait("Category", "Scenario")]
public class PostMeets772Tests
{
    private const int DeltaMs = 2000;
    private static readonly ResourceType Timber = new(3);

    private static (WorldState World, WorldClock Clock) AtFive(string period, ulong seed, Action<System.Text.Json.Nodes.JsonObject>? edit = null) => AtFive(MenuWorlds.Load(period, seed, edit));

    private static (WorldState World, WorldClock Clock) AtFive((WorldState, WorldClock) made)
    {
        var (world, clock) = made;
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        clock.Run(world, 1, DeltaMs);
        return (world, clock);
    }

    private static double Cells(CellCoord a, CellCoord b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static int Holding(WorldState world, CellCoord stand) => BuildingOccupancySystem.CrowdOnGround(world, []).GetValueOrDefault(stand);

    /// <summary>Quem vai a pé para um canteiro já andou 6 células e ainda tem um minuto pela frente.</summary>
    private static Npc Walker(WorldState world, WorldClock clock, Func<Npc, bool>? also = null)
    {
        for (int t = 0; t < 6 * 1800; t++)
        {
            clock.Run(world, 1, DeltaMs);
            foreach (var npc in world.AliveNpcIndex.Travellers())
                if (npc.TravelStand is { } stand && npc.TravelLegTo == stand && npc.TravelLegEndMs - world.CurrentDate.TotalMilliseconds > 60_000
                    && Cells(npc.TravelOrigin, PlayerGround.PoseOf(world, npc)) >= 6 && world.FindWorkplace(npc.Employer!.Value) is { } at && WorkStands.IsField(at) && (also?.Invoke(npc) ?? true)) return npc;
        }

        throw new Xunit.Sdk.XunitException("ninguém a caminho de um canteiro em seis horas");
    }

    /// <summary>Anda até a ação mudar ou a ida ser outra; o corpo nunca passa de 4 células num tick.</summary>
    private static void Until(WorldState world, WorldClock clock, Npc npc, Func<bool> done, int ticks = 1800)
    {
        for (int t = 0; t < ticks && !done(); t++)
        {
            var was = PlayerGround.PoseOf(world, npc);
            clock.Run(world, 1, DeltaMs);
            Assert.True(Cells(was, PlayerGround.PoseOf(world, npc)) <= 4, $"{npc.Id} {npc.CurrentAction}/{npc.TravelPurpose}: {was} → {PlayerGround.PoseOf(world, npc)}, {world.CurrentDate}");
        }

        Assert.True(done(), $"{npc.Id} {npc.CurrentAction}/{npc.TravelPurpose} a caminho de {npc.TravelLegTo}, {world.CurrentDate}");
    }

    /// <summary>#872: o pisoteio do chão registra as duas pernas: de casa até onde o corpo estava na volta dos prédios, e dali ao lugar novo.</summary>
    [Fact]
    public void Who_turns_on_the_way_to_the_post_pays_the_road_so_far_and_gives_the_post_back()
    {
        var (world, clock) = AtFive("cidade-media", 4242);
        var npc = Walker(world, clock);
        var (home, stand) = (npc.TravelOrigin, npc.TravelStand!.Value);
        Assert.Equal(1, Holding(world, stand));
        var other = world.Workplaces.Where(w => w.Id != npc.Employer && w.Building is not null && w.Location != npc.TravelLegTo && w.Location != npc.CurrentLocation)
            .OrderByDescending(w => Cells(npc.CurrentLocation, w.Location)).ThenBy(w => w.Id.Value).First();
        npc.Hire(other.Id);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + DeltaMs);
        world.Ground!.DrainTrips();

        Until(world, clock, npc, () => npc.TravelLegTo != stand, 3);
        var turned = npc.TravelOrigin;
        Assert.Equal((ActionType.Travel, StandReservation.EndOf(world, npc, other.Location)), (npc.CurrentAction!.Value, npc.TravelLegTo!.Value));
        Assert.NotEqual(home, turned);
        Assert.Contains(Trips(world), t => t == (home, turned));
        Assert.Equal(0, Holding(world, stand));

        Until(world, clock, npc, () => npc.CurrentAction != ActionType.Travel);
        Assert.Equal(other.Location, npc.CurrentLocation);
        Assert.Contains(Trips(world), t => t == (turned, other.Location));
    }

    private static List<(CellCoord From, CellCoord To)> Trips(WorldState world) =>
        world.Ground!.DrainTrips().Select(t => (world.Map.Cells[t.From].Coord, world.Map.Cells[t.To].Coord)).ToList();

    /// <summary>#1228: a carga pousada em casa sai com quem vai trabalhar, a ida até o canteiro é mais lenta com ela e acaba no posto; quem vira para outra coisa no caminho segue com ela nas mãos.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_load_left_at_home_goes_along_to_the_post(bool turns)
    {
        var (world, clock) = AtFive("cidade-media", 4242, root =>
        {
            var invention = root["Invention"] as System.Text.Json.Nodes.JsonObject ?? [];
            root["Invention"] = invention;
            invention["Cargo"] = new System.Text.Json.Nodes.JsonObject();
        });
        var loaded = new HashSet<long>();
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (npc.Employer is not { } id || world.FindWorkplace(id) is not { } at || !WorkStands.IsField(at) || Hands.Busy(world, npc) || npc.CurrentAction == ActionType.Travel
                || !Hands.PickUp(world, npc, Timber, 3, 3, Hands.Work).IsSuccess) continue;
            npc.SetTravelPurpose(ActionType.Buy);
            Hands.AtTheDoor(world, npc); // a deixa pousada
            npc.SetTravelPurpose(null);
            Assert.True(Hands.LeftAtHome(world, npc, Timber.Id));
            loaded.Add(npc.Id.Value);
        }

        Assert.True(loaded.Count >= 5, $"{loaded.Count} lavradores");
        var walker = Walker(world, clock, n => loaded.Contains(n.Id.Value));
        var stand = walker.TravelStand!.Value;
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, walker));
        Assert.True(Mobility.LoadFactor(world, walker) > 1);
        Assert.Equal(PowerMobility.TripMs(world, walker, walker.TravelOrigin, stand), walker.TravelLegEndMs - walker.ActionStartedAtMs);
        var from = walker.TravelOrigin;
        long heavy = PowerMobility.TripMs(world, walker, from, stand);
        if (turns)
        {
            walker.SetSleep(1, world.CurrentDate.TotalHours);
            world.ReplaceNpcWakeAtMs(walker.Id.Value, world.CurrentDate.TotalMilliseconds + DeltaMs);
            Until(world, clock, walker, () => walker.TravelLegTo != stand, 3);
            Assert.Null(walker.TravelStand);
            Assert.Equal(world.AliveNpcIndex.Travellers().Count(n => n.TravelStand == stand && n.ActionStartedAtMs >= walker.ActionStartedAtMs), Holding(world, stand)); // só o segura quem saiu para ele depois de ele o devolver
            Assert.Equal((Timber.Id, 3L), Hands.Of(world, walker));
            return;
        }

        Until(world, clock, walker, () => walker.CurrentAction != ActionType.Travel);
        Assert.Equal(stand, PlayerGround.PoseOf(world, walker));
        Assert.Null(walker.TravelStand);
        double factor = Mobility.LoadFactor(world, walker);
        Hands.Take(world, walker);
        Assert.InRange(heavy / (double)Mobility.TravelMs(world, walker, from, stand, BodyMechanic.MovementCostMultiplier(world, walker)), factor * 0.9, 100);
    }

    /// <summary>#165: quem é preso a caminho do canteiro fica na cela, e o posto volta a ficar vago; solto, volta a andar dali.</summary>
    [Fact]
    public void Who_is_arrested_on_the_way_stays_in_the_cell_and_the_post_is_free()
    {
        var (world, clock) = AtFive("cidade-media", 4242);
        var rules = world.CrimeRules ?? CrimeRules.Default;
        if (rules.Court is null) world.UseCrime(rules with { Court = new CourtRules() }, world.Crime);
        var npc = Walker(world, clock);
        var stand = npc.TravelStand!.Value;
        Assert.True(CourtCustody.Arrest(world, Ctx(world), npc, 1, "furto", "guarda"));
        var held = world.Crime!.Court!.CustodyOf(npc.Id.Value)!;
        var cell = new CellCoord(held.X, held.Y);
        Assert.Null(npc.TravelStand);
        Assert.Equal(0, Holding(world, stand));
        Until(world, clock, npc, () => world.CurrentDate.TotalHours >= held.StartTick + 2, 4000);
        Assert.Equal((cell, ActionType.Sleep), (PlayerGround.PoseOf(world, npc), npc.CurrentAction!.Value));

        CourtCustody.Release(world, Ctx(world), held, "cumpriu");
        world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + DeltaMs);
        Until(world, clock, npc, () => npc.CurrentAction != ActionType.Idle || PlayerGround.PoseOf(world, npc) != cell);
    }

    /// <summary>#760: quem deixa de poder trabalhar no meio da ida (o corpo que já não dá) larga o posto e volta dali; não aparece no canteiro nem em casa.</summary>
    [Fact]
    public void Who_must_stay_at_home_turns_back_and_the_post_is_free()
    {
        var (world, clock) = AtFive("cidade-media", 4242);
        Assert.NotNull(LivingWorld.Simulation.Population.Family.HouseholdCare.Rules(world));
        var npc = Walker(world, clock);
        var stand = npc.TravelStand!.Value;
        world.HouseholdCareBook.EnsureElder(npc.Id.Value, world.CurrentDate.TotalHours).Dependent = true;
        world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + DeltaMs);
        Until(world, clock, npc, () => npc.TravelLegTo != stand, 3);
        Assert.Null(npc.TravelStand);
        Assert.Equal(0, Holding(world, stand));
        var home = world.FindHousehold(npc.Household!.Value)!.Location;
        Until(world, clock, npc, () => npc.CurrentLocation == home);
        Assert.NotEqual(ActionType.Work, npc.CurrentAction);
    }

    /// <summary>#700: na vila de serra a ida até o posto conta a ladeira, a pose não entra no chão da mina, e ninguém salta na chegada.</summary>
    [Fact]
    public void On_the_hillside_the_walk_to_the_post_counts_the_slope_and_nobody_jumps()
    {
        var (world, clock) = AtFive(LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(LivingWorld.Api.Periods.DefaultPeriodSeeder.DataPayloadFor("vale-da-serra")!).Value);
        Assert.NotNull(world.Map.Geology);
        var mine = world.Workplaces.Single(w => w.LocationType.Id == 3);
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Employer is not null && n.CurrentAction != ActionType.Travel).OrderBy(n => n.Id.Value).Take(8).ToList())
        {
            mine.Hire(npc.Id); // a lavoura fica no plano da vila; a mina, na encosta
            npc.Hire(mine.Id);
        }

        var last = new Dictionary<long, (CellCoord Pose, CellCoord Stand)>();
        var seen = new HashSet<(long, long)>();
        int arrived = 0, slopes = 0;
        long climbing = 0, descending = 0;
        for (int t = 0; t < 8 * 1800; t++)
        {
            clock.Run(world, 1, DeltaMs);
            foreach (var (id, was) in last.ToList())
            {
                var npc = world.FindNpc(new NpcId(id))!;
                var pose = PlayerGround.PoseOf(world, npc);
                Assert.True(Cells(was.Pose, pose) <= 4, $"{id} {npc.CurrentAction}: {was.Pose} → {pose}, {world.CurrentDate}");
                if (npc.CurrentAction == ActionType.Work && pose == was.Stand) arrived++;
            }

            last.Clear();
            foreach (var npc in world.AliveNpcIndex.Travellers())
            {
                if (npc.TravelStand is not { } stand || npc.TravelLegTo != stand) continue;
                var pose = PlayerGround.PoseOf(world, npc);
                Assert.False(world.Mines?.Keeps(pose) == true && pose != stand && pose != npc.TravelOrigin, $"{npc.Id} no chão da mina em {pose}");
                last[npc.Id.Value] = (pose, stand);
                if (!seen.Add((npc.Id.Value, npc.ActionStartedAtMs))) continue;
                double body = BodyMechanic.MovementCostMultiplier(world, npc);
                long taken = npc.TravelLegEndMs - npc.ActionStartedAtMs, there = Mobility.TravelMs(world, npc, npc.TravelOrigin, stand, body);
                Assert.True(taken >= there, $"{npc.Id}: {taken} ms, a rota {there} ms"); // a rota, com a ladeira dela, e a volta nos prédios
                double up = world.Map.Geology!.HeightM(stand) - world.Map.Geology.HeightM(npc.TravelOrigin);
                if (Math.Abs(up) < 0.5) continue;
                slopes++;
                // a ladeira em chão seco: a lama e a neve são as do lugar de onde se sai, e o vale atolado escondia a subida
                long go = Mobility.TravelMs(world, npc, npc.TravelOrigin, stand, body, sheltered: true), back = Mobility.TravelMs(world, npc, stand, npc.TravelOrigin, body, sheltered: true);
                climbing += up > 0 ? go : back;
                descending += up > 0 ? back : go;
            }
        }

        Assert.True(arrived >= 20 && slopes >= 3, $"{arrived} chegadas ao posto, {slopes} idas com meio metro ou mais de desnível, {seen.Count} idas");
        Assert.True(climbing > descending * 1.03, $"subindo {climbing} ms, descendo {descending} ms no mesmo caminho");
    }
}
