using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#614: no passo fino (Δ 2 s, o do observador a 60×) quem sai do posto no campo parte de onde está, e quem muda de destino no caminho vira ali: o motor, a pose e a rota que o cliente
/// desenha saem do mesmo lugar, e a chegada desenhada é a do motor.</summary>
[Trait("Category", "Scenario")]
public class LeaveFromPost614Tests
{
    /// <summary>Na versão de antes a rota começava na célula do lugar de trabalho, a 20–22 células do posto na média (até 44): o boneco andava esse trecho depois da saída do motor e chegava até ~50 s atrasado.
    /// Quem mudou de destino no caminho saltava até 50 células.</summary>
    [Theory]
    [InlineData("grande-metropole", 4242, 14, 150)]
    [InlineData("cidade-media", 7, 24, 60)]
    [InlineData("cidade-media", 4242, 24, 60)]
    public void Who_leaves_a_field_post_starts_the_trip_where_the_body_is_and_is_drawn_arriving_on_time(string period, int seed, int hours, int atLeast)
    {
        const int delta = 2000;
        var (world, clock) = MenuWorlds.Load(period, (ulong)seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        var last = new Dictionary<long, (CellCoord Pose, bool Field)>();
        int leftField = 0, jumps = 0;
        double worstLateSeconds = 0, worstPace = 0, worstJump = 0;
        for (int t = 0; t < hours * 3600 * 1000L / delta; t++)
        {
            clock.Run(world, 1, delta);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var pose = PlayerGround.PoseOf(world, npc);
                if (npc.CurrentAction == ActionType.Travel && last.TryGetValue(npc.Id.Value, out var was))
                {
                    double moved = Cells(was.Pose, pose);
                    worstJump = Math.Max(worstJump, moved);
                    if (moved > 4) jumps++; // 6 m em 2 s: ninguém anda a 3 m/s
                    if (was.Field && npc.TravelLegTo is not null)
                    {
                        leftField++;
                        var drawn = LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, npc.City!.Value.ToString())).Npcs.Single(n => n.Id == npc.Id);
                        Assert.Equal(npc.TravelLegEndMs, drawn.RouteArrivalAtMs);
                        double meters = 0;
                        for (int i = 1; i < drawn.Route!.Count; i++) meters += Cells(drawn.Route[i - 1], drawn.Route[i]) * WorldScale.CellMeters;
                        double pace = meters / ((drawn.RouteArrivalAtMs!.Value - drawn.RouteDepartedAtMs!.Value) / 1000.0);
                        worstPace = Math.Max(worstPace, pace);
                        worstLateSeconds = Math.Max(worstLateSeconds, Cells(was.Pose, drawn.Route[0]) * WorldScale.CellMeters / pace); // route_walk.gd (#597): o trecho até o começo da rota, no passo da perna
                    }
                }

                last[npc.Id.Value] = (pose, npc.Interior is not null && PlayerGround.InsideBuilding(world, npc) is null);
            }
        }

        Assert.True(leftField >= atLeast, $"só {leftField} saídas de posto no campo");
        Assert.True(worstLateSeconds == 0, $"a chegada desenhada atrasa até {worstLateSeconds:F0} s da do motor");
        Assert.True(worstPace <= 1.75, $"a perna que conta o trecho do posto sai a {worstPace:F2} m/s"); // o teto do passo largo (#660)
        Assert.True(jumps == 0, $"{jumps} saltos de quem viaja, o maior de {worstJump:F0} células em 2 s");
    }

    /// <summary>O lugar de onde a pessoa partiu é do mundo, não da memória do processo: salvo no meio do caminho e reaberto, ela segue do mesmo ponto e chega na mesma hora.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_walker_saved_on_the_way_from_the_post_goes_on_from_the_same_place(bool positional)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        for (int t = 0; t < 6 * 1800 && !world.Npcs.Any(n => n.TravelFrom is not null && n.TravelLegEndMs - world.CurrentDate.TotalMilliseconds > 10_000); t++) clock.Run(world, 1, 2000);
        var walker = world.Npcs.First(n => n.TravelFrom is not null);
        var reopened = Reopen(world, positional);
        var again = reopened.FindNpc(walker.Id)!;
        Assert.Equal(walker.TravelFrom, again.TravelFrom);
        var arrivals = new List<(long Ms, CellCoord At)>();
        foreach (var (w, who) in new[] { (world, walker), (reopened, again) })
        {
            var poses = new List<CellCoord>();
            while (who.CurrentAction == ActionType.Travel && poses.Count < 1800)
            {
                clock.Run(w, 1, 2000);
                poses.Add(PlayerGround.PoseOf(w, who));
            }
            arrivals.Add((w.CurrentDate.TotalMilliseconds, poses[0])); // a primeira pose do caminho e o instante em que chegou
        }

        Assert.Equal(arrivals[0], arrivals[1]);
    }

    /// <summary>O mundo salvo antes da #614 não tem o campo: aberto no meio da ida, a perna conta do lugar de onde a pessoa saiu, como antes, e ela chega na hora gravada por aquele motor (contada do mesmo lugar).
    /// No mundo de agora a hora gravada conta de onde o corpo saiu, e reaberto ele também chega nela. Quem não viaja da pose não grava o campo, e fora ele o mundo reaberto é o mesmo, byte a byte.</summary>
    [Theory]
    [InlineData(ActionType.Work, false)]
    [InlineData(ActionType.Work, true)]
    [InlineData(ActionType.Idle, false)]
    [InlineData(ActionType.Idle, true)]
    public void A_world_saved_before_the_field_existed_opens_and_the_walker_arrives_on_the_recorded_hour(ActionType purpose, bool positional)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 24);
        Assert.DoesNotContain("TravelFrom", WorldSnapshot.Serialize(world)); // de hora em hora o campo não existe
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        clock.Run(world, 1, 2000);
        var walker = SendFromThePost(world, purpose);
        var to = walker.TravelLegTo!.Value;
        long end = walker.TravelLegEndMs;

        static string Strip(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"TravelFrom\":(\\{[^}]*\\}|\"[^\"]*\"),?", "");
        string now = WorldSnapshot.Serialize(world), stripped = Strip(now);
        Assert.NotEqual(now, stripped);
        Assert.Equal(Strip(WorldSnapshot.Serialize(WorldSnapshot.Deserialize(now))), WorldSnapshot.Serialize(WorldSnapshot.Deserialize(stripped))); // os dois reabertos: só o campo os separa
        ArrivesOn(clock, Reopen(world, positional), walker.Id, to, end);

        // o motor de antes gravava a ida contada do lugar em que a pessoa estava, sem o campo
        foreach (var npc in world.Npcs.Where(n => n.TravelFrom is not null).ToList())
        {
            npc.SetTravelFrom(null);
            RecordLeg(world, npc);
        }

        long before = walker.TravelLegEndMs;
        Assert.NotEqual(end, before); // a premissa: os dois lugares dão horas diferentes
        Assert.DoesNotContain("TravelFrom", WorldSnapshot.Serialize(world));
        var old = Reopen(world, positional);
        Assert.Equal(walker.CurrentLocation, old.FindNpc(walker.Id)!.TravelOrigin);
        ArrivesOn(clock, old, walker.Id, to, before);
    }

    /// <summary>Alguém que está no posto do campo parte agora para longe, ao trabalho novo (<see cref="ActionType.Work"/>) ou num passeio (<see cref="ActionType.Idle"/>), como a decisão do passo fino o poria a caminho.</summary>
    private static Npc SendFromThePost(WorldState world, ActionType purpose)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds, hour = world.CurrentDate.TotalHours;
        var npc = world.Npcs.Where(n => n.IsAlive && n.CurrentAction == ActionType.Work && n.Interior is not null && Cells(PlayerGround.PoseOf(world, n), n.CurrentLocation) > 3
            && !n.HasUrgentNeed(world.NeedsRules, hour)).OrderBy(n => n.Id.Value).First();
        var pose = PlayerGround.PoseOf(world, npc);
        var post = world.Workplaces.Where(w => w.City == npc.City && Cells(w.Location, npc.CurrentLocation) > 20 && Cells(w.Location, pose) > 20).OrderBy(w => w.Id.Value).First();
        if (purpose == ActionType.Work) npc.Hire(post.Id);
        npc.ExitBuilding();
        npc.SetCurrentActionAtMs(ActionType.Travel, nowMs);
        npc.SetTravelPurpose(purpose);
        npc.SetTravelFrom(pose);
        if (purpose == ActionType.Idle) npc.SetIntent(ActionType.Socialize, hour, FormattableString.Invariant($"{post.Location.X},{post.Location.Y}"));
        RecordLeg(world, npc);
        Assert.Equal((pose, post.Location), (npc.TravelFrom!.Value, npc.TravelLegTo!.Value));
        return npc;
    }

    /// <summary>A perna e o despertar da chegada, contados de onde a viagem conta.</summary>
    private static void RecordLeg(WorldState world, Npc npc)
    {
        var (to, endMs) = BehaviorDecisionSystem.TravelLegNow(world, npc, MarketIndex.BuildForTick(world))!.Value;
        npc.SetTravelLeg(to, endMs);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, endMs);
    }

    private static void ArrivesOn(WorldClock clock, WorldState world, NpcId id, CellCoord to, long end)
    {
        var npc = world.FindNpc(id)!;
        Assert.Equal((to, end), (npc.TravelLegTo!.Value, npc.TravelLegEndMs));
        while (npc.CurrentLocation != to && world.CurrentDate.TotalMilliseconds < end + 60_000) clock.Run(world, 1, 2000);
        Assert.Equal(to, npc.CurrentLocation);
        Assert.InRange(world.CurrentDate.TotalMilliseconds, end, end + 2000);
    }

    /// <summary>O diff do formato binário: a base tem a pessoa no caminho, partindo do posto; quando o diff é gravado ela já chegou, e o campo tem de sumir junto com a viagem.</summary>
    [Fact]
    public void The_positional_delta_forgets_the_place_once_the_walker_has_arrived()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        for (int t = 0; t < 6 * 1800 && !world.Npcs.Any(n => n.TravelFrom is not null); t++) clock.Run(world, 1, 2000);
        var walker = world.Npcs.First(n => n.TravelFrom is not null);
        byte[] full = PositionalSnapshot.EncodeFull(world, out var held);
        Assert.Equal(walker.TravelFrom, PositionalSnapshot.DecodeFull(full).FindNpc(walker.Id)!.TravelFrom);
        for (int t = 0; t < 2 * 1800 || walker.TravelFrom is not null; t++) clock.Run(world, 1, 2000);
        var later = PositionalSnapshot.DecodeDelta(PositionalSnapshot.EncodeDelta(world, held), full);
        Assert.Null(later.FindNpc(walker.Id)!.TravelFrom);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(later));
    }

    private static WorldState Reopen(WorldState world, bool positional) => positional
        ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _))
        : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

    private static double Cells(CellCoord a, CellCoord b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
