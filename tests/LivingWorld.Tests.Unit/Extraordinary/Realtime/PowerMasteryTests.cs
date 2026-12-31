using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Catalog;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1444: descobriu, controla, domina, mestre: o nível sai dos pontos e do que se viveu, muda o gasto e a recarga, e vale para qualquer pessoa.</summary>
public class PowerMasteryTests
{
    private static readonly string Spark = Power("faisca", "\"combat.beam:luz:40:5\"", costs: "\"energy.spend:20\"",
        extra: "\"Name\": \"Faísca\", \"Energy\": { \"Max\": 1000, \"Start\": 1 }, \"Cast\": { \"CooldownMs\": 1000 }");

    private static string Block(double slip = 0) => "\"Mastery\": " + System.Text.RegularExpressions.Regex.Replace(PowerMasteryLoader.Node().ToJsonString(), "\"SlipPercent\":30", $"\"SlipPercent\":{slip}");

    private static PowerArena Village(double slip = 0, bool player = true, int apart = 2) => Of(3, Spark, "faisca", block: Block(slip), player: player, apart: apart);

    private static void Set(PowerArena a, int points, PowerPath? path, Npc? who = null)
    {
        var state = a.World.CarrierOf((who ?? a.Hero).Id)!;
        a.World.UpsertExtraordinaryCarrier(state with { Runtime = (state.Runtime ?? new()) with { MasteryMilli = points * 1000, Paths = path is null ? null : [path with { PowerId = "faisca", Milli = points * 1000 }], Timers = null } });
    }

    private static readonly string HeldRay = Power("faisca", "\"combat.beam:luz:40:5\"", costs: "\"energy.spend:20\"",
        extra: "\"Energy\": { \"Max\": 1000, \"Start\": 1 }, \"Cast\": { \"DurationMs\": 1000, \"CooldownMs\": 1000, \"Manner\": \"hold\" }");

    private static PowerUseResult Held(PowerArena a, bool on) => a.Service.UsePower(a.World, "alan", "faisca", a.Other.Id.Value, null, null, held: on).Value!;

    /// <summary>#1452: segurar por três durações rende como três usos: gasta, espera e ensina pelo nível daquele poder.</summary>
    [Theory]
    [InlineData("controla", 20, 1000)]
    [InlineData("mestre", 14, 700)]
    public void Holding_the_power_costs_waits_and_teaches_by_its_own_mastery(string level, int spent, int cooldown)
    {
        var a = Of(3, HeldRay, "faisca", block: Block());
        Assert.True(PowerMastery.Begin(a.World, a.Hero.Id, "faisca", level).IsSuccess);
        a.Fast(50);
        double before = a.Energy;
        Held(a, true);
        int one = Path(a)!.Milli;
        for (int i = 0; i < 12; i++)
        {
            a.Fast(250);
            a.Other.SetHealth(100);
            Assert.True(Held(a, true).Applied);
        }
        Assert.Equal(spent * 3, before - a.Energy, 1);
        Assert.True(Path(a)!.Milli > one);
        Held(a, false);
        Assert.Equal(cooldown, PowerCasts.ReadyInMs(a.World, a.State, "power:faisca"));
    }

    /// <summary>#1452: quem ainda não o controla pode perdê-lo no meio: ele para, não fere mais, cansa, assusta e entra em recarga.</summary>
    [Fact]
    public void A_held_power_may_slip_midway()
    {
        var a = Of(3, HeldRay, "faisca", block: Block(100));
        Set(a, 100, new PowerPath { New = false });
        a.Fast(50);
        Assert.True(Held(a, true).Applied);
        Set(a, 0, new PowerPath { New = true });
        a.Fast(500);
        Assert.True(Held(a, true).Applied); // ainda é o primeiro uso
        a.Fast(1000);
        a.Other.SetHealth(100);
        var last = Held(a, true);
        Assert.Equal((false, PowerMastery.SlipReason, 1), (last.Applied, last.Reason, Path(a)!.Scares));
        Assert.True(last.ReadyInMs > 0);
        Assert.Null(a.State.Runtime!.Held);
        Assert.Equal(100, a.Other.Health);
    }

