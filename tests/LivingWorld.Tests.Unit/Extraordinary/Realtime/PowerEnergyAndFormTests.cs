using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: energia (gasto, fontes, carga, domínio) e formas (troca, prazo, recarga, perda, aprendizado) descritas só por dado.</summary>
public class PowerEnergyAndFormTests
{
    private const string Reserve = "\"Energy\": { \"Max\": 100, \"Start\": 0.5, \"Regen\": [\"base:36\"], \"ChargePerSecond\": 10, \"MasteryPerUse\": 10, \"MasteryPerChargeSecond\": 1, \"MasteryScale\": 1 }";

    private static readonly string Spark = Power("faisca", "\"npc.hunger:1\"", costs: "\"energy.spend:20\"",
        extra: Reserve + ", \"Cast\": { \"EffectId\": \"efeito-a\", \"DurationMs\": 400, \"CooldownMs\": 1000 }");

    private static string Shaped(string formExtra = "", string energy = Reserve) => Power("brasa", "\"attribute.strength:1\"", extra: energy + """
        , "Forms": [ { "Id": "maior", "Effects": ["attribute.strength:3", "movement.speed-multiplier:2"], "Powers": ["sopro"], "Scale": 1.5, "EnergyFactor": 2,
          "Costs": ["energy.spend:10"], "DrainPerSecond": 1, "DurationMs": 5000, "CooldownMs": 2000, "EffectId": "aura-a"
        """ + (formExtra.Length > 0 ? ", " + formExtra : "") + " } ]") + "," + Power("sopro", "\"npc.hunger:1\"");

