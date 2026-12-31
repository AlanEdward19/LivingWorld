using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1158: o que o preço no corpo toca em volta: quem morre no meio da própria reação, danos somados, a confirmação que envelheceu, quem volta da
/// morte ferido e quem sara longe dos poderes.</summary>
public class PowerTollEdgeTests
{
    private static string Taxed(string toll, string effects = "\"attribute.strength:1\"", string id = "dom", string mode = "Active") =>
        Power(id, effects, mode, extra: $"\"Toll\": {{ {toll} }}");

    private static PowerPriceView PriceIn(PowerArena a, string id = "dom") => PowersView.Of(a.World, a.Ctx, a.Hero).Powers.Single(p => p.Id == id).Price!;

    // --- 1: morrer ao fugir ---

    [Fact]
    public void Who_dies_of_the_power_it_flees_with_does_nothing_more()
    {
        int died = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var a = Of(seed, Taxed("\"Harms\": [{ \"Harm\": \"wound:100\", \"Chance\": 0.5 }]", "\"movement.leap:20:4\""), "dom", apart: 1, player: false, history: HistoryRules.Default);
            a.Fast(0);
            a.Hero.RewritePersonality(Personality.Create(90, 50, 50, 0, 50, 50, 50, 50, 50, 60).Value!);
            a.Hero.SetHealth(12);
            a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id)) // todos acudiriam
            {
                var tie = a.World.GetOrCreateRelationship(new(other.Id, a.Hero.Id), a.Ctx.CurrentTick);
                tie.Shift(Domain.Population.Family.RelationshipAxis.Affection, 100);
                tie.Shift(Domain.Population.Family.RelationshipAxis.Trust, 100);
            }
            var here = PlayerGround.PoseOf(a.World, a.Hero);
            var reaction = PlayerCombat.React(a.World, a.Ctx, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds);
            if (a.Hero.IsAlive) continue;
            died++;
            Assert.Equal(CombatReaction.Flee, reaction); // não chega a pedir ajuda
            Assert.Equal(here, a.Hero.Fine is null ? a.Hero.CurrentLocation : PlayerGround.PoseOf(a.World, a.Hero));
            Assert.DoesNotContain(a.World.Npcs, n => n.Combat is { RetaliateAtMs: > 0 } && n.Id != a.Hero.Id);
        }
        Assert.True(died >= 3, $"{died} morreram ao fugir");
    }

    // --- 2: a chance conta os danos somados ---

    [Theory]
    [InlineData("{ \"Harm\": \"wound:30\" }, { \"Harm\": \"wound:30\" }", 100)]
    [InlineData("{ \"Harm\": \"wound:30\", \"Chance\": 0.5 }, { \"Harm\": \"wound:30\", \"Chance\": 0.4 }", 20)]
    [InlineData("{ \"Harm\": \"wound:30\", \"Chance\": 0.5 }, { \"Harm\": \"wound:45\", \"Chance\": 0.2 }", 10)]
    [InlineData("{ \"Harm\": \"health:70\" }, { \"Harm\": \"wound:30\", \"Chance\": 0.3 }", 30)] // sobra 30 de saúde máxima, e a ferida tira 30
    [InlineData("{ \"Harm\": \"health:20\" }, { \"Harm\": \"wound:30\" }, { \"Harm\": \"sight:50\" }", 0)]
    public void The_chance_of_dying_is_that_of_the_harms_together(string harms, double percent)
    {
        var a = Of(3, Taxed($"\"Harms\": [{harms}]"), "dom");
        a.Hero.SetHealth(50);
        Assert.Equal(percent, PriceIn(a).DeathPercent);
    }

    [Fact]
    public void The_chance_shown_is_the_one_that_happens()
    {
        const string harms = "\"Harms\": [{ \"Harm\": \"wound:20\", \"Chance\": 0.6 }, { \"Harm\": \"health:60\", \"Chance\": 0.5 }, { \"Harm\": \"wound:25\", \"Chance\": 0.7 }]";
        const int uses = 600;
        var a = Of(3, Taxed(harms), "dom");
        int died = 0;
        for (int i = 0; i < uses; i++)
        {
            a.Hero.SetHarms(null);
            a.Hero.SetHealth(50);
            Assert.Equal(21, PriceIn(a).DeathPercent);
            Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "dom", null, null).IsSuccess);
            if (a.Hero.IsAlive) continue;
            died++;
            a.Hero.Revive(a.World.CurrentDate, 50);
        }
        Assert.InRange(100.0 * died / uses, 16, 26);
    }

    [Fact]
    public void Too_many_harms_are_refused_naming_the_field()
    {
        string Many(int count) => Taxed($"\"Harms\": [{string.Join(", ", Enumerable.Repeat("{ \"Harm\": \"wound:1\", \"Chance\": 0.5 }", count))}]");
        Assert.Contains("Toll.Harms: no máximo 12", LoadError(Many(13)), StringComparison.Ordinal);
        Assert.Equal(12, Load(Many(12)).Descriptors.Single().Toll!.Harms.Count);
    }

    // --- 6: o risco que o jogador leu ---

    [Fact]
    public void The_use_is_refused_when_the_risk_grew_since_it_was_read()
    {
        var a = Of(3, Taxed("\"Harms\": [{ \"Harm\": \"wound:40\", \"Chance\": 0.25 }]"), "dom");
        a.Hero.SetHealth(80);
        double read = PriceIn(a).DeathPercent;
        Assert.Equal(0, read);
        a.Hero.SetHealth(30); // apanhou depois de ler
        string before = a.Hash();
        var refused = a.Service.UsePower(a.World, "alan", "dom", null, null, null, seenDeathPercent: read);
        Assert.StartsWith("conflict: seenDeathPercent: o risco de morrer subiu para 25%", refused.Error, StringComparison.Ordinal);
        Assert.Equal(before, a.Hash()); // nada foi cobrado nem registrado
        Assert.StartsWith("seenDeathPercent", a.Service.UsePower(a.World, "alan", "dom", null, null, null, seenDeathPercent: 101).Error, StringComparison.Ordinal);
        Assert.True(a.Service.UsePower(a.World, "alan", "dom", null, null, null, seenDeathPercent: 25).IsSuccess);
    }

    [Fact]
    public void The_form_is_refused_when_the_risk_grew_since_it_was_read()
    {
        var a = Of(3, Power("dom", "\"attribute.strength:1\"", extra: "\"Toll\": { \"Harms\": [{ \"Harm\": \"wound:40\" }] }, \"Forms\": [{ \"Id\": \"brasa\" }]"), "dom");
        a.Hero.SetHealth(30);
        Assert.StartsWith("conflict: seenDeathPercent", a.Service.Form(a.World, "alan", "brasa", seenDeathPercent: 0).Error, StringComparison.Ordinal);
        Assert.True(a.Service.Form(a.World, "alan", "brasa", seenDeathPercent: 100).IsSuccess);
        Assert.False(a.Hero.IsAlive);
    }

    // --- 7: voltar da morte ---

    [Fact]
    public void Who_comes_back_keeps_healing_at_the_pace_of_each_harm()
    {
        var a = Of(3, Taxed("\"StrainPerUse\": 1"), "dom", player: false);
        a.Hero.SetHarms([new BodyHarm(BodyHarm.Health, 60_000) { HealMilli = 6_000 }, new BodyHarm(BodyHarm.Health, 20_000), new BodyHarm(BodyHarm.Sight, 10_000) { HealMilli = 500 }]);
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(a.World, a.Ctx, a.Hero, WorldEventKind.Death);
        a.Hero.Revive(a.World.CurrentDate, 40);
        Assert.Equal((40, 40), (a.Hero.Health, a.Hero.HealthCeiling()));
        Assert.Equal([(BodyHarm.Health, 45_000, 6_000), (BodyHarm.Health, 15_000, 0), (BodyHarm.Sight, 10_000, 500)], a.Hero.Harms!.Select(h => (h.Kind, h.LostMilli, h.HealMilli)));
    }

    // --- 8: o passivo que mata ---

    [Fact]
    public void After_a_passive_power_kills_the_others_do_not_act()
    {
        var a = Of(3, $"{Taxed("\"Harms\": [{ \"Harm\": \"wound:100\" }]", mode: "Passive")}, {Taxed("\"StrainPerUse\": 1", id: "outro", mode: "Passive")}", "dom", player: false);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "outro").IsSuccess);
        a.Sink.Events.Clear();
        new ExtraordinaryPassiveTickSystem().Tick(a.World, a.Ctx);
        Assert.False(a.Hero.IsAlive);
        Assert.DoesNotContain(a.Sink.Events, e => e.Payload.Contains("|outro|", StringComparison.Ordinal));
    }

    // --- 4: a travessia de quem o preço matou ---

    [Fact]
    public void Who_the_price_kills_does_not_roll_the_crossing()
    {
        var a = Of(3, Taxed("\"Harms\": [{ \"Harm\": \"wound:100\" }]", "\"multiverse.cross\""), "dom", player: false);
        a.World.UseMultiverse(new MultiverseRules());
        long number = a.World.Multiverse!.NextCrossing;
        var used = new CrossingMeans("dom", null, null).Begin(a.World, a.Ctx, a.Hero, null, null, null);
        Assert.False(a.Hero.IsAlive);
        Assert.False(used.IsSuccess);
        Assert.Contains("npcId", used.Error, StringComparison.Ordinal);
        Assert.Equal(number, a.World.Multiverse.NextCrossing);
        Assert.Empty(a.World.Multiverse.Requests); // nenhum pedido fica no nome do morto
    }

    // --- 10: já voa ou escala por ele ---

    [Fact]
    public void Steering_a_flight_already_paid_shows_no_price()
    {
        var a = Of(3, Taxed("\"WearPerDay\": 0.5, \"Harms\": [{ \"Harm\": \"wound:10\" }]", "\"movement.ascend:12:6\""), "dom");
        a.Fast(0);
        Assert.True(PriceIn(a).Dangerous);
        Assert.True(a.Service.UsePower(a.World, "alan", "dom", null, null, null, 10).IsSuccess);
        int health = a.Hero.Health;
        var up = PriceIn(a);
        Assert.Equal((false, 0, 0.0, 0.5), (up.Dangerous, up.Harms.Count, up.DeathPercent, up.WearPerDay));
        Assert.True(a.Service.UsePower(a.World, "alan", "dom", null, null, null, 6).IsSuccess);
        Assert.Equal(health, a.Hero.Health);
    }

    // --- 11: sarar longe dos poderes ---

    [Fact]
    public void What_heals_goes_on_healing_in_a_world_without_powers()
    {
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(3);
        Assert.False(world.Extraordinary.Enabled);
        var cared = world.Npcs.First(n => n.IsAlive && SickBehavior.ChooseCaregiver(world, world.DiseaseRules, n, 0) is not null);
        cared.SetHarms([new BodyHarm(BodyHarm.Sight, 30_000) { HealMilli = 3_000 }, new BodyHarm(BodyHarm.Hearing, 20_000)]);
        clock.Run(world, 5 * world.Calendar.HoursPerDay);
        Assert.InRange(cared.Left(BodyHarm.Sight), 80, 99);
        Assert.Equal(80, cared.Left(BodyHarm.Hearing));
    }
}