    /// <summary>#1452: a carga que escapou acabou: a próxima se prepara do começo.</summary>
    [Fact]
    public void A_charge_that_slips_is_spent()
    {
        var a = Of(3, HeldRay.Replace("\"Manner\": \"hold\"", "\"WindupMs\": 1500, \"Manner\": \"charge\""), "faisca", block: Block(100));
        Set(a, 0, new PowerPath { New = true });
        a.Fast(50);
        Held(a, true);
        a.Fast(1500);
        Assert.Equal(PowerMastery.SlipReason, Held(a, false).Reason);
        Assert.Null(a.State.Runtime!.Held);
        Assert.Equal((1000, 100), ((int)PowerCasts.ReadyInMs(a.World, a.State, "power:faisca"), a.Other.Health));
    }

    private static PowerPath? Path(PowerArena a, string power = "faisca") => PowerMastery.PathOf(a.State.Runtime, power);

    private static PowerMasteryView View(PowerArena a) => PowerMasteryView.For(a.World, a.Hero)!.Powers.Single();

    private static PowerUseResult Use(PowerArena a) => PowerCommands.Use(a.World, a.Ctx, a.Hero, "faisca", a.Other.Id, null).Value!;

    private static string Level(PowerArena a) => a.World.Extraordinary.Mastery!.Levels[PowerMastery.LevelOf(a.World, a.State, "faisca")].Id;

    [Theory]
    [InlineData(0, 0, 0, "descobriu")]
    [InlineData(50, 0, 0, "descobriu")] // pontos sem ter vivido nada não bastam
    [InlineData(5, 10, 3, "descobriu")] // nem viver sem os pontos
    [InlineData(10, 10, 0, "controla")]
    [InlineData(40, 10, 3, "domina")]
    [InlineData(90, 10, 0, "controla")] // só treinar não basta
    [InlineData(90, 10, 3, "mestre")] // sem professor e sem susto
    public void The_level_needs_both_the_points_and_what_was_lived(int points, int trained, int real, string level)
    {
        var a = Village();
        Set(a, points, new PowerPath { New = true, Train = trained, Real = real });
        Assert.Equal(level, Level(a));
    }

    [Theory]
    [InlineData("controla", 20, 1000)]
    [InlineData("domina", 17, 850)]
    [InlineData("mestre", 14, 700)]
    public void A_higher_level_spends_less_and_comes_back_sooner(string level, int spent, int cooldown)
    {
        var a = Village();
        Assert.True(PowerMastery.Begin(a.World, a.Hero.Id, "faisca", level).IsSuccess);
        double before = a.Energy;
        var used = Use(a);
        Assert.Equal((true, spent, cooldown), (used.Applied, (int)Math.Round(before - a.Energy), (int)used.ReadyInMs));
    }

    [Fact]
    public void The_price_on_the_screen_is_the_price_that_is_charged()
    {
        var a = Village();
        PowerMastery.Begin(a.World, a.Hero.Id, "faisca", "mestre");
        Assert.Equal(["energy.spend:14"], PowersView.Of(a.World, a.Ctx, a.Hero)!.Powers.Single().Costs);
    }

    [Fact]
    public void A_power_that_slips_charges_the_body_does_nothing_and_scares()
    {
        var a = Village(slip: 100);
        Set(a, 0, new PowerPath { New = true });
        double before = a.Energy;
        var used = Use(a);
        Assert.Equal((false, 100, 1), (used.Applied, a.Other.Health, Path(a)!.Scares));
        Assert.True(a.Energy < before - 15);
        Assert.Contains(a.Hero.Psyche!.Memories, m => m.Kind == LifeEventKind.PowerSlipped);
        Assert.True(Path(a)!.Milli > 0); // o susto também ensina
    }

