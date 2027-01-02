using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: quem sofreu na mão de um velocista e sabe quem ele é arma o chão contra ele; só a velocidade cai na armadilha.</summary>
public class Snares1361Tests
{
    private static PowerArena Arena(LivingWorld.Domain.History.HistoryRules? history = null)
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor",
            rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld }, history: history);
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        PlayerControlTests.Place(a.World, a.Hero, start);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 20, start.Y + 8));
        return a;
    }

    private static void Set(PowerArena a, int ahead, double? grip = null) =>
        a.World.SetSnares([new Snare(a.Hero.CurrentLocation.X + ahead, a.Hero.CurrentLocation.Y, a.Other.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 48, grip)]);

    private static void Go(PowerArena a, int steps, bool run)
    {
        a.Fast(Fine);
        for (int i = 0; i < steps && a.Hero.IsAlive && !Impacts.Down(a.World, a.Hero); i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, run, 0, run ? 100 : 0);
            a.Clock.Tick(a.World, Fine);
        }
    }

    [Fact]
    public void The_rope_drops_who_runs_and_whoever_set_it_answers_for_the_fall()
    {
        var a = Arena();
        Set(a, 24);
        Go(a, 80, run: true);
        Assert.Equal(HighSpeed.Snared, a.Hero.Combat?.Thrown?.Cause);
        Assert.Equal(a.Other.Id.Value, a.Hero.Combat!.Thrown!.By);
        Assert.Null(a.World.Snares);
    }

    [Fact]
    public void Who_walks_steps_over_it()
    {
        var a = Arena();
        Set(a, 3);
        Go(a, 160, run: false);
        Assert.False(Impacts.Down(a.World, a.Hero));
        Assert.NotNull(a.World.Snares);
    }

    [Fact]
    public void Grease_takes_the_grip_of_the_ground()
    {
        var a = Arena();
        double before = HighSpeed.Grip(a.World, a.Hero);
        Set(a, 0, 0.2);
        Assert.Equal(Math.Min(before, 0.2), HighSpeed.Grip(a.World, a.Hero));
    }

    [Fact]
    public void Only_who_knows_him_and_was_hurt_by_him_plans_against_him()
    {
        var a = Arena();
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
        Assert.Null(Evening(a).World.Snares);
        long tick = a.World.CurrentDate.TotalHours;
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, tick, 0.5, new LifeEventImpact(60, Fear: 0.2), a.Other.CurrentLocation);
        Assert.Null(Evening(a).World.Snares);
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.Violence, a.Hero.Id.Value, tick, 0.9, new LifeEventImpact(80, Anger: 0.6));
        var set = Assert.Single(Evening(a).World.Snares!.Snares);
        Assert.Equal((a.Other.Id.Value, a.Hero.Id.Value), (set.By, set.Against));
        Assert.Equal(set, Assert.Single(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)).Snares!.Snares));
    }

    /// <summary>Salvo no meio da corrida, com uma armadilha de cada tipo no chão, um cerco e uma pessoa nos braços: os dois formatos abrem o mesmo mundo, e daí em diante, com os mesmos
    /// comandos, ele é o mesmo de quem não salvou, até a corda.</summary>
    [Fact]
    public void The_saved_world_goes_on_exactly_as_the_one_that_was_not_saved()
    {
        var a = Arena();
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
        var (hero, other, at, until) = (a.Hero.Id.Value, a.Other.Id.Value, a.Hero.CurrentLocation, a.World.CurrentDate.TotalHours + 48);
        a.World.SetSnares([new(at.X + 34, at.Y, other, hero, until, null), new(at.X + 34, at.Y + 4, other, hero, until, 0.2), new(at.X + 34, at.Y - 4, other, hero, until, 0.15), new(at.X + 14, at.Y, other, hero, until, 0.4)]);
        a.Hero.SetArms(new ArmsLoad([other], (int)(a.Other.Weight * 1000)) { Lifted = true });
        a.Other.SetCarriedBy(hero);
        a.Other.MoveTo(at, a.World.CurrentDate.TotalHours);
        Go(a, 20, run: true);
        Assert.NotNull(LiftedPeople.Held(a.World, a.Hero));
        Assert.Equal(4, a.World.Snares!.Snares.Count);

        var json = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        var positional = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(a.World, out _));
        foreach (var opened in new[] { json, positional })
        {
            Assert.Equal(a.World.Snares.Snares, opened.Snares!.Snares);
            Assert.Equal(other, LiftedPeople.Held(opened, opened.FindNpc(a.Hero.Id)!)?.Id.Value);
        }
        string End(WorldState world)
        {
            var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
            var runner = world.FindNpc(a.Hero.Id)!;
            for (int i = 0; i < 90; i++)
            {
                service.Walk(world, "alan", 1000, 0, true, 0, 100);
                a.Clock.Tick(world, Fine);
            }
            Assert.Equal(HighSpeed.Snared, runner.Combat?.Thrown?.Cause);
            Assert.Equal(3, world.Snares!.Snares.Count);
            return WorldSnapshot.CanonicalHash(world) + WorldSnapshot.VolatileHash(world);
        }
        string unsaved = End(a.World);
        Assert.Equal(unsaved, End(json));
        Assert.Equal(unsaved, End(positional));
    }

    [Fact]
    public void Who_trusts_the_one_who_armed_closes_another_side_and_a_stranger_does_not()
    {
        foreach (bool trusts in (bool[])[true, false])
        {
            var a = Arena();
            var at = a.Other.CurrentLocation;
            var friend = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Other.Id && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18 && n.City == a.Hero.City
                && n.Household != a.Other.Household && n.Household != a.Hero.Household);
            a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
            PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, a.World.CurrentDate.TotalHours, 0.5, new LifeEventImpact(60, Fear: 0.2), at);
            a.World.SetSnares([new Snare(at.X, at.Y, friend.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 72, null)]);
            a.World.ImportRelationship(new RelationshipKey(a.Other.Id, friend.Id), trusts ? Relationship.FromAxes(60, 60, 0, 0, 0) : Relationship.FromAxes(0, 0, 0, 0, 0));
            var mine = Evening(a).World.Snares!.Snares.Where(s => s.By == a.Other.Id.Value).ToList();
            if (!trusts) Assert.Empty(mine);
            else Assert.Equal(4, Math.Max(Math.Abs(Assert.Single(mine).X - at.X), Math.Abs(mine[0].Y - at.Y)));
        }
    }

    /// <summary>Conhece quem corre e tem do que se vingar.</summary>
    private static void Wronged(PowerArena a, int ideas = 80)
    {
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = ideas });
        long tick = a.World.CurrentDate.TotalHours;
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, tick, 0.5, new LifeEventImpact(60, Fear: 0.2), a.Other.CurrentLocation);
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.Violence, a.Hero.Id.Value, tick, 0.9, new LifeEventImpact(80, Anger: 0.6), a.Other.CurrentLocation);
        if (a.Hero.Id.Value == 0) { a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default); LivingWorld.Simulation.Crime.Violence.AddGrudge(a.World, a.Other.Id.Value, 0, "agressao", 50, tick); }
    }

    private static LivingWorld.Domain.Objects.WardrobeState Clothes(int pieces) => new(
        [.. Enumerable.Range(1, pieces).Select(i => new LivingWorld.Domain.Objects.Garment(i, "casual", 100 - i, 0, i == 1 ? LivingWorld.Domain.Objects.GarmentPlace.Worn : LivingWorld.Domain.Objects.GarmentPlace.Closet))], 1, 0, pieces + 1, Fresh: false, LastBuyDay: -1);

    [Fact]
    public void The_material_is_real()
    {
        var a = Arena();
        Wronged(a);
        a.Other.SetWardrobe(Clothes(4));
        var home = a.World.FindHousehold(a.Other.Household!.Value)!;
        if (a.World.FindBuilding(home.Dwelling!.Value) is { } house && PlayerGround.DoorOf(house) is { } door) PlayerControlTests.Place(a.World, a.Other, door.Doorstep);
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.Violence, a.Hero.Id.Value, a.World.CurrentDate.TotalHours, 0.9, new LifeEventImpact(80, Anger: 0.6), a.Other.CurrentLocation);
        var set = Assert.Single(Evening(a).World.Snares!.Snares);
        Assert.Null(set.Grip);
        Assert.Equal([1, 2, 3], a.Other.Wardrobe!.Items.Select(g => g.Id)); // a mais gasta virou corda
        a.World.SetSnares([]);
        a.Other.SetWardrobe(Clothes(2)); // a roupa de que precisa ele não rasga
        var other = Evening(a).World.Snares?.Snares;
        if (other is { Count: > 0 }) Assert.NotNull(other[0].Grip);
    }

    [Fact]
    public void Who_is_held_captive_sick_or_carried_sets_nothing()
    {
        foreach (string how in (string[])["solto", "preso", "levado", "ferido"])
        {
            var a = Arena();
            Wronged(a);
            var ctx = At20(a);
            if (how == "preso") a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default, new LivingWorld.Simulation.Crime.CrimeLedger { Captives = [new() { Victim = a.Other.Id.Value, Offender = -1 }] });
            else if (how == "levado") a.Other.SetCarriedBy(a.Hero.Id.Value);
            else if (how == "ferido") a.Other.SetHealth(20);
            HighSpeed.ArmSnares(a.World, ctx);
            Assert.Equal(how != "solto", a.World.Snares is null);
        }
    }

    /// <summary>O relógio chega às 20 h de verdade, e o passo passa a ser o fino.</summary>
    private static LivingWorld.Simulation.Scheduling.TickContext At20(PowerArena a)
    {
        var at = a.Other.CurrentLocation;
        do a.Clock.Tick(a.World, WorldMillis.PerHour);
        while (a.World.CurrentDate.TotalHours % a.World.Calendar.HoursPerDay != 20);
        a.World.SetSnares([]);
        PlayerControlTests.Place(a.World, a.Other, at);
        a.Other.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalHours);
        return new LivingWorld.Simulation.Scheduling.TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink);
    }

    /// <summary>Do motivo ao tombo pela regra do jogo: ele o viu correr, apanhou dele, espera a noite, vai a pé até lá e arma; quem corre passa por ali e cai, sem saber de quem foi.</summary>
    [Fact]
    public void From_the_grievance_to_the_fall()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80, RiskAversion = 90 });
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 24, start.Y));
        a.Fast(Fine);
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, [.. Enumerable.Range(20, 5).Select(i => new CellCoord(start.X + i, start.Y))], 55);
        PlayerControlTests.Place(a.World, a.Hero, new CellCoord(start.X + 23, start.Y));
        var blow = a.Service.Interact(a.World, "alan", "person", a.Other.Id.Value, "strike");
        Assert.True(blow.IsSuccess, blow.Error);
        a.Fast(3000);
        Assert.Contains(a.Other.Psyche!.Memories, m => m.Kind == LifeEventKind.Violence && m.Other == a.Hero.Id.Value);
        a.Other.SetHealth(100);
        PlayerControlTests.Place(a.World, a.Hero, new CellCoord(1, 1));
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 28, start.Y + 6));
        var ctx = At20(a);
        PlayerControlTests.Place(a.World, a.Hero, new CellCoord(1, 1));
        a.Fast(Fine);
        HighSpeed.ArmSnares(a.World, ctx);
        Assert.Null(a.World.Snares); // ainda está a caminho
        for (int i = 0; i < 3000 && a.World.Snares is null; i++) a.Clock.Tick(a.World, Fine); // vai buscar a gordura em casa, a uns 50 passos, e volta
        var set = Assert.Single(a.World.Snares!.Snares);
        Assert.Equal((a.Other.Id.Value, a.Hero.Id.Value, false), (set.By, set.Against, set.Seen));
        Assert.True(Math.Abs(set.X - a.Other.CurrentLocation.X) <= 1 && Math.Abs(set.Y - a.Other.CurrentLocation.Y) <= 1); // foi até lá

        PlayerControlTests.Place(a.World, a.Other, new CellCoord(1, 1));
        PlayerControlTests.Place(a.World, a.Hero, new CellCoord(set.X - 8, set.Y));
        a.Hero.SetHealth(100);
        if (set.Grip is null) Assert.True(HighSpeed.Trips(a.World, a.Ctx, a.Hero, (set.X - 8) * 1000 + 500, set.Y * 1000 + 500, (set.X + 4) * 1000 + 500, set.Y * 1000 + 500, 60));
        else
        {
            PlayerControlTests.Place(a.World, a.Hero, new CellCoord(set.X, set.Y));
            HighSpeed.Slip(a.World, a.Ctx, a.Hero, 1000, 0, 40);
        }
        var fall = a.Hero.Combat!.Thrown!;
        Assert.Equal((a.Other.Id.Value, true), (fall.By, fall.Unseen)); // o mundo sabe; ele não
        Assert.Null(LivingWorld.Api.Visual.Catalogs.ThrownVisual.Of(a.World, a.Hero)!.By);
    }

    [Fact]
    public void He_knows_whose_it_was_only_if_he_saw_it_or_was_told()
    {
        foreach (string how in (string[])["nada", "viu", "contaram", "ao lado"])
        {
            var a = Arena(LivingWorld.Domain.History.HistoryRules.Default);
            var at = a.Hero.CurrentLocation;
            PlayerControlTests.Place(a.World, a.Other, how == "ao lado" ? new CellCoord(at.X + 6, at.Y + 2) : new CellCoord(1, 1));
            a.World.SetSnares([new Snare(at.X + 5, at.Y, a.Other.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 48) { Seen = how == "viu" }]);
            if (how == "contaram")
            {
                a.Ctx.LogEvent(LivingWorld.Domain.History.WorldEventKind.SnareSet, $"{a.Other.Id.Value}|{at.X}|{at.Y}|rope", ImpactSystem.SystemName);
                Gossip.LearnSight(a.World, LivingWorld.Domain.History.WorldEventKind.SnareSet, [(a.Hero, a.Other.Id.Value)]);
            }
            a.Fast(Fine);
            bool fell = HighSpeed.Trips(a.World, a.Ctx, a.Hero, at.X * 1000 + 500, at.Y * 1000 + 500, (at.X + 12) * 1000 + 500, at.Y * 1000 + 500, 60);
            Assert.Equal(how != "viu", fell); // quem viu esticarem a corda passa por cima
            if (fell) Assert.Equal((how, a.Other.Id.Value, how == "nada"), (how, a.Hero.Combat!.Thrown!.By, a.Hero.Combat.Thrown.Unseen));
        }
    }

    [Fact]
    public void The_step_that_ends_in_the_rope_costs_what_any_step_costs()
    {
        var a = Arena();
        a.Fast(Fine);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetBuiltinNeedAtMs("hunger", 100, now);
        a.Hero.SetBuiltinNeedAtMs("sleep", 100, now);
        Set(a, 3);
        a.Hero.SetFine(PlayerWalk.FineOf(a.World, a.Hero, now) with { HeadingX = 1000, Run = true, Cmps = 6000, AtMs = now, CmdMs = now });
        for (int i = 0; i < 6 && a.Hero.Combat?.Thrown is null; i++) { a.Service.Walk(a.World, "alan", 1000, 0, true, 0, 100); a.Clock.Tick(a.World, Fine); }
        Assert.Equal(HighSpeed.Snared, a.Hero.Combat?.Thrown?.Cause);
        double still = Math.Abs(a.Hero.HungerNeed.DecayRatePerHour) * (a.World.CurrentDate.TotalMilliseconds - now) / WorldMillis.PerHour;
        Assert.True(100 - a.Hero.HungerNeed.ValueAtMs(a.World.CurrentDate.TotalMilliseconds) > still * 2);
    }

    /// <summary>O amigo que está na rua vê a armadilha e fecha outro lado; o que está atrás da parede não sabe dela.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Behind_a_wall_nobody_closes_the_ring(bool walled)
    {
        var a = Arena();
        var at = a.Other.CurrentLocation;
        var friend = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Other.Id && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18 && n.City == a.Hero.City
            && n.Household != a.Other.Household && n.Household != a.Hero.Household);
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, a.World.CurrentDate.TotalHours, 0.5, new LifeEventImpact(60, Fear: 0.2), at);
        a.World.ImportRelationship(new RelationshipKey(a.Other.Id, friend.Id), Relationship.FromAxes(60, 60, 0, 0, 0));
        var ctx = At20(a);
        a.World.SetSnares([new Snare(at.X, at.Y, friend.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 72, null)]);
        if (walled)
        {
            var house = Raise(a, new CellCoord(at.X + 3, at.Y - 2), 5, 5, 1);
            a.Other.EnterBuilding(house.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(2, 2));
        }
        HighSpeed.ArmSnares(a.World, ctx);
        Assert.Equal(walled ? 1 : 2, a.World.Snares!.Snares.Count);
    }

    /// <summary>O cerco salvo com o ajudante a caminho: os dois formatos abrem o mesmo mundo, e ele fecha o lado igual.</summary>
    [Fact]
    public void The_ring_saved_halfway_closes_the_same()
    {
        var a = Arena();
        var at = a.Other.CurrentLocation;
        var friend = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Other.Id && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18 && n.City == a.Hero.City
            && n.Household != a.Other.Household && n.Household != a.Hero.Household);
        a.Other.RewritePersonality(a.Other.Personality with { Conscientiousness = 80, Openness = 80 });
        PsycheMechanic.Experience(a.World, a.Other, LifeEventKind.SawPower, a.Hero.Id.Value, a.World.CurrentDate.TotalHours, 0.5, new LifeEventImpact(60, Fear: 0.2), at);
        a.World.ImportRelationship(new RelationshipKey(a.Other.Id, friend.Id), Relationship.FromAxes(60, 60, 0, 0, 0));
        var ctx = At20(a);
        a.Fast(Fine);
        PlayerControlTests.Place(a.World, a.Other, at);
        LiftedPeople1361Tests.EmptyArms(a, a.Other);
        a.Other.SetHealth(100);
        a.Other.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalHours);
        a.World.SetSnares([new Snare(at.X, at.Y, friend.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 72, null)]);
        HighSpeed.ArmSnares(a.World, ctx);
        a.Fast(500);
        Assert.Single(a.World.Snares!.Snares);
        var json = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        var positional = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(a.World, out _));
        string End(WorldState world)
        {
            for (int i = 0; i < 3000 && world.Snares!.Snares.Count < 2; i++) a.Clock.Tick(world, Fine);
            Assert.Equal(2, world.Snares!.Snares.Count);
            Assert.Equal(4, Math.Max(Math.Abs(world.Snares.Snares[1].X - at.X), Math.Abs(world.Snares.Snares[1].Y - at.Y)));
            return WorldSnapshot.CanonicalHash(world) + WorldSnapshot.VolatileHash(world);
        }
        string unsaved = End(a.World);
        Assert.Equal(unsaved, End(json));
        Assert.Equal(unsaved, End(positional));
    }

    /// <summary>A hora de armar chega com ele acordado onde está.</summary>
    private static PowerArena Evening(PowerArena a)
    {
        var at = a.Other.CurrentLocation;
        do a.Clock.Tick(a.World, WorldMillis.PerHour);
        while (a.World.CurrentDate.TotalHours % a.World.Calendar.HoursPerDay != 20);
        PlayerControlTests.Place(a.World, a.Other, at);
        a.Other.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalHours);
        HighSpeed.ArmSnares(a.World, new LivingWorld.Simulation.Scheduling.TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink));
        return a;
    }
}
