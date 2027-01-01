using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: levar uma pessoa crescida nos braços custa força, velocidade e fôlego, e quem vai de carona não tem o poder que a protege.</summary>
public class LiftedPeople1361Tests
{
    private static PowerArena Arena(int mps, int strength = 3, string? second = null, LivingWorld.Domain.Objects.ObjectCatalog? objects = null)
    {
        var a = Of(3, Power("corredor", $"\"movement.sprint:{mps}\", \"attribute.strength:{strength}\"", mode: "Passive") + (second is null ? "" : ", " + second), "corredor",
            rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld }, objects: objects);
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        PlayerControlTests.Place(a.World, a.Hero, start);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(start.X + 1, start.Y));
        a.Fast(Fine);
        EmptyArms(a, a.Hero);
        EmptyArms(a, a.Other);
        return a;
    }

    /// <summary>Quem já leva o próprio filho não leva mais ninguém: a cena começa sem criança no colo.</summary>
    internal static void EmptyArms(PowerArena a, Npc npc)
    {
        foreach (long child in npc.Arms?.Children ?? []) a.World.FindNpc(new NpcId(child))?.SetCarriedBy(null);
        npc.SetArms(null);
    }

    private static Result<InteractionResult> Do(PowerArena a, string verb) => a.Service.Interact(a.World, "alan", "person", a.Other.Id.Value, verb);

    private static void Trusts(PowerArena a)
    {
        a.World.ImportRelationship(new RelationshipKey(a.Other.Id, a.Hero.Id), Relationship.FromAxes(60, 60, 0, 0, 0));
    }

    private static double Run(PowerArena a, int steps)
    {
        double top = 0;
        for (int i = 0; i < steps && !Impacts.Down(a.World, a.Hero); i++)
        {
            a.Service.Walk(a.World, "alan", 1000, 0, true);
            a.Clock.Tick(a.World, Fine);
            top = Math.Max(top, HighSpeed.MpsOf(a.World, a.Hero));
        }
        return top;
    }

    [Fact]
    public void Awake_nobody_is_carried_by_a_stranger_and_who_trusts_goes()
    {
        var a = Arena(60);
        Assert.False(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Assert.Null(a.Hero.Arms);
        Trusts(a);
        var taken = Do(a, LiftedPeople.LiftVerb);
        Assert.True(taken.IsSuccess, taken.Error);
        Assert.Equal(a.Other.Id, LiftedPeople.Held(a.World, a.Hero)!.Id);
        Assert.True(Do(a, LiftedPeople.PutVerb).IsSuccess);
        Assert.Null(a.Hero.Arms);
        Assert.Null(a.Other.CarriedBy);
    }

    [Fact]
    public void Only_who_is_unconscious_is_carried_without_being_asked()
    {
        var a = Arena(60);
        a.Other.SetHealth(10); // ferida, e desperta: responde por si
        Assert.False(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        a.Other.SetHealth(100);
        Lies(a, a.Other, 5000, senseless: false); // caída, e desperta
        Assert.False(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Lies(a, a.Other, 5000, senseless: true);
        var taken = Do(a, LiftedPeople.LiftVerb);
        Assert.True(taken.IsSuccess, taken.Error);
    }

    /// <summary>No chão por <paramref name="ms"/>, sem sentidos ou não.</summary>
    private static void Lies(PowerArena a, Npc npc, int ms, bool senseless)
    {
        long now = a.World.CurrentDate.TotalMilliseconds;
        var at = npc.CurrentLocation;
        npc.SetCombat((npc.Combat ?? new CombatState()) with
        {
            Thrown = new ThrownBody(ThrownHow.Fall, Impacts.Rubble, now - 1000, now - 500, now + ms, at.X * 1000 + 500, at.Y * 1000 + 500, []) { Landed = true, Out = senseless },
            HeldUntilMs = now + ms,
            HeldBy = npc.Id.Value,
        });
        a.Ctx.ScheduleEventAtMs(now + ms, ImpactSystem.SystemName, $"up|{npc.Id.Value}|{now - 1000}");
    }

    private static List<WorldEvent> Kidnaps(PowerArena a) => a.Sink.Events.Where(e => e.Kind == LivingWorld.Domain.History.WorldEventKind.Kidnapped).ToList();

    [Fact]
    public void Who_wakes_in_the_arms_of_someone_trusted_stays_and_of_a_stranger_gets_down()
    {
        foreach (bool trusts in (bool[])[true, false])
        {
            var a = Arena(60);
            if (trusts) Trusts(a);
            Lies(a, a.Other, 2000, senseless: true);
            Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
            a.Fast(1500);
            Assert.NotNull(LiftedPeople.Held(a.World, a.Hero));
            a.Fast(28_000);
            Assert.Equal(trusts, LiftedPeople.Held(a.World, a.Hero) is not null);
            Assert.Equal(trusts ? a.Hero.Id.Value : null, a.Other.CarriedBy);
            Assert.Empty(Kidnaps(a));
        }
    }

    [Fact]
    public void Who_is_put_down_inside_a_house_stands_in_the_room_beside_who_carried_them()
    {
        var a = Arena(60, objects: LivingWorld.Tests.Unit.Objects.ObjectCatalogTests.SampleCatalog());
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var house = Raise(a, new CellCoord(at.X + 4, at.Y), 7, 7, 1);
        var middle = new CellCoord(at.X + 7, at.Y + 3);
        Place(a.World, a.Hero, middle); // quem é jogado anda pela casa por célula, sem Interior
        Place(a.World, a.Other, middle);
        a.Fast(0);
        Lies(a, a.Other, 60_000, senseless: true);
        Assert.Equal(house.Id.Value, PlayerGround.InsideBuilding(a.World, a.Hero));
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        a.Fast(500);
        Assert.True(Do(a, LiftedPeople.PutVerb).IsSuccess);
        Assert.Null(a.Other.CarriedBy);
        Assert.Equal(house.Id, a.Other.Interior?.Building);
        CellCoord held = PlayerGround.PoseOf(a.World, a.Other), by = PlayerGround.PoseOf(a.World, a.Hero);
        Assert.Equal(1, Math.Max(Math.Abs(held.X - by.X), Math.Abs(held.Y - by.Y)));
        a.Fast(3000);
        Assert.Equal(held, PlayerGround.PoseOf(a.World, a.Other)); // fica ali um instante: não aparece do outro lado da casa
    }

    /// <summary>#1367: onde o dado põe idade mínima na posse, levar quem não a tem é «levou à força», nunca «para ficar com a pessoa» (aqui a idade pedida passa da dos dois).</summary>
    [Theory]
    [InlineData(0, "posse")]
    [InlineData(200, "a-forca")]
    public void Not_letting_go_of_who_asked_to_get_down_is_kidnapping(int possessionFrom, string motive)
    {
        var a = Arena(60);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default with { Kidnapping = new() { PossessionMinVictimAgeYears = possessionFrom } });
        Lies(a, a.Other, 1000, senseless: true);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        for (int i = 0; i < 600; i++)
        {
            a.Service.Walk(a.World, "alan", i / 40 % 2 == 0 ? 1000 : -1000, 0);
            a.Clock.Tick(a.World, Fine);
            if (i == 150) { Assert.NotNull(a.Hero.Arms!.AskedDownMs); Assert.Empty(Kidnaps(a)); }
        }
        Assert.StartsWith($"{a.Hero.Id.Value}|{a.Other.Id.Value}|{motive}|", Assert.Single(Kidnaps(a)).Payload);
        Assert.Contains(a.Other.Psyche!.Memories, m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.Kidnapped && m.Other == a.Hero.Id.Value);
        a.Service.Walk(a.World, "alan", 0, 0);
        a.Fast(3000);
        Assert.Null(a.Hero.Arms);
    }

    [Fact]
    public void The_body_of_another_player_goes_only_with_that_player_s_yes()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        Lies(a, a.Other, 4000, senseless: true); // nem caído: quem o joga está ali
        var asked = Do(a, LiftedPeople.LiftVerb);
        Assert.True(asked.IsSuccess, asked.Error);
        Assert.NotNull(asked.Value!.Note);
        Assert.Null(a.Hero.Arms);
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.World.Lifts!.Asks, opened.Lifts!.Asks);
        var yes = a.Service.Interact(a.World, "bia", "person", a.Hero.Id.Value, LiftedPeople.LetVerb);
        Assert.True(yes.IsSuccess, yes.Error);
        Assert.Equal(a.Other.Id, LiftedPeople.Held(a.World, a.Hero)?.Id);
        Assert.Null(a.World.Lifts);
        a.Fast(5000); // voltou a si: continua onde disse que ia, até pedir para descer
        Assert.NotNull(a.Hero.Arms);
        var down = a.Service.Interact(a.World, "bia", "person", a.Hero.Id.Value, LiftedPeople.DownVerb);
        Assert.True(down.IsSuccess, down.Error);
        Assert.Null(a.Hero.Arms);
    }

    [Fact]
    public void Who_is_hungry_in_the_arms_asks_to_get_down()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        a.Other.SetBuiltinNeedAtMs("hunger", 1, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(2000);
        Assert.Null(a.Hero.Arms);
    }

    [Fact]
    public void Let_go_up_high_she_falls_and_whoever_let_go_answers()
    {
        var a = Arena(60);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new LivingWorld.Domain.Extraordinary.PowerAir("corredor", LivingWorld.Domain.Extraordinary.PowerAir.Flight, now, now, 800, 800) { ClimbMps = 10 } } });
        LiftedPeople.PutDown(a.World, a.Hero, a.Ctx);
        Assert.Null(a.Hero.Arms);
        Assert.Equal((Impacts.Dropped, a.Hero.Id.Value), (a.Other.Combat?.Thrown?.Cause, a.Other.Combat?.Thrown?.By));
        Assert.True(a.Other.Combat!.Thrown!.FromCm >= 700);
        a.Fast(4000);
        Assert.True(a.Other.Health < 90, $"{a.Other.Health}");
        Assert.Contains(a.Sink.Events, e => e.Kind is LivingWorld.Domain.History.WorldEventKind.Assault or LivingWorld.Domain.History.WorldEventKind.Homicide && e.Payload.Contains($"{a.Hero.Id.Value}"));
    }

    [Fact]
    public void The_law_takes_her_out_of_the_arms()
    {
        var a = Arena(60);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default with { Court = new LivingWorld.Domain.Crime.CourtRules() });
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Assert.True(LivingWorld.Simulation.Crime.CourtCustody.Arrest(a.World, a.Ctx, a.Other, 1, "furto", "guarda"));
        Assert.Null(a.Hero.Arms);
        Assert.Null(a.Other.CarriedBy);
    }

    [Fact]
    public void Who_resists_the_blow_resists_the_wind_and_a_child_stands_less_than_an_adult()
    {
        var a = Arena(300, strength: 10);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Assert.Equal((LiftedPeople.GentleG, LiftedPeople.WindMps), (LiftedPeople.GentleOf(a.World, a.Hero), LiftedPeople.WindOf(a.World, a.Hero)));
        LiftedPeople.PutDown(a.World, a.Hero);
        var child = a.World.Npcs.Where(n => n.IsAlive && n.CarriedBy is null).MinBy(n => n.AgeYears(a.World.CurrentDate))!;
        Assert.True(child.AgeYears(a.World.CurrentDate) < 12);
        PlayerControlTests.Place(a.World, child, a.Hero.CurrentLocation);
        a.Hero.SetArms(new ArmsLoad([child.Id.Value], 9000));
        child.SetCarriedBy(a.Hero.Id.Value);
        double wind = LiftedPeople.WindOf(a.World, a.Hero)!.Value;
        Assert.True(wind < LiftedPeople.WindMps && LiftedPeople.GentleOf(a.World, a.Hero) < LiftedPeople.GentleG);
        double before = child.Health;
        LiftedPeople.Buffeted(a.World, a.Ctx, a.Hero, wind * 1.3, 1000);
        Assert.True(child.Health < before);

        var b = Arena(300, strength: 10, second: Power("casca", "\"combat.resist:impact:100\"", mode: "Passive"));
        Trusts(b);
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(b.World, b.Ctx, b.Other.Id, "casca").IsSuccess);
        Assert.True(Do(b, LiftedPeople.LiftVerb).IsSuccess);
        LiftedPeople.Buffeted(b.World, b.Ctx, b.Hero, 280, 1000);
        Assert.Equal(100, b.Other.Health);
    }

    [Fact]
    public void The_saved_world_with_someone_in_the_arms_goes_on_the_same()
    {
        var a = Arena(60);
        Lies(a, a.Other, 2000, senseless: true);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        a.Fast(1000);
        var json = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        var positional = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(a.World, out _));
        string End(WorldState world)
        {
            for (int i = 0; i < 100; i++) a.Clock.Tick(world, Fine);
            Assert.Null(world.FindNpc(a.Hero.Id)!.Arms); // acordou nos braços de um estranho, e desceu
            return WorldSnapshot.CanonicalHash(world) + WorldSnapshot.VolatileHash(world);
        }
        string unsaved = End(a.World);
        Assert.Equal(unsaved, End(json));
        Assert.Equal(unsaved, End(positional));
    }

    [Fact]
    public void Only_who_is_strong_enough_lifts()
    {
        var a = Arena(60);
        var heavy = a.World.Npcs.Where(n => n.IsAlive).MaxBy(n => n.Weight)!;
        var small = a.World.Npcs.Where(n => n.IsAlive && n.Arms is null && n.AgeYears(a.World.CurrentDate) is >= 6 and < 12).MinBy(n => n.MuscleMass)!;
        Assert.False(LiftedPeople.Offered(a.World, small, heavy));
        Assert.True(LiftedPeople.MostKg(a.World, a.Hero) > LiftedPeople.MostKg(a.World, small));
    }

    [Fact]
    public void The_weight_slows_him_tires_him_and_the_carried_one_goes_along()
    {
        var alone = Arena(60);
        PlayerControlTests.Place(alone.World, alone.Other, new CellCoord(1, 1)); // ninguém no meio da pista
        double free = Run(alone, 60);
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Assert.InRange(LiftedPeople.Toil(a.World, a.Hero), 1.3, 3);
        double loaded = Run(a, 60);
        Assert.InRange(loaded, free * 0.5, free * 0.95);
        Assert.Equal(PlayerGround.PoseOf(a.World, a.Hero), PlayerGround.PoseOf(a.World, a.Other));
        Assert.Equal(100, a.Other.Health);
    }

    [Fact]
    public void Faster_than_a_body_stands_the_wind_hurts_only_the_one_without_the_power()
    {
        var a = Arena(300, strength: 10);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        a.Hero.SetFine(PlayerWalk.FineOf(a.World, a.Hero, a.World.CurrentDate.TotalMilliseconds) with { HeadingX = 1000, Run = true, Cmps = 24000, AtMs = a.World.CurrentDate.TotalMilliseconds, CmdMs = a.World.CurrentDate.TotalMilliseconds });
        for (int i = 0; i < 21; i++)
        {
            LiftedPeople.Rode(a.World, a.Ctx, a.Hero, 240, Fine);
            a.Clock.Tick(a.World, Fine);
        }
        Assert.InRange(a.Other.Health, 1, 90);
        Assert.Equal(100, a.Hero.Health);
    }

    [Fact]
    public void In_a_fall_both_are_hurt_and_he_drops_who_he_carries()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        HighSpeed.Slip(a.World, a.Ctx, a.Hero, 1000, 0, 30);
        a.Fast(8000);
        Assert.Null(a.Hero.Arms);
        Assert.Null(a.Other.CarriedBy);
        Assert.True(a.Other.Health < 100, $"{a.Other.Health}");
    }

    [Fact]
    public void Whoever_he_carries_survives_the_save()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.True(back.FindNpc(a.Hero.Id)!.Arms!.Lifted);
        Assert.Equal(a.Other.Id, LiftedPeople.Held(back, back.FindNpc(a.Hero.Id)!)!.Id);
    }

    /// <summary>O corpo que "bia" joga, nos braços de quem "alan" joga, com o sim dela.</summary>
    private static PowerArena BiaInArms()
    {
        var a = Arena(60);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Trusts(a);
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        var yes = a.Service.Interact(a.World, "bia", "person", a.Hero.Id.Value, LiftedPeople.LetVerb);
        Assert.True(yes.IsSuccess, yes.Error);
        return a;
    }

    [Fact]
    public void Walking_in_the_arms_of_someone_standing_is_getting_down()
    {
        var a = BiaInArms();
        a.Service.Walk(a.World, "bia", 0, 0); // só pergunta a pose
        Assert.NotNull(a.Hero.Arms);
        Assert.True(a.Service.Walk(a.World, "bia", 0, 1000).IsSuccess);
        Assert.Null(a.Hero.Arms);
        Assert.Null(a.Other.CarriedBy);
        var stood = PlayerGround.PoseOf(a.World, a.Other);
        for (int i = 0; i < 80; i++)
        {
            a.Service.Walk(a.World, "bia", 0, 1000);
            a.Clock.Tick(a.World, Fine);
        }
        Assert.True(PlayerGround.PoseOf(a.World, a.Other).Y > stood.Y);
    }

    [Fact]
    public void Walking_in_the_arms_of_who_does_not_stop_moves_nobody_and_starts_the_clock()
    {
        var a = BiaInArms();
        for (int i = 0; i < 600; i++)
        {
            a.Service.Walk(a.World, "alan", i / 40 % 2 == 0 ? 1000 : -1000, 0);
            a.Service.Walk(a.World, "bia", 0, 1000);
            a.Clock.Tick(a.World, Fine);
            Assert.Equal(PlayerGround.PoseOf(a.World, a.Hero), PlayerGround.PoseOf(a.World, a.Other));
            if (i == 150) { Assert.NotNull(a.Hero.Arms!.AskedDownMs); Assert.Empty(Kidnaps(a)); }
        }
        Assert.Equal(a.Other.Id, LiftedPeople.Held(a.World, a.Hero)?.Id);
        Assert.Single(Kidnaps(a));
    }

    [Fact]
    public void In_the_arms_whatever_needs_the_feet_waits_for_the_ground()
    {
        var a = BiaInArms();
        Assert.Contains("nos braços", a.Service.Jump(a.World, "bia").Error);
        Assert.Contains("nos braços", a.Service.Go(a.World, "bia", 1, 1, null, null, null).Error);
        Assert.Contains("nos braços", a.Service.Move(a.World, "bia", 0, 1).Error);
        Assert.Contains("nos braços", a.Service.Act(a.World, "bia", LivingWorld.Domain.Behavior.ActionType.Eat).Error);
        Assert.Contains("nos braços", a.Service.Interact(a.World, "bia", "item", 1, "take").Error);
        Assert.DoesNotContain("nos braços", a.Service.Guard(a.World, "bia", CombatGuard.Block).Error ?? "");
        Assert.NotNull(a.Hero.Arms);
    }

    [Fact]
    public void Held_means_in_the_same_place()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(1, 1));
        Assert.Null(LiftedPeople.Held(a.World, a.Hero));
        Assert.Null(LiftedPeople.BearerOf(a.World, a.Other));
        Run(a, 60);
        Assert.Null(a.Other.CarriedBy); // o vínculo se desfaz, e ninguém é puxado de volta
        Assert.NotEqual(PlayerGround.PoseOf(a.World, a.Hero), PlayerGround.PoseOf(a.World, a.Other));
    }

    private static void Up(PowerArena a, int cm)
    {
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new LivingWorld.Domain.Extraordinary.PowerAir("corredor", LivingWorld.Domain.Extraordinary.PowerAir.Flight, now, now, cm, cm) { ClimbMps = 10 } } });
    }

    [Fact]
    public void Who_dies_flying_lets_her_fall_and_nobody_answers_for_it()
    {
        var a = Arena(60);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Up(a, 1500);
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(a.World, a.Ctx, a.Hero, LivingWorld.Domain.History.WorldEventKind.Death);
        Assert.Null(a.Other.CarriedBy);
        Assert.Equal((Impacts.Dropped, (long?)null), (a.Other.Combat?.Thrown?.Cause, a.Other.Combat?.Thrown?.By));
        Assert.True(a.Other.Combat!.Thrown!.FromCm >= 1400);
        a.Fast(5000);
        Assert.True(!a.Other.IsAlive || a.Other.Health < 70, $"{a.Other.Health}");
        Assert.DoesNotContain(a.Sink.Events, e => e.Kind is LivingWorld.Domain.History.WorldEventKind.Assault or LivingWorld.Domain.History.WorldEventKind.Homicide);
    }

    [Fact]
    public void Who_decides_to_do_something_else_up_high_lets_her_fall()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        Up(a, 1500);
        a.Hero.SetCurrentAction(LivingWorld.Domain.Behavior.ActionType.Work, a.World.CurrentDate.TotalHours);
        LivingWorld.Simulation.Population.Family.ChildCare.OnDecided(a.World, a.Ctx, a.Hero);
        Assert.Null(a.Hero.Arms);
        Assert.True(a.Other.Combat?.Thrown?.FromCm >= 1400);
    }

    [Fact]
    public void A_question_nobody_answered_leaves_the_world_and_another_does_not_erase_it()
    {
        var a = Arena(60);
        Trusts(a);
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        var third = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Arms is null && n.CarriedBy is null).MaxBy(n => n.MuscleMass)!;
        PlayerControlTests.Place(a.World, third, a.Hero.CurrentLocation);
        var second = LiftedPeople.Ask(a.World, a.Ctx, third, a.Other);
        Assert.True(second.IsSuccess, second.Error);
        Assert.True(LiftedPeople.Asked(a.World, a.Hero, a.Other) && LiftedPeople.Asked(a.World, third, a.Other));
        a.Fast(31_000);
        Assert.Null(a.World.Lifts);
    }

    [Fact]
    public void On_a_roof_with_no_way_down_the_clock_waits()
    {
        var a = Arena(60);
        a.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Lies(a, a.Other, 1000, senseless: true);
        Assert.True(Do(a, LiftedPeople.LiftVerb).IsSuccess);
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var house = Raise(a, new CellCoord(at.X - 1, at.Y - 1), 5, 5, 1);
        long now = a.World.CurrentDate.TotalMilliseconds;
        int top = (int)Math.Round(LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.HeightM(house) * 100);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new LivingWorld.Domain.Extraordinary.PowerAir("corredor", LivingWorld.Domain.Extraordinary.PowerAir.Climb, now, now, top, top) { ClimbMps = 10, AnchorBuilding = house.Id.Value } } });
        Assert.True(LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.OnRoof(a.World, a.Hero));
        a.Fast(20_000);
        Assert.NotNull(a.Hero.Arms?.AskedDownMs);
        Assert.Empty(Kidnaps(a));
    }
}