    /// <summary>O que acabaria em queda ou morte nunca escapa: no ar, pendurado, em supervelocidade.</summary>
    [Theory]
    [InlineData(PowerAir.Flight)]
    [InlineData(PowerAir.Climb)]
    [InlineData("running")]
    public void A_power_never_slips_from_someone_who_would_fall(string how)
    {
        var a = Village(slip: 100);
        Set(a, 0, new PowerPath { New = true });
        Assert.Equal(1, Chance(a));
        long now = a.World.CurrentDate.TotalMilliseconds;
        if (how == "running") a.Hero.SetFine(new FinePose(a.Hero.CurrentLocation.X * FinePose.PerCell, a.Hero.CurrentLocation.Y * FinePose.PerCell, 1000, 0, now) { Cmps = 9_000 });
        else a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = a.State.Runtime! with { Air = new PowerAir("faisca", how, now, now, 1_000, 1_000) } });
        Assert.Equal(0, Chance(a));
    }

    private static double Chance(PowerArena a) => PowerMastery.SlipChance(a.World, a.State, PowerEffects.Find(a.World, "faisca")!);

    [Fact]
    public void Slipping_never_runs_the_harm_the_power_declares_for_a_failure()
    {
        var a = Of(3, Power("faisca", "\"combat.beam:luz:40:5\"", costs: "\"energy.spend:20\"", extra: "\"Energy\": { \"Max\": 1000, \"Start\": 1 }, \"FailureModes\": [\"carrier.health:90\"]").Replace("Guaranteed", "ResolutionCheck", StringComparison.Ordinal), "faisca", block: Block(100));
        Set(a, 0, new PowerPath { New = true });
        int health = a.Hero.Health;
        Assert.Equal((PowerMastery.SlipReason, health), (Use(a).Reason, a.Hero.Health));
    }

    /// <summary>O preço no corpo (ferida, idade, saúde do custo) é de quem usou; a quem o poder escapou, só o cansaço.</summary>
    [Theory]
    [InlineData("\"energy.spend:20\"")]
    [InlineData("\"energy.spend:20\", \"carrier.health:8\"")]
    public void Slipping_tires_but_never_hurts_ages_or_kills(string costs)
    {
        const string toll = "\"Toll\": { \"StrainPerUse\": 5, \"CostPercentPerStrain\": 1, \"HealthPerMissing\": 1, \"Harms\": [{ \"Harm\": \"wound:100\" }, { \"Harm\": \"age:3\" }] }";
        var a = Of(3, Power("faisca", "\"combat.beam:luz:40:5\"", costs: costs, extra: "\"Energy\": { \"Max\": 1000, \"Start\": 1 }, " + toll), "faisca", block: Block(100));
        Set(a, 0, new PowerPath { New = true });
        var (health, life) = (a.Hero.Health, a.Hero.LifespanOffsetHours);
        Assert.Equal(PowerMastery.SlipReason, Use(a).Reason);
        Assert.Equal((true, health, life), (a.Hero.IsAlive, a.Hero.Health, a.Hero.LifespanOffsetHours));
        Assert.True(PowerToll.StrainOf(a.World, a.State, PowerEffects.Find(a.World, "faisca")!) > 0);
    }

    /// <summary>Quem já usava o poder num mundo salvo não passa a falhar de repente.</summary>
    [Fact]
    public void Who_already_used_the_power_in_a_saved_world_never_starts_to_slip()
    {
        var a = Village(slip: 100);
        Set(a, 5, null);
        Assert.Equal(0, PowerMastery.SlipChance(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)), a.State, PowerEffects.Find(a.World, "faisca")!));
        Assert.True(Use(a).Applied);
    }

    [Fact]
    public void Whoever_controls_the_power_never_loses_it()
    {
        var a = Village(slip: 100);
        Set(a, 10, new PowerPath { New = true, Train = 10 });
        Assert.True(Use(a).Applied);
    }

    [Fact]
    public void Training_calmly_and_using_it_in_a_fight_are_different_marks_and_the_fight_teaches_more()
    {
        var a = Village();
        Set(a, 0, new PowerPath());
        Use(a);
        int calm = a.State.Runtime!.MasteryMilli;
        Set(a, 0, Path(a));
        a.Hero.SetCombat(new CombatState { AnswersTo = a.Other.Id.Value, AnswersUntilMs = a.World.CurrentDate.TotalMilliseconds + 60_000 });
        Assert.Null(Use(a).Reason);
        Assert.Equal((1, 1, calm * 2), (Path(a)!.Train, Path(a)!.Real, Path(a)!.Milli));
    }

    [Fact]
    public void Rising_a_level_becomes_a_fact_only_once()
    {
        var a = Village();
        Set(a, 30, new PowerPath { New = true, Train = 9 });
        Use(a);
        Set(a, 30, Path(a));
        Use(a);
        Assert.Equal($"{a.Hero.Id.Value}|controla|faisca", Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.PowerMastered).Payload);
    }

    [Fact]
    public void Who_begins_as_a_master_has_the_level_and_none_of_the_marks()
    {
        var a = Village();
        PowerMastery.Begin(a.World, a.Hero.Id, "faisca", "mestre");
        var view = View(a);
        Assert.Equal(("mestre", true, 0), (view.Level, view.Knew, view.Marks.Count(m => m.Done)));
        Assert.DoesNotContain(a.Sink.Events, e => e.Kind == WorldEventKind.PowerMastered);
    }

    // --- mais de um poder ---

    private static readonly string Glow = Power("brilho", "\"combat.beam:luz:40:5\"", costs: "\"energy.spend:20\"", extra: "\"Name\": \"Brilho\"");
    private static readonly string Skin = Power("couro", mode: "Passive", extra: "\"Name\": \"Couro\"");

    private static PowerArena TwoPowers(params string[] more)
    {
        var a = Of(3, string.Join(',', [Spark, .. more]), "faisca", block: Block());
        PowerMastery.Begin(a.World, a.Hero.Id, "faisca", "mestre");
        return a;
    }

    [Fact]
    public void Mastering_one_power_does_not_master_the_next_one()
    {
        var a = TwoPowers(Glow);
        ExtraordinaryStateSystem.Acquire(a.World, a.Ctx, a.Hero, "brilho", "acidente", null);
        Assert.Equal([("brilho", "descobriu"), ("faisca", "mestre")], PowerMasteryView.For(a.World, a.Hero)!.Powers.Select(p => (p.Id, p.Level)).Order());
        var powers = PowersView.Of(a.World, a.Ctx, a.Hero)!.Powers;
        Assert.Equal([("brilho", "energy.spend:20"), ("faisca", "energy.spend:14")], powers.Select(p => (p.Id, p.Costs.Single())).Order());
    }

    [Fact]
    public void Practice_belongs_to_the_power_that_was_used_and_the_reserve_to_the_body()
    {
        var a = Village();
        Set(a, 0, new PowerPath());
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = a.State.Runtime! with { Paths = [new PowerPath { PowerId = "brilho" }, new PowerPath { PowerId = "faisca" }] } });
        Use(a);
        Assert.Equal((0, 0, 1), (Path(a, "brilho")!.Milli, Path(a, "brilho")!.Train, Path(a)!.Train));
        Assert.True(Path(a)!.Milli > 0 && Path(a)!.Milli == a.State.Runtime!.MasteryMilli);
    }

    [Fact]
    public void A_power_that_acts_alone_has_a_name_and_no_level()
    {
        var a = TwoPowers(Skin);
        ExtraordinaryStateSystem.Acquire(a.World, a.Ctx, a.Hero, "couro", "acidente", null);
        var story = PowerMasteryView.For(a.World, a.Hero)!;
        Assert.Equal(("faisca", "Couro"), (story.Powers.Single().Id, story.Alone.Single()));
        Assert.Null(Path(a, "couro"));
    }

    /// <summary>O voo cobra por segundo, não por uso: também se treina, e o mestre se cansa menos no ar.</summary>
    [Theory]
    [InlineData("controla", 10)]
    [InlineData("mestre", 7)]
    public void Flight_is_trained_by_flying_and_a_master_spends_less_in_the_air(string level, double perSecond)
    {
        string fly = AscendMechanic.Key + ":30:10:10";
        var a = Of(3, Power("asa", $"\"{fly}\"", extra: "\"Energy\": { \"Max\": 1000, \"Start\": 1 }"), "asa", block: Block());
        PowerMastery.Begin(a.World, a.Hero.Id, "asa", level);
        int before = Path(a, "asa")!.Milli;
        Assert.Null(PowerCommands.Use(a.World, a.Ctx, a.Hero, "asa", null, null).Value!.Reason);
        Assert.Equal((perSecond, 1), (a.State.Runtime!.Air!.EnergyPerSecond, Path(a, "asa")!.Train));
        Assert.True(Path(a, "asa")!.Milli > before);
    }

    /// <summary>Quem viajou, treinou e voltou não perde o que treinou para a prática mais velha que ficou em casa.</summary>
    [Fact]
    public void What_was_kept_at_home_never_undoes_what_was_learned_away()
    {
        PowerPath home = new() { PowerId = "faisca", New = true, Milli = 12_000, Train = 10, Scares = 1, Told = 1 }, back = new() { PowerId = "faisca", New = true, Milli = 45_000, Train = 8, Real = 3, Told = 2 };
        var expected = home with { Milli = 45_000, Real = 3, Told = 2 };
        Assert.Equal((expected, expected), (PowerMastery.Joined([home], [back])!.Single(), PowerMastery.Joined([back], [home])!.Single()));
    }

    [Fact]
    public void Whoever_was_born_with_the_power_and_loses_it_does_not_come_back_as_a_beginner()
    {
        var a = Village();
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "faisca");
        ExtraordinaryStateSystem.Acquire(a.World, a.Ctx, a.Hero, "faisca", "acidente", null);
        Assert.Equal("controla", Level(a));
    }

    [Fact]
    public void A_world_saved_before_the_levels_never_says_what_did_not_happen()
    {
        var a = Of(3, Spark, "faisca");
        Assert.Equal((false, "", 0), (View(a).Knew, View(a).Text, View(a).Marks.Count));
    }

    [Fact]
    public void Beginning_refuses_a_power_that_acts_alone()
    {
        var a = TwoPowers(Skin);
        ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "couro");
        Assert.False(PowerMastery.Begin(a.World, a.Hero.Id, "couro", "mestre").IsSuccess);
    }

    [Fact]
    public void Beginning_refuses_a_power_the_person_does_not_have()
    {
        var a = Village();
        Assert.False(PowerMastery.Begin(a.World, a.Hero.Id, "outro", "mestre").IsSuccess);
    }

    [Fact]
    public void Beginning_refuses_a_level_that_does_not_exist()
    {
        var a = Village();
        Assert.False(PowerMastery.Begin(a.World, a.Hero.Id, "faisca", "deus").IsSuccess);
    }

    /// <summary>O dado do jogo é a única fonte: os quatro níveis, na ordem, e o mestre alcançável sem professor.</summary>
    [Fact]
    public void The_catalog_names_the_four_levels() =>
        Assert.Equal(["Descobriu", "Controla", "Domina", "Mestre"], PowerMasteryLoader.Default.Levels.Select(l => l.Name));

    [Theory]
    [InlineData("\"From\":40", "\"From\":5", "From")]
    [InlineData("\"Seasoned\":\"controla\"", "\"Seasoned\":\"x\"", "Seasoned")]
    [InlineData("\"Id\":\"scare\"", "\"Id\":\"train\"", "Marks[3].Id")]
    [InlineData("\"PerUse\"", "\"PorUso\"", "PorUso")]
    public void A_wrong_block_is_refused_and_the_error_names_the_field(string from, string to, string field) =>
        Assert.Contains(field, LoadError(Spark, Block().Replace(from, to, StringComparison.Ordinal)));

    [Fact]
    public void A_world_without_the_block_neither_slips_nor_counts_marks()
    {
        var a = Of(3, Spark, "faisca");
        Assert.True(Use(a).Applied);
        Assert.Null(a.State.Runtime?.Paths);
        Assert.DoesNotContain("\"Mastery\"", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
    }

    [Fact]
    public void The_path_survives_the_saved_world_and_the_loss_of_the_power()
    {
        var a = Village();
        Set(a, 12, new PowerPath { New = true, Train = 10, Scares = 1, Told = 1 });
        var path = Path(a);
        var opened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(path, PowerMastery.PathOf(opened.CarrierOf(a.Hero.Id)!.Runtime, "faisca"));
        ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "faisca");
        ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "faisca");
        Assert.Equal(path, Path(a));
    }

    // --- quem ganha no mundo ---

    [Theory]
    [InlineData("acidente", "descobriu")]
    [InlineData("nascenca", "controla")]
    public void Who_just_got_the_power_is_a_beginner_and_who_was_born_with_it_is_not(string origin, string level)
    {
        var v = new GiftVillage();
        string power = v.World.Extraordinary.Enabled ? "" : GiftVillage.Catalog(v.World).First(e => e.Parcel is not null && e.Origins.Contains(origin)).Id;
        var given = v.Give(power, origin);
        Assert.True(given.IsSuccess, given.Error);
        Assert.Equal(level, PowerMasteryView.For(v.World, v.Hero)!.Powers.Single(p => p.Id == power).Level);
    }

    // --- aprender com quem sabe ---

    [Fact]
    public void A_way_to_train_says_the_name_of_the_power_and_never_its_id()
    {
        var a = Of(3, Spark.Replace("\"Name\": \"Faísca\", ", "", StringComparison.Ordinal).Replace("faisca", "disparo-de-brasa", StringComparison.Ordinal), "disparo-de-brasa", block: Block());

        Assert.StartsWith("Usar Bola de energia:", View(a).Training[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 30, true)]
    [InlineData(50, 30, false)]
    public void Losing_control_is_only_offered_as_a_mark_while_it_can_still_happen(int points, double slip, bool shown)
    {
        var a = Village(slip);
        Set(a, points, new PowerPath { New = true, Train = 10, Lessons = 1 });

        Assert.Equal(shown, View(a).Marks.Any(m => m.Id == PowerMarks.Scare));
    }

    [Fact]
    public void The_screen_gets_every_level_in_order_and_where_the_person_is()
    {
        var a = Village();
        Set(a, 50, new PowerPath { New = true, Train = 10, Lessons = 1 });
        var view = View(a);

        Assert.Equal(("Descobriu Controla Domina Mestre", view.Name), (string.Join(' ', view.Levels), view.Levels[view.At]));
    }

    [Fact]
    public void A_child_the_engine_would_refuse_is_not_told_to_train()
    {
        var a = Village();
        var child = a.World.Npcs.First(n => n.IsAlive && PlayerBody.Refusal(a.World, n, ActionType.UsePower) is not null);
        ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, child.Id, "faisca");

        Assert.Equal(["Ainda é cedo para treinar: o corpo precisa crescer primeiro."], PowerMasteryView.For(a.World, child)!.Powers.Single().Training);
    }

    private const string Ask = PowerLessons.Learn + ":faisca";

    private static PowerArena Pair(bool player, int care = 80)
    {
        var a = Village(player: player);
        ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "faisca");
        PowerMastery.Begin(a.World, a.Other.Id, "faisca", "mestre");
        Set(a, 0, new PowerPath { New = true });
        PsycheMechanic.Experience(a.World, a.Hero, LifeEventKind.SawPower, a.Other.Id.Value, a.Ctx.CurrentTick, 1, new LifeEventImpact(60));
        Befriend(a, care);
        return a;
    }

    private static void Befriend(PowerArena a, int care)
    {
        var bond = a.World.GetOrCreateRelationship(new LivingWorld.Domain.Population.Family.RelationshipKey(a.Other.Id, a.Hero.Id), a.Ctx.CurrentTick);
        for (int i = 0; i < 40 && PossessionWill.CareFor(a.World, a.Other, a.Hero) < care && care > 0; i++) bond.ApplyEvent(LivingWorld.Domain.Population.Family.RelationshipEventType.Help, a.World.FamilyRules);
        Assert.Equal(care > 0, PossessionWill.CareFor(a.World, a.Other, a.Hero) >= a.World.Extraordinary.Mastery!.Lesson.MinCare);
    }

    [Fact]
    public void A_friend_who_knows_more_teaches_when_asked()
    {
        var a = Pair(player: true, care: 40);
        Assert.Contains(LifeRequests.WithPerson(a.World, a.Hero, a.Other), u => u.Id == Ask);
        Assert.StartsWith("done", LifeRequests.Do(a.World, a.Ctx, a.Hero, a.Other.Id.Value, Ask).Value, StringComparison.Ordinal);
        Assert.Equal((3_000, 1), (a.State.Runtime!.MasteryMilli, Path(a)!.Lessons));
        Assert.DoesNotContain(LifeRequests.WithPerson(a.World, a.Hero, a.Other), u => u.Id == Ask); // descansa até amanhã
    }

    [Fact]
    public void Nobody_teaches_through_a_body_another_player_controls()
    {
        var a = Pair(player: true);
        a.Other.Incarnate("outro");
        Assert.DoesNotContain(LifeRequests.WithPerson(a.World, a.Hero, a.Other), u => u.Id == Ask);
        Assert.False(LifeRequests.Do(a.World, a.Ctx, a.Hero, a.Other.Id.Value, Ask).IsSuccess);
    }

    [Fact]
    public void A_stranger_who_knows_more_refuses()
    {
        var a = Pair(player: true, care: 0);
        Assert.StartsWith("refused", LifeRequests.Do(a.World, a.Ctx, a.Hero, a.Other.Id.Value, Ask).Value, StringComparison.Ordinal);
        Assert.Equal(0, a.State.Runtime!.MasteryMilli);
    }

    [Fact]
    public void Nobody_is_told_of_a_teacher_they_never_saw()
    {
        var a = Pair(player: true, care: 40);
        a.Hero.SetPsyche(a.Hero.Psyche! with { Memories = [] });
        Assert.DoesNotContain(LifeRequests.WithPerson(a.World, a.Hero, a.Other), u => u.Id == Ask);
        Assert.DoesNotContain(View(a).Training, t => t.Contains("sabe mais do que você", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)] // quem o jogador conduz não faz nada sozinho
    public void Residents_teach_each_other_by_themselves_but_never_the_player(bool player, int lessons)
    {
        var a = Pair(player, care: 40);
        a.Hero.SetCurrentAction(ActionType.Idle, a.Ctx.CurrentTick);
        a.Other.SetCurrentAction(ActionType.Idle, a.Ctx.CurrentTick);
        a.Other.MoveTo(a.Hero.CurrentLocation, a.Ctx.CurrentTick);
        PowerLessons.Hourly(a.World, a.Ctx, a.Hero);
        Assert.Equal(lessons, Path(a)!.Lessons);
    }

    [Fact]
    public void A_child_too_small_to_use_the_power_is_not_taught()
    {
        var a = Pair(player: false, care: 40);
        var child = a.World.Npcs.First(n => n.IsAlive && PlayerBody.Refusal(a.World, n, ActionType.UsePower) is not null);
        ExtraordinaryStateSystem.Acquire(a.World, a.Ctx, child, "faisca", "acidente", null);
        Assert.Empty(PowerLessons.Teachable(a.World, a.Other, child));
        Assert.NotEmpty(PowerLessons.Teachable(a.World, a.Other, a.Hero));
    }

    /// <summary>Uma lição marcada adiante, por quem veio de um universo mais tarde no calendário, não o deixa sem professor por décadas.</summary>
    [Fact]
    public void A_lesson_from_a_later_calendar_does_not_block_the_next()
    {
        var a = Pair(player: true, care: 40);
        Set(a, 0, new PowerPath { New = true, Lessons = 1, LessonTick = a.World.CurrentDate.TotalHours + 400_000 });
        Assert.NotEmpty(PowerLessons.Teachable(a.World, a.Other, a.Hero));
    }

    [Fact]
    public void Residents_stop_the_lessons_when_only_living_is_missing()
    {
        var a = Pair(player: false, care: 40);
        Set(a, 50, new PowerPath { New = true, Lessons = 1 });
        foreach (var npc in new[] { a.Hero, a.Other }) npc.SetCurrentAction(ActionType.Idle, a.Ctx.CurrentTick);
        a.Other.MoveTo(a.Hero.CurrentLocation, a.Ctx.CurrentTick);
        PowerLessons.Hourly(a.World, a.Ctx, a.Hero);
        Assert.Equal(1, Path(a)!.Lessons);
    }

    [Fact]
    public void Another_seed_slips_another_way()
    {
        static string Run(ulong seed)
        {
            var a = Of(seed, Spark, "faisca", block: Block(50));
            var slips = new System.Text.StringBuilder();
            for (int i = 0; i < 24; i++) { Set(a, 0, new PowerPath { New = true }); slips.Append(Use(a).Applied ? '1' : '0'); a.Fast(1_500); }
            return slips.ToString();
        }
        Assert.NotEqual(Run(3), Run(4));
    }

    [Fact]
    public void The_same_seed_slips_the_same_way()
    {
        static string Run()
        {
            var a = Village(slip: 50);
            Set(a, 0, new PowerPath { New = true });
            for (int i = 0; i < 8; i++) { Use(a); a.Fast(1_500); }
            return a.Hash();
        }
        Assert.Equal(Run(), Run());
    }
}