    [Fact]
    public void Energy_is_spent_by_use_recovers_by_the_source_and_grows_with_mastery()
    {
        var a = Of(3, Spark, "faisca");
        Assert.Equal(50, a.Energy, 1);
        Assert.True(a.Service.UsePower(a.World, "alan", "faisca", null, null, null).Value!.Applied);
        Assert.Equal(110, PowerEnergy.MaxMilli(a.World, a.State) / 1000.0, 1); // dez pontos de domínio: a reserva cresce 10%
        Assert.Equal(30, a.Energy, 1);
        a.Fast(10_000);
        Assert.Equal(30.1, a.Energy, 1); // 36 por hora = 0,1 em 10 s
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Any_use_that_spends_the_reserve_teaches_even_when_another_power_brings_it(bool player)
    {
        const string well = "\"Energy\": { \"Max\": 100, \"Start\": 1, \"MasteryPerUse\": 10 }";
        string all = string.Join(",", Power("fonte", mode: "Passive", extra: well), Power("golpe", "\"npc.hunger:1\"", costs: "\"energy.spend:20\""),
            Power("gratis", "\"npc.hunger:1\""), Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10:2\""));
        var a = Of(3, all, "fonte", player: player);
        foreach (string id in new[] { "golpe", "gratis", "asas" }) Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, id).IsSuccess);
        foreach (var (id, height, mastery) in new[] { ("gratis", (double?)null, 0), ("golpe", null, 10_000), ("gratis", null, 10_000), ("asas", 5, 20_000), ("gratis", null, 20_000) })
        {
            Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, id, null, null, height).Value!.Applied);
            Assert.Equal((id, mastery), (id, a.State.Runtime?.MasteryMilli ?? 0));
        }
    }

    [Fact]
    public void What_the_used_power_says_it_teaches_counts_even_when_the_larger_reserve_teaches_nothing()
    {
        var a = Of(3, Power("corpo", mode: "Passive", extra: "\"Energy\": { \"Max\": 200 }") + ","
            + Power("golpe", "\"npc.hunger:1\"", costs: "\"energy.spend:20\"", extra: "\"Energy\": { \"Max\": 100, \"MasteryPerUse\": 3 }"), "corpo");
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "golpe").IsSuccess);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "golpe", null, null).Value!.Applied);
        Assert.Equal(3000, a.State.Runtime!.MasteryMilli);
    }

    [Fact]
    public void A_passive_power_teaches_nothing_by_being_on_not_even_when_it_spends()
    {
        var a = Of(3, Power("aura", "\"npc.hunger:1\"", mode: "Passive", costs: "\"energy.spend:1\"", extra: "\"Energy\": { \"Max\": 100, \"Start\": 0.5, \"Regen\": [\"base:5\"], \"MasteryPerUse\": 1 }"), "aura", player: false);
        a.Clock.Run(a.World, 24 * 30);
        Assert.True(a.State.UseCount > 0); // agiu de hora em hora
        Assert.Equal(0, a.State.Runtime?.MasteryMilli ?? 0);
    }

    [Fact]
    public void Use_has_a_cooldown_and_shows_a_cast_while_it_lasts()
    {
        var a = Of(3, Spark, "faisca");
        Assert.True(a.Service.UsePower(a.World, "alan", "faisca", a.Other.Id.Value, null, null).Value!.Applied);
        var cast = Assert.Single(a.State.Runtime!.Casts!);
        Assert.Equal(("efeito-a", 400L, (long?)a.Other.Id.Value), (cast.EffectId, cast.DurationMs, cast.TargetNpcId));
        string hash = a.Hash();
        var again = a.Service.UsePower(a.World, "alan", "faisca", null, null, null);
        Assert.StartsWith(PlayerCommands.Conflict, again.Error);
        Assert.Contains("se recupera", again.Error);
        Assert.Equal(hash, a.Hash());
        a.Fast(1000);
        Assert.True(a.Service.UsePower(a.World, "alan", "faisca", null, null, null).IsSuccess);
        a.Fast(1000);
        var broke = a.Service.UsePower(a.World, "alan", "faisca", null, null, null);
        Assert.Contains("energy.spend", broke.Error); // 50 − 20 − 20: não cobre outros 20
    }

    [Fact]
    public void Charging_fills_the_reserve_while_still_and_walking_stops_it()
    {
        var a = Of(3, Spark, "faisca");
        Assert.True(a.Service.Charge(a.World, "alan", true).IsSuccess);
        a.Fast(2000);
        Assert.Equal(70, a.Energy, 0);
        Assert.True(a.Service.Walk(a.World, "alan", 1000, 0).IsSuccess);
        Assert.Null(a.State.Runtime!.ChargeFromMs);
        Assert.True(a.State.Runtime.MasteryMilli >= 1900); // dois segundos de carga a um ponto por segundo
        double stopped = a.Energy;
        a.Fast(1000);
        Assert.Equal(stopped, a.Energy, 0);
        Assert.False(a.Service.Charge(a.World, "alan", true).IsSuccess); // andando não carrega
    }

    [Theory]
    [InlineData("rest:60", ActionType.Sleep, true)]
    [InlineData("rest:60", ActionType.Idle, false)]
    public void Rest_only_feeds_who_sleeps(string source, ActionType action, bool feeds)
    {
        var a = Of(3, Power("p", extra: $"\"Energy\": {{ \"Max\": 100, \"Regen\": [\"{source}\"] }}"), "p", player: false);
        a.Hero.SetCurrentAction(action, a.World.CurrentDate.TotalHours);
        Assert.Equal(feeds ? 60 : 0, PowerEnergy.RatePerHour(a.World, a.Hero, a.State, PowerEnergy.DescriptorOf(a.World, a.State)!), 3);
    }

    [Fact]
    public void Sun_feeds_by_day_in_the_open_food_by_satiety_and_training_by_mastery()
    {
        var a = Of(3, Power("p", costs: "\"energy.spend:1\"", extra: "\"Energy\": { \"Max\": 100, \"Regen\": [\"sun:100\", \"food:10\", \"training:7\"], \"MasteryPerUse\": 100 }"), "p", player: false);
        var energy = PowerEnergy.DescriptorOf(a.World, a.State)!;
        a.Hero.SetHunger(50, a.World.CurrentDate.TotalHours);
        double day = PowerEnergy.RatePerHour(a.World, a.Hero, a.State, energy);
        Assert.Equal(105, day, 3); // meio-dia, ao relento, meio saciado, sem domínio
        a.Clock.Run(a.World, 10);
        LivingWorld.Tests.Unit.Players.PlayerControlTests.Place(a.World, a.Hero, a.Hero.CurrentLocation);
        a.Hero.SetHunger(0, a.World.CurrentDate.TotalHours);
        Assert.Equal(0, PowerEnergy.RatePerHour(a.World, a.Hero, a.State, energy), 3); // 22 h, com fome
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "p", null, null).Value!.Applied);
        Assert.Equal(7, PowerEnergy.RatePerHour(a.World, a.Hero, a.State, energy), 3);
    }

    [Fact]
    public void A_form_changes_body_reserve_and_powers_ends_on_time_and_recharges()
    {
        var a = Of(3, Shaped(), "brasa");
        double might = BodyMechanic.CombatOffenseMultiplier(a.World, a.Hero);
        Assert.Contains("não porta", a.Service.UsePower(a.World, "alan", "sopro", null, null, null).Error);
        Assert.True(a.Service.Form(a.World, "alan", "maior").IsSuccess);

        Assert.Equal(3, AttributeMechanic.StrengthMultiplier(a.World, a.Hero), 3);
        Assert.Equal(2, ExtraordinaryLocomotion.Resolve(a.World, a.Hero).SpeedMultiplier, 3);
        Assert.Equal(1.5, a.State.Appearance.ScaleMultiplier, 3);
        Assert.Equal(might * 4.5, BodyMechanic.CombatOffenseMultiplier(a.World, a.Hero), 6);
        Assert.Equal(50 - 10, a.Energy, 0); // paga 10; a reserva dobra, a energia é a que havia
        Assert.True(a.Service.UsePower(a.World, "alan", "sopro", null, null, null).IsSuccess);

        a.Fast(5000);
        Assert.Null(a.State.Runtime!.FormId);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.PowerFormChanged && e.Payload.EndsWith("|maior|prazo", StringComparison.Ordinal));
        Assert.Equal(1, AttributeMechanic.StrengthMultiplier(a.World, a.Hero), 3);
        Assert.Contains("se recupera", a.Service.Form(a.World, "alan", "maior").Error);
        a.Fast(2000);
        Assert.True(a.Service.Form(a.World, "alan", "maior").IsSuccess);
        Assert.True(a.Service.Form(a.World, "alan", null).IsSuccess); // volta por vontade
        Assert.Null(a.State.Runtime!.FormId);
    }

    [Fact]
    public void From_one_form_to_another_the_energy_is_the_same_even_above_the_reserve_of_the_body()
    {
        var a = Of(3, Power("p", "\"energy.restore:90\"", extra: "\"Energy\": { \"Max\": 100, \"Start\": 1 }, \"Forms\": [ { \"Id\": \"alta\", \"EnergyFactor\": 2 }, { \"Id\": \"larga\", \"EnergyFactor\": 3 }, { \"Id\": \"baixa\", \"EnergyFactor\": 1.5 } ]"), "p");
        Assert.True(a.Service.Form(a.World, "alan", "alta").IsSuccess);
        Assert.True(a.Service.UsePower(a.World, "alan", "p", null, null, null).IsSuccess);
        Assert.Equal(190, a.Energy, 1);
        Assert.True(a.Service.Form(a.World, "alan", "larga").IsSuccess);
        Assert.Equal(190, a.Energy, 1); // e não os 100 do corpo de base
        Assert.True(a.Service.Form(a.World, "alan", "baixa").IsSuccess);
        Assert.Equal(150, a.Energy, 1); // o que não cabe na nova se perde
    }

    [Fact]
    public void A_form_that_drains_ends_when_the_energy_does()
    {
        var a = Of(3, Shaped(energy: "\"Energy\": { \"Max\": 12, \"Regen\": [] }").Replace("\"DurationMs\": 5000", "\"DurationMs\": 0"), "brasa");
        Assert.True(a.Service.Form(a.World, "alan", "maior").IsSuccess); // sobram 2, a 1 por segundo
        a.Fast(1500);
        Assert.Equal("maior", a.State.Runtime!.FormId);
        a.Fast(600);
        Assert.Null(a.State.Runtime!.FormId);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.PowerFormChanged && e.Payload.EndsWith("|energia", StringComparison.Ordinal));
    }

    [Fact]
    public void A_wound_or_sleep_takes_the_form_away_against_the_will()
    {
        var a = Of(3, Shaped("\"Loss\": [\"health:40\", \"asleep\"]"), "brasa");
        Assert.True(a.Service.Form(a.World, "alan", "maior").IsSuccess);
        a.Hero.SetHealth(39);
        PowerForms.CheckLoss(a.World, a.Ctx, a.Hero);
        Assert.Null(a.State.Runtime!.FormId);
        a.Fast(2100);
        Assert.Contains("não sustenta", a.Service.Form(a.World, "alan", "maior").Error);
    }

    [Fact]
    public void A_form_is_learned_by_mastery_by_contact_or_by_emotion()
    {
        string two = Shaped("\"Learn\": [\"training:20\"]") + "," + Power("mestre", extra: "\"Forms\": [ { \"Id\": \"guia\" } ]")
            + "," + Power("aluno", extra: "\"Forms\": [ { \"Id\": \"eco\", \"Learn\": [\"contact:guia\"] }, { \"Id\": \"furia\", \"Learn\": [\"emotion:anger:50\"] } ]");
        var a = Of(3, two, "brasa", apart: 1);
        Assert.Contains("não aprendeu", a.Service.Form(a.World, "alan", "maior").Error);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = new() { MasteryMilli = 20_000 } });
        PowerForms.LearnDue(a.World, a.Ctx, a.Hero);
        Assert.True(a.Service.Form(a.World, "alan", "maior").IsSuccess);

        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "aluno").IsSuccess);
        Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "mestre").IsSuccess);
        PowerForms.LearnDue(a.World, a.Ctx, a.Hero);
        Assert.DoesNotContain("eco", a.State.Runtime!.LearnedForms!); // o outro ainda não mostrou a forma
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Other, "guia").IsSuccess);
        PowerForms.LearnDue(a.World, a.Ctx, a.Hero);
        Assert.Contains("eco", a.State.Runtime!.LearnedForms!);
        Assert.DoesNotContain("furia", a.State.Runtime!.LearnedForms!);

        a.Hero.SetPsyche(LivingWorld.Domain.Cognition.PsycheState.Empty with { AffectTick = a.Ctx.CurrentTick, CalmFromTick = a.Ctx.CurrentTick + 100, Anger = 900 });
        PowerForms.LearnDue(a.World, a.Ctx, a.Hero);
        Assert.Contains("furia", a.State.Runtime!.LearnedForms!);
    }

    [Theory]
    [InlineData("\"Energy\": { \"Regen\": [] }", "Extraordinary.Descriptors[x].Energy.Max")]
    [InlineData("\"Energy\": { \"Max\": 0 }", "Extraordinary.Descriptors[x].Energy.Max")]
    [InlineData("\"Energy\": { \"Max\": 1, \"Regen\": [\"moon:1\"] }", "Extraordinary.Descriptors[x].Energy.Regen")]
    [InlineData("\"Energy\": { \"Max\": 1, \"Extra\": 1 }", "Extraordinary.Descriptors[x].Energy.Extra")]
    [InlineData("\"Forms\": []", "Extraordinary.Descriptors[x].Forms")]
    [InlineData("\"Forms\": [ { \"Id\": \"f\", \"Effects\": [\"npc.health:5\"] } ]", "Extraordinary.Descriptors[x].Forms[f].Effects")]
    [InlineData("\"Forms\": [ { \"Id\": \"f\", \"Powers\": [\"nenhum\"] } ]", "Extraordinary.Descriptors[x].Forms[f].Powers")]
    [InlineData("\"Forms\": [ { \"Id\": \"f\", \"Learn\": [\"contact:nenhuma\"] } ]", "Extraordinary.Descriptors[x].Forms[f].Learn")]
    [InlineData("\"Forms\": [ { \"Id\": \"f\", \"Loss\": [\"health:0\"] } ]", "Extraordinary.Descriptors[x].Forms[f].Loss")]
    [InlineData("\"Forms\": [ { \"Id\": \"f\" }, { \"Id\": \"f\" } ]", "Extraordinary.Descriptors[x].Forms[].Id")]
    [InlineData("\"Cast\": { \"CooldownMs\": -1 }", "Extraordinary.Descriptors[x].Cast.CooldownMs")]
    public void Bad_data_is_refused_at_load_naming_the_field(string extra, string field) =>
        Assert.StartsWith(field, LoadError(Power("x", extra: extra)));

    [Fact]
    public void Player_and_npc_with_the_same_descriptor_get_the_same_result()
    {
        var player = Of(7, Shaped(), "brasa");
        var npc = Of(7, Shaped(), "brasa", player: false);
        Assert.True(player.Service.Form(player.World, "alan", "maior").IsSuccess);
        Assert.True(PowerCommands.Form(npc.World, npc.Ctx, npc.Hero, "maior").IsSuccess);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(player.State), System.Text.Json.JsonSerializer.Serialize(npc.State));
    }

    [Fact]
    public void The_runtime_state_survives_the_snapshot_and_the_replay_reaches_the_same_world()
    {
        var a = Of(9, Shaped(), "brasa");
        a.Service.Logout(a.World, "alan");
        string start = WorldSnapshot.Serialize(a.World);
        var service = new PlayerService(a.Sink);
        Assert.True(service.Incarnate(a.World, a.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(a.World, "admin", Fine).IsSuccess);
        Assert.True(service.Charge(a.World, "alan", true).IsSuccess);
        for (int i = 0; i < 20; i++) a.Clock.Tick(a.World, Fine);
        Assert.True(service.Charge(a.World, "alan", false).IsSuccess);
        Assert.True(service.Form(a.World, "alan", "maior").IsSuccess);
        Assert.True(service.UsePower(a.World, "alan", "sopro", null, null, null).IsSuccess);
        for (int i = 0; i < 120; i++) a.Clock.Tick(a.World, Fine);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World))));

        var replayed = PlayerReplay.Run(start, service.Log.Records, new WorldClock(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(
            extraordinary: a.World.Extraordinary)), new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents(), a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(replayed));
    }
}
