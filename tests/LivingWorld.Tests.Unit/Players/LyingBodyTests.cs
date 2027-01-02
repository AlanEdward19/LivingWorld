using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1188: quem morre fica no chão onde caiu até alguém o levar ou o prazo do cenário acabar.</summary>
public class LyingBodyTests
{
    private static PowerArena Arena(LyingDeadRules? rules = null) =>
        Of(3, Power("nada"), "nada", 2, rules: r => r with { Dead = rules });

    private static CellCoord Kill(PowerArena a, int width = 15)
    {
        var o = Clearing(a, width, 7);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 3));
        Place(a.World, a.Other, new CellCoord(o.X + 3, o.Y + 3));
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Homicide, "golpe", a.Hero.Id);
        return new CellCoord(o.X + 3, o.Y + 3);
    }

    /// <summary>Avança <paramref name="minutes"/> de mundo em passos de um segundo.</summary>
    private static void Run(PowerArena a, int minutes)
    {
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 1000).IsSuccess);
        for (int i = 0; i < minutes * 60; i++) a.Clock.Tick(a.World, 1000);
    }

    [Fact]
    public void Who_dies_lies_where_the_engine_had_them_turned_away_from_the_killer()
    {
        var a = Arena();
        var cell = Kill(a);
        var body = Assert.Single(a.World.LyingDead!);
        Assert.Equal(a.Other.Id.Value, body.NpcId);
        Assert.Equal(cell, LyingBodies.CellOf(body));
        Assert.True(body.WayX > 900 && Math.Abs(body.WayY) < 400, $"{body.WayX} {body.WayY}");
        Assert.Equal(24 * 3_600_000L, body.UntilMs - body.DiedMs);
        Run(a, 5);
        Assert.Equal(body, Assert.Single(a.World.LyingDead!)); // ninguém o leva antes do velório
    }

    /// <summary>Um adulto posto UMA vez a <paramref name="cells"/> do corpo; daí em diante só o motor o move.</summary>
    private static Npc Near(PowerArena a, CellCoord cell, int cells = 6)
    {
        var near = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        Place(a.World, near, new CellCoord(cell.X + cells, cell.Y));
        Still(a, near);
        return near;
    }

    /// <summary>Não decide sozinho até o corpo ser buscado: quem o move é só a busca. Já o tinha visto (#1461): não corre nem chama ninguém no meio da medida.</summary>
    private static void Still(PowerArena a, Npc npc)
    {
        a.World.ReplaceNpcWakeAtMs(npc.Id.Value, a.World.CurrentDate.TotalMilliseconds + 20 * 60_000);
        if (a.World.LyingDead is { } dead) a.World.SetLyingDead(dead.Select(b => b with { Seen = [.. (b.Seen ?? []).Append(npc.Id.Value).Distinct().Order()] }).ToList());
    }

    /// <summary>Avança em passos de um quarto de segundo (menos que uma passada) até o corpo sair do chão, ou <paramref name="minutes"/>. Devolve por onde quem foi buscá-lo passou.</summary>
    private static List<CellCoord> Fetch(PowerArena a, Npc? who = null, int minutes = 3)
    {
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 250).IsSuccess);
        var path = new List<CellCoord>();
        for (int i = 0; i < minutes * 240 && a.World.LyingDead is not null; i++)
        {
            a.Clock.Tick(a.World, 250);
            if (who is not null && a.World.LyingDead?[0].Taker == who.Id.Value) path.Add(PlayerGround.PoseOf(a.World, who));
        }
        return path;
    }

    private static string[]? Taken(PowerArena a) => a.Sink.Events.SingleOrDefault(e => e.Kind == WorldEventKind.BodyTaken)?.Payload!.Split('|');

    private static LyingDeadRules Soon => new() { TakeAfterMinutes = 1 };

    /// <summary>Uma casa de 7×6 sem móveis e uma célula livre dela, longe das paredes.</summary>
    private static (Building House, CellCoord At, CellCoord Far) House(PowerArena a)
    {
        var o = Clearing(a, 20, 16);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        var house = Raise(a, new CellCoord(o.X + 4, o.Y + 4), 7, 6, 1);
        var open = Enumerable.Range(0, 42).Select(i => new CellCoord(house.Position!.Value.X + i % 7, house.Position!.Value.Y + i / 7))
            .Where(c => PlayerGround.Walkable(a.World, c) && PlayerGround.BuildingIdAt(a.World, c) == house.Id.Value).ToList();
        // duas células livres na mesma linha reta, a três de distância
        var at = open.First(c => Enumerable.Range(1, 3).All(i => open.Contains(new CellCoord(c.X + i, c.Y))));
        return (house, at, new CellCoord(at.X + 3, at.Y));
    }

    private static CellCoord Local(Building house, CellCoord at) => new(at.X - house.Position!.Value.X, at.Y - house.Position!.Value.Y);

    [Fact]
    public void Someone_free_walks_to_the_body_cell_by_cell_and_takes_it_away()
    {
        var a = Arena(Soon);
        var cell = Kill(a);
        var near = Near(a, cell);
        long before = a.World.PendingWakeMsOf(near.Id.Value)!.Value;
        var path = Fetch(a, near);
        var taken = Taken(a)!;
        Assert.Equal([a.Other.Id.Value.ToString(), near.Id.Value.ToString()], taken[..2]);
        Assert.Equal("-1", taken[5]);
        Assert.True(path.Distinct().Count() >= 5, string.Join(" ", path.Distinct()));
        Assert.All(path.Zip(path.Skip(1)), p => Assert.InRange(Math.Max(Math.Abs(p.First.X - p.Second.X), Math.Abs(p.First.Y - p.Second.Y)), 0, 1));
        Assert.True(a.World.PendingWakeMsOf(near.Id.Value) is not { } wake || wake < before, "levou o corpo e volta a decidir na hora");
    }

    [Fact]
    public void Who_was_called_decides_nothing_else_on_the_way_and_is_let_go_when_the_dead_comes_back()
    {
        var a = Arena(Soon);
        var cell = Kill(a);
        var near = Near(a, cell, 12);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 500).IsSuccess);
        for (int i = 0; i < 240 && a.World.LyingDead![0].Taker is null; i++) a.Clock.Tick(a.World, 500);
        Assert.Equal(near.Id.Value, a.World.LyingDead![0].Taker);
        long now = a.World.CurrentDate.TotalMilliseconds;
        Assert.InRange(a.World.PendingWakeMsOf(near.Id.Value)!.Value, now + 5_000, now + 120_000); // reservado só pelo tempo da ida
        for (int i = 0; i < 4; i++) a.Clock.Tick(a.World, 500);

        LivingWorld.Simulation.Extraordinary.Afterlife.Resurrection.Return(a.World, a.Ctx, a.Other, 60, a.Hero);
        Assert.True(a.Other.IsAlive);
        Assert.Null(a.World.LyingDead);
        Assert.Equal(a.World.CurrentDate.TotalMilliseconds + 1, a.World.PendingWakeMsOf(near.Id.Value));
        Fetch(a);
        Assert.Null(Taken(a));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_dies_at_home_lies_inside_and_the_family_there_takes_the_body(bool asleep)
    {
        var a = Arena(Soon);
        var (house, at, far) = House(a);
        Place(a.World, a.Other, at);
        if (asleep)
        {
            a.Other.EnterBuilding(house.Id, new FloorLevel(0), Local(house, at));
            a.Other.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        }
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Death);
        var body = Assert.Single(a.World.LyingDead!);
        Assert.Equal(new InteriorOccupancy(house.Id, new FloorLevel(0), Local(house, at)), body.Inside);
        Assert.Equal(at, LyingBodies.CellOf(body));

        var kin = Near(a, at);
        Place(a.World, kin, far);
        kin.EnterBuilding(house.Id, new FloorLevel(0), Local(house, far));
        Still(a, kin);
        var path = Fetch(a, kin);
        var taken = Taken(a)!;
        Assert.Equal(kin.Id.Value.ToString(), taken[1]);
        Assert.Equal(house.Id.Value.ToString(), taken[5]);
        Assert.All(path, c => Assert.Equal(house.Id.Value, PlayerGround.BuildingIdAt(a.World, c)));
        Assert.True(path.Distinct().Count() >= 2);
    }

    /// <summary>#1436: uma morte que ninguém deve encontrar não deixa corpo à vista; a pessoa morre igual.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void An_unseen_death_leaves_no_body_to_be_found(bool unseen, int bodies)
    {
        var a = Arena(Soon);
        var (_, at, _) = House(a);
        Place(a.World, a.Other, at);
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Death, unseen: unseen);
        Assert.False(a.Other.IsAlive);
        Assert.Equal(bodies, a.World.LyingDead?.Count ?? 0);
    }

    [Fact]
    public void A_body_in_a_house_that_was_torn_down_is_on_the_street()
    {
        var a = Arena(Soon);
        var (house, at, _) = House(a);
        Place(a.World, a.Other, at);
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Death);
        a.World.RemoveBuilding(house);
        Assert.Null(LyingBodies.InsideOf(a.World, a.World.LyingDead![0]));
        Near(a, at);
        Fetch(a);
        Assert.Equal("-1", Taken(a)![5]);
    }

    /// <summary>Quem trabalha no campo tem o prédio do posto com a célula fora da planta: o corpo está na rua, e é dela que ele parte.</summary>
    private static Npc Farmer(PowerArena a, CellCoord post)
    {
        var o = Clearing(a, 6, 6);
        var barn = Raise(a, o, 5, 4, 1);
        var farmer = Near(a, post, 0);
        Place(a.World, farmer, o);
        farmer.EnterBuilding(barn.Id, new FloorLevel(0), Local(barn, post));
        farmer.SetCurrentActionAtMs(ActionType.Work, a.World.CurrentDate.TotalMilliseconds);
        Still(a, farmer);
        Assert.Equal(post, PlayerGround.PoseOf(a.World, farmer));
        Assert.Null(PlayerGround.InsideBuilding(a.World, farmer));
        return farmer;
    }

    [Fact]
    public void The_farmer_at_the_post_in_the_field_walks_from_there_to_the_body()
    {
        var a = Arena(Soon);
        var cell = Kill(a);
        var farmer = Farmer(a, new CellCoord(cell.X + 6, cell.Y));
        var path = Fetch(a, farmer);
        Assert.Equal(farmer.Id.Value.ToString(), Taken(a)![1]);
        Assert.True(path.Distinct().Count() >= 5, string.Join(" ", path.Distinct()));
        Assert.All(path, c => Assert.InRange(c.X, cell.X, cell.X + 6));
        Assert.Null(farmer.Interior);
    }

    [Fact]
    public void The_farmer_at_the_post_in_the_field_reaches_who_was_knocked_down()
    {
        var a = Of(3, Power("nada"), "nada", 2, rules: r => r with { Impact = new BodyImpactRules { FaintMps = 1, FaintSeconds = 60 } });
        var o = Clearing(a, 20, 7);
        var from = new CellCoord(o.X + 2, o.Y + 3);
        a.ClearOutdoors(from, 90);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        Place(a.World, a.Other, from);
        a.Fast(0);
        var farmer = Farmer(a, new CellCoord(o.X + 14, o.Y + 3));
        a.Other.SetBody(1.75, 70, 30);
        Impacts.Push(a.World, a.Ctx, a.Other, 1, 0, a.Other.Weight * 9, Impacts.Body, a.Hero, defended: false);
        Assert.True(a.Other.Combat!.Thrown!.Out);
        for (int i = 0; i < 400 && farmer.BodyTask is null; i++) a.Fast(100);
        Assert.Equal(a.Other.Id.Value, farmer.BodyTask?.Partner);
        var at = PlayerGround.PoseOf(a.World, farmer);
        var down = PlayerGround.PoseOf(a.World, a.Other);
        Assert.InRange(Math.Max(Math.Abs(at.X - down.X), Math.Abs(at.Y - down.Y)), 0, 1);
    }

    [Fact]
    public void At_a_two_second_tick_who_runs_to_help_arrives_in_world_time()
    {
        var a = Of(3, Power("nada"), "nada", 2, rules: r => r with { Impact = new BodyImpactRules { FaintMps = 1, FaintSeconds = 60 } });
        var o = Clearing(a, 20, 7);
        var from = new CellCoord(o.X + 2, o.Y + 3);
        a.ClearOutdoors(from, 90);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        Place(a.World, a.Other, from);
        a.Fast(0);
        var helper = Near(a, from, 13);
        Impacts.Push(a.World, a.Ctx, a.Other, 1, 0, a.Other.Weight * 9, Impacts.Body, a.Hero, defended: false);
        long start = a.World.CurrentDate.TotalMilliseconds;
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 2_000).IsSuccess);
        for (int i = 0; i < 30 && helper.BodyTask is null; i++) a.Clock.Tick(a.World, 2_000);
        Assert.Equal(a.Other.Id.Value, helper.BodyTask?.Partner);
        Assert.InRange(a.World.CurrentDate.TotalMilliseconds - start, 1, 10_000);
    }

    /// <summary>No pulo do tempo a hora de ir vence no último instante do tick: as decisões do tick seguinte correm antes do primeiro passo e não o desviam.</summary>
    [Fact]
    public void Called_at_the_very_end_of_a_big_tick_the_taker_still_goes()
    {
        const int Delta = 300_000;
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = Delta / 60_000 });
        var near = Near(a, Kill(a, 30), 23);
        long died = a.World.LyingDead![0].DiedMs;
        Assert.True(a.Service.SetTickDelta(a.World, "admin", Delta).IsSuccess);
        a.Clock.Tick(a.World, Delta);
        Assert.Equal(died + Delta, a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(near.Id.Value, Assert.Single(a.World.LyingDead!).Taker); // chamado, e ainda sem um passo
        long? held = a.World.PendingWakeMsOf(near.Id.Value);
        a.Clock.Tick(a.World, Delta);
        Assert.Equal(near.Id.Value.ToString(), Taken(a)?[1]);
        Assert.True(held > died + 2 * Delta, $"{held}");
        Assert.True(a.World.PendingWakeMsOf(near.Id.Value) <= a.World.CurrentDate.TotalMilliseconds + 1); // levado o corpo, decide logo
    }

    /// <summary>A 1× a reserva é a de sempre: o tempo da ida, e não o do tick.</summary>
    [Fact]
    public void At_normal_speed_the_reservation_is_the_length_of_the_way()
    {
        var a = Arena(Soon);
        var near = Near(a, Kill(a));
        long died = a.World.LyingDead![0].DiedMs;
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 250).IsSuccess);
        for (int i = 0; i < 400 && a.World.LyingDead![0].Taker is null; i++) a.Clock.Tick(a.World, 250);
        Assert.Equal(died + 60_000 + 62 * PassageWitnesses.StrideMs(a.World), a.World.PendingWakeMsOf(near.Id.Value));
    }

    [Theory]
    [InlineData("turno")]
    [InlineData("jogador")]
    [InlineData("dormindo")]
    public void Who_is_away_asleep_or_driven_by_a_player_does_not_go(string why)
    {
        var a = Arena(Soon);
        var near = Near(a, Kill(a));
        long now = a.World.CurrentDate.TotalMilliseconds;
        if (why == "turno") a.World.CareersLedger().AddJob(new LivingWorld.Simulation.Careers.CareerJob { Npc = near.Id.Value, Career = "x", ReturnMs = now + 5 * 3_600_000L });
        else if (why == "jogador") Assert.True(a.Service.Incarnate(a.World, near.Id, "bia", PossessionMode.Full).IsSuccess);
        else near.SetCurrentActionAtMs(ActionType.Sleep, now);
        Fetch(a);
        Assert.NotNull(a.World.LyingDead);
        Assert.Null(Taken(a));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_travels_counts_from_where_the_body_is_on_the_way(bool coming)
    {
        var a = Arena(Soon);
        var cell = Kill(a);
        int right = a.World.Map.Width - 2, left = 1;
        int end = right - cell.X > cell.X - left ? right : left;
        Assert.True(Math.Abs(end - cell.X) * a.World.Players.CellM > 60, "o mapa cabe a viagem");
        var (near, far) = (new CellCoord(cell.X + Math.Sign(end - cell.X) * 4, cell.Y), new CellCoord(end, cell.Y));
        var traveller = Near(a, cell);
        var (start, to) = coming ? (far, near) : (near, far);
        Place(a.World, traveller, start);
        long now = a.World.CurrentDate.TotalMilliseconds;
        traveller.SetCurrentActionAtMs(ActionType.Travel, now - 100_000);
        traveller.SetTravelLeg(to, now + 80_001); // aos 60 s da busca já fez quase todo o caminho
        Still(a, traveller);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 500).IsSuccess);
        for (int i = 0; i < 122 && a.World.LyingDead?[0].Taker is null; i++) a.Clock.Tick(a.World, 500);
        Assert.Equal(coming ? traveller.Id.Value : null, a.World.LyingDead?[0].Taker ?? (Taken(a) is { } t ? long.Parse(t[1]) : null));
    }

    [Fact]
    public void Who_dies_on_the_way_out_of_home_lies_on_the_street()
    {
        var a = Arena();
        var (_, at, _) = House(a);
        Place(a.World, a.Other, at);
        a.Fast(0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Other.SetCurrentActionAtMs(ActionType.Travel, now - 50_000);
        a.Other.SetTravelLeg(PlayerGround.PoseOf(a.World, a.Hero), now + 1);
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Death);
        Assert.Null(Assert.Single(a.World.LyingDead!).Inside);
    }

    /// <summary>A 60× o tick é de 2 s e no pulo do tempo é de 5 min: a ida segue o relógio do mundo, e não o número de ticks.</summary>
    [Theory]
    [InlineData(2_000)]
    [InlineData(300_000)]
    public void With_a_big_tick_the_way_takes_the_same_world_time_and_no_trip_is_dropped_halfway(int delta)
    {
        var a = Arena(Soon);
        var cell = Kill(a, 30);
        var near = Near(a, cell, 23); // 34,5 m
        long died = a.World.LyingDead![0].DiedMs;
        Assert.True(a.Service.SetTickDelta(a.World, "admin", delta).IsSuccess);
        for (int i = 0; i < 100 && a.World.LyingDead is { } left; i++)
        {
            if (left[0].Taker is not null) Assert.Equal(ActionType.Idle, near.CurrentAction); // nada o fez decidir outra coisa no caminho
            a.Clock.Tick(a.World, delta);
        }
        Assert.True(a.World.FineTime);
        Assert.Equal(near.Id.Value.ToString(), Taken(a)![1]);
        long took = a.World.CurrentDate.TotalMilliseconds - died;
        if (delta == 2_000) Assert.InRange(took, 64_000, 74_000); // 60 s de velório e 22 células a correr
        else Assert.InRange(took, 1, delta);
        Assert.Equal([cell.X.ToString(), cell.Y.ToString()], Taken(a)![3..5]); // levantou-o de onde ele estava
        var body = Burials.Of(a.World, a.Other.Id.Value)!; // #1461: quem o levou segue com ele: está onde o corpo está agora, nos dois passos de tempo
        var at = PlayerGround.PoseOf(a.World, near);
        Assert.InRange(Math.Max(Math.Abs(at.X - Math.Floor(body.X / 1000.0)), Math.Abs(at.Y - Math.Floor(body.Y / 1000.0))), 0, 1);
    }

    /// <summary>De cama, ou correndo por causa de uma passagem aberta, ninguém é chamado; quem já ia larga o corpo para outro ir depois.</summary>
    [Theory]
    [InlineData("de cama")]
    [InlineData("passagem")]
    public void Who_is_in_bed_or_running_to_a_passage_does_not_go(string why)
    {
        var a = Arena(Soon);
        var cell = Kill(a, 30);
        var near = Near(a, cell, 20);
        void Bind()
        {
            long now = a.World.CurrentDate.TotalMilliseconds;
            if (why == "de cama") a.World.AddInfection(new LivingWorld.Domain.Health.Infection(near.Id, 1, now / 3_600_000 + 500) { Symptomatic = true, Bedridden = true });
            else
            {
                a.World.UseMultiverse(new MultiverseRules());
                a.World.TouchMultiverse().Put(new OngoingCrossing(a.Hero.Id, 1, "p", "", PassageStep.Open, now, now + 3_600_000, cell, 100,
                    Witnesses: [new PassageWitness(near.Id, PassageSense.Light, PassageReaction.Follow, 5)]));
            }
        }
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 250).IsSuccess);
        for (int i = 0; i < 400 && a.World.LyingDead![0].Taker is null; i++) a.Clock.Tick(a.World, 250);
        Assert.Equal(near.Id.Value, a.World.LyingDead![0].Taker); // livre, foi chamado
        Bind();
        for (int i = 0; i < 400; i++) a.Clock.Tick(a.World, 250);
        Assert.Null(Assert.Single(a.World.LyingDead!).Taker);
        LyingBodies.Take(a.World, a.Ctx, a.World.LyingDead![0], a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.Null(a.World.LyingDead![0].Taker);
    }

    /// <summary>#691: o universo que acaba leva o chão junto: não ficam corpos à espera de quem os leve.</summary>
    [Fact]
    public void A_world_that_ends_keeps_no_bodies_on_the_ground()
    {
        var a = Arena();
        Kill(a);
        Assert.True(a.World.FineTime);
        LivingWorld.Simulation.Multiverse.Incursions.WorldEnding.Finish(a.World, a.Ctx, "i", new() { Id = "fim" });
        Assert.DoesNotContain(a.World.Npcs, n => n.IsAlive);
        Assert.Null(a.World.LyingDead);
    }

    /// <summary>De hora em hora a ida (menos de um minuto a pé) cabe na hora: o corpo é levado sem tirar ninguém do lugar nem do que faz.</summary>
    [Fact]
    public void Hour_by_hour_the_body_is_taken_within_the_hour_and_nobody_is_moved_a_cell_an_hour()
    {
        var a = Arena(new LyingDeadRules { TakeAfterMinutes = 60 });
        var cell = Kill(a);
        var near = Near(a, cell);
        Assert.True(a.Service.SetTickDelta(a.World, "admin", 3_600_000).IsSuccess);
        Assert.False(a.World.FineTime);
        var body = a.World.LyingDead![0];
        LyingBodies.Take(a.World, a.Ctx, body, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.Null(a.World.LyingDead);
        Assert.Equal(near.Id.Value.ToString(), Taken(a)![1]);
        Assert.Equal(new CellCoord(cell.X + 6, cell.Y), PlayerGround.PoseOf(a.World, near));
    }

    [Fact]
    public void Without_anyone_near_the_body_goes_at_the_end_of_the_deadline_of_the_scenario()
    {
        var a = Arena(new LyingDeadRules { Hours = 1, TakeAfterMinutes = 60 });
        var cell = Kill(a);
        Place(a.World, a.Hero, new CellCoord(cell.X + 90, cell.Y)); // #1461: à vista de alguém o corpo não sai dali de repente
        Run(a, 58);
        Assert.Single(a.World.LyingDead!);
        foreach (var n in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id)) // a lavoura fica a 16 m, com gente que o tem à vista: dormem todos
        {
            n.SetCurrentAction(ActionType.Sleep, a.World.CurrentDate.TotalHours);
            a.World.ReplaceNpcWakeAtMs(n.Id.Value, a.World.CurrentDate.TotalMilliseconds + 20 * 60_000);
        }
        Run(a, 3);
        Assert.Null(a.World.LyingDead);
        Assert.DoesNotContain(a.Sink.Events, e => e.Kind == WorldEventKind.BodyTaken);
    }

    [Fact]
    public void Turned_off_or_hour_by_hour_no_body_is_kept_and_the_saved_world_has_no_field()
    {
        var off = Arena(new LyingDeadRules { Hours = 0 });
        Kill(off);
        Assert.Null(off.World.LyingDead);
        var hourly = Arena();
        NpcDeath.Apply(hourly.World, hourly.Ctx, hourly.Other, WorldEventKind.Homicide, "golpe", hourly.Hero.Id);
        Assert.Null(hourly.World.LyingDead);
        Assert.DoesNotContain("\"LyingDead\"", WorldSnapshot.Serialize(hourly.World));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_body_survives_saving_and_loading(bool binary)
    {
        var a = Arena();
        Kill(a);
        var back = binary ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.World.LyingDead, back.LyingDead);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void Limits_out_of_range_are_refused()
    {
        Assert.NotNull(new LyingDeadRules { Hours = -1 }.Validate());
        Assert.NotNull(new LyingDeadRules { TakeAfterMinutes = -1 }.Validate());
        Assert.Null(new LyingDeadRules().Validate());
    }

    private static Npc Baby(PowerArena a, CellCoord at, Npc mother, Household? home)
    {
        var w = a.World;
        var child = new Npc(w.NextNpcIdAndAdvance(), "filho", Sex.Male, w.CurrentDate.AddYears(-1), new CultureId(1), at, mother.Id, null, household: null, health: 100,
            personality: mother.Personality, profession: new ProfessionType(1), currentLocation: at, city: mother.City);
        child.SetBody(0.8, 12, 4);
        w.AddNpc(child);
        w.ReplaceNpcWake(child.Id.Value, w.CurrentDate.TotalHours + 1);
        if (home is null) return child;
        home.AddMember(child.Id);
        child.JoinHousehold(home.Id);
        return child;
    }

    /// <summary>#201 com a #1188: quem tem um bebê nos braços, ou vai buscar um que ficou só, não é chamado para levar um corpo; livre outra vez, é.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_carries_or_goes_to_fetch_a_child_is_not_called_for_the_body(bool carries)
    {
        var a = Arena(Soon);
        var cell = Kill(a);
        var near = Near(a, cell);
        var baby = Baby(a, carries ? near.CurrentLocation : new CellCoord(cell.X + 11, cell.Y), near, home: null);
        if (carries) ChildCare.Lift(a.World, near, baby, a.Ctx.CurrentTick);
        else
        {
            Assert.True(StrandedChildren.Open(a.World, baby, a.Other.Id.Value, a.Ctx.CurrentTick));
            StrandedChildren.Of(a.World, baby.Id)!.Seeker = near.Id.Value;
        }
        var body = Assert.Single(a.World.LyingDead!);
        Assert.Empty(Fetch(a, near));
        Assert.Null(Taken(a));

        if (carries) ChildCare.Release(a.World, near);
        else StrandedChildren.Forget(a.World, baby);
        LyingBodies.Take(a.World, a.Ctx, body, a.Other, a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(near.Id.Value, Assert.Single(a.World.LyingDead!).Taker);
    }

    /// <summary>#201: o único adulto com uma pequena em casa não a deixa sozinha para ir; com outro adulto em casa, vai.</summary>
    [Fact]
    public void The_only_adult_with_a_small_child_does_not_leave_it_alone_to_take_the_body()
    {
        var a = Arena(Soon);
        var cell = Kill(a);
        var near = Near(a, cell);
        var w = a.World;
        near.LeaveHousehold(w.CurrentDate);
        foreach (var h in w.Households.Where(h => h.Members.Contains(near.Id)).ToList()) h.RemoveMember(near.Id);
        var home = new Household(w.NextHouseholdIdAndAdvance(), near.CurrentLocation, near.Id, [near.Id], new Dictionary<ResourceType, long>(), city: near.City);
        w.AddHousehold(home);
        near.JoinHousehold(home.Id);
        var baby = Baby(a, home.Location, near, home);
        var body = Assert.Single(w.LyingDead!);
        Assert.True(ChildCare.WouldBeAlone(w, near));
        LyingBodies.Take(w, a.Ctx, body, a.Other, w.CurrentDate.TotalMilliseconds);
        Assert.Null(Assert.Single(w.LyingDead!).Taker);

        baby.SetCarriedBy(null);
        home.RemoveMember(baby.Id);
        baby.LeaveHousehold(w.CurrentDate);
        LyingBodies.Take(w, a.Ctx, body, a.Other, w.CurrentDate.TotalMilliseconds);
        Assert.Equal(near.Id.Value, Assert.Single(w.LyingDead!).Taker);
    }

    /// <summary>#201 com a #1188: a mãe morre com o bebê nos braços. O corpo fica no chão e o bebê ao lado dele; levar o corpo não o leva nem o põe em
    /// casa, e só depois alguém o acha, por ouvi-lo ou vê-lo.</summary>
    [Fact]
    public void The_child_beside_its_dead_mother_stays_when_the_body_is_taken_and_is_found_afterwards()
    {
        var a = Arena(Soon);
        var o = Clearing(a, 15, 7);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 3));
        var cell = new CellCoord(o.X + 3, o.Y + 3);
        Place(a.World, a.Other, cell);
        var baby = Baby(a, a.Other.CurrentLocation, a.Other, home: null);
        ChildCare.Lift(a.World, a.Other, baby, a.Ctx.CurrentTick);
        a.Fast(0);
        NpcDeath.Apply(a.World, a.Ctx, a.Other, WorldEventKind.Homicide, "golpe", a.Hero.Id);
        var near = Near(a, cell);
        Assert.Equal(cell, LyingBodies.CellOf(Assert.Single(a.World.LyingDead!)));
        var at = baby.CurrentLocation;
        Assert.Equal(a.Other.CurrentLocation, at);

        Assert.NotEmpty(Fetch(a, near));
        Assert.NotNull(Taken(a));
        Assert.True(baby.IsAlive && baby.CarriedBy is null && baby.CurrentLocation == at);
        Assert.NotNull(StrandedChildren.Of(a.World, baby.Id));

        for (int i = 0; i < 4 * 60 && baby.CarriedBy is null; i++) a.Clock.Tick(a.World, 60_000);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.ChildFound);
        Assert.NotNull(baby.CarriedBy);
    }

    /// <summary>#201 com a #615: nos braços de quem anda, a pequena está no ponto exato dele, entre duas células, e não na célula de onde saiu.</summary>
    [Fact]
    public void The_child_in_arms_is_at_the_exact_point_of_who_walks_with_it()
    {
        var a = Arena();
        var o = Clearing(a, 15, 7);
        a.ClearOutdoors(o, 90);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 1));
        a.Fast(0);
        var walker = Near(a, new CellCoord(o.X + 1, o.Y + 3), cells: 0);
        var baby = Baby(a, walker.CurrentLocation, walker, home: null);
        ChildCare.Lift(a.World, walker, baby, a.Ctx.CurrentTick);
        long now = a.World.CurrentDate.TotalMilliseconds;
        walker.SetCurrentActionAtMs(ActionType.Travel, now - 5_000);
        walker.SetTravelLeg(new CellCoord(o.X + 11, o.Y + 3), now + 7_000);
        Assert.NotNull(BodyPoint.OnTheWay(a.World, walker));
        Assert.Equal(PlayerCombat.Where(a.World, walker), PlayerCombat.Where(a.World, baby));
    }
}
