using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1158: usar tem consequência no corpo: cansaço, o que falta saindo da saúde, dano que fica, desgaste e morte. Tudo do dado do teste.</summary>
public class PowerTollTests
{
    private const string Reserve = "\"Energy\": { \"Max\": 1000 }";

    private static readonly CellCoord Away = new(1, 60);

    private static string Taxed(string toll, string costs = "\"energy.spend:10\"", string effects = "\"attribute.strength:1\"", string id = "dom", string mode = "Active", string extra = Reserve) =>
        Power(id, effects, mode, costs, $"{extra}{(extra.Length > 0 ? ", " : "")}\"Toll\": {{ {toll} }}");

    private static PowerArena One(string toll, string costs = "\"energy.spend:10\"", bool player = true, bool history = false, string mode = "Active") =>
        Of(3, Taxed(toll, costs, mode: mode), "dom", player: player, history: history ? HistoryRules.Default : null);

    private static Result<PowerUseResult> Use(PowerArena a, string id = "dom") => PowerCommands.Use(a.World, a.Ctx, a.Hero, id, null, null);

    private static void Later(PowerArena a, double hours) => a.World.CurrentDate = a.World.CurrentDate.AddMilliseconds((long)(hours * 3_600_000));

    private static void Days(PowerArena a, int days)
    {
        for (int i = 0; i < days; i++)
        {
            new PhysiologySystem().Tick(a.World, a.Ctx);
            PowerToll.Daily(a.World, a.Ctx);
        }
    }

    private static List<WorldEvent> Deaths(PowerArena a, Npc npc) =>
        a.Sink.Events.Where(e => e.Kind == WorldEventKind.Death && e.Payload.StartsWith($"{npc.Id.Value}|", StringComparison.Ordinal)).ToList();

    // --- aceite: esforço acumulado ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ten_uses_in_a_row_cost_more_than_ten_spaced_out(bool player)
    {
        double Spent(double restHours)
        {
            var a = One("\"StrainPerUse\": 10, \"RestPerHour\": 10, \"CostPercentPerStrain\": 1", player: player);
            double before = a.Energy;
            for (int i = 0; i < 10; i++)
            {
                Assert.True(Use(a).Value!.Applied);
                Later(a, restHours);
            }
            return before - a.Energy;
        }

        Assert.Equal(100, Spent(1), 3); // descansado, cada um custa o de sempre
        Assert.Equal(145, Spent(0), 3); // 10 + 11 + … + 19
    }

    [Fact]
    public void The_strain_is_of_each_power_and_wears_off_without_anything_running()
    {
        string toll = "\"StrainPerUse\": 10, \"RestPerHour\": 4, \"CostPercentPerStrain\": 1";
        var a = Of(3, $"{Taxed(toll)}, {Taxed(toll, id: "outro", extra: "")}", "dom");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "outro").IsSuccess);
        Use(a);
        double Strain(string id) => PowerToll.StrainOf(a.World, a.State, PowerEffects.Find(a.World, id)!);
        Assert.Equal((10.0, 0.0), (Strain("dom"), Strain("outro")));
        Later(a, 2);
        Assert.Equal(2, Strain("dom"), 3);
        Later(a, 1);
        Assert.Equal(0, Strain("dom"));
        Use(a, "outro");
        Assert.Equal("outro", Assert.Single(a.State.Runtime!.Strain!).PowerId); // o que já passou não se guarda
    }

    // --- passar do limite ---

    [Fact]
    public void Without_enough_to_pay_the_body_covers_what_is_missing_only_where_the_data_says_so()
    {
        var a = One("\"HealthPerMissing\": 0.5", costs: "\"energy.spend:1040\"");
        Assert.True(Use(a).Value!.Applied);
        Assert.Equal((0.0, 80), (a.Energy, a.Hero.Health)); // faltaram 40

        var strict = One("\"StrainPerUse\": 1", costs: "\"energy.spend:1040\"");
        Assert.Contains("insuficiente", Use(strict).Error, StringComparison.Ordinal);
        Assert.Equal((1000.0, 100), (strict.Energy, strict.Hero.Health));
    }

    [Fact]
    public void A_harm_of_overdrawing_and_one_of_strain_wait_for_their_moment()
    {
        var a = One("\"StrainPerUse\": 10, \"HealthPerMissing\": 0.01, \"Harms\": [{ \"Harm\": \"sight:10\", \"Overdrawn\": true }, { \"Harm\": \"hearing:10\", \"AboveStrain\": 10 }]",
            costs: "\"energy.spend:400\"");
        Use(a);
        Assert.Null(a.Hero.Harms);
        Use(a);
        Assert.Equal((100, 90), (a.Hero.Left(BodyHarm.Sight), a.Hero.Left(BodyHarm.Hearing)));
        Use(a); // faltam 200
        Assert.Equal((90, 80), (a.Hero.Left(BodyHarm.Sight), a.Hero.Left(BodyHarm.Hearing)));
    }

    [Fact]
    public void The_chance_of_a_harm_is_the_one_in_the_data_and_the_same_seed_repeats_it()
    {
        List<int> Run()
        {
            var a = One("\"Harms\": [{ \"Harm\": \"hearing:1\", \"Chance\": 0.3 }]", costs: "\"energy.spend:1\"");
            var left = new List<int>();
            for (int i = 0; i < 200; i++)
            {
                Use(a);
                left.Add(a.Hero.Left(BodyHarm.Hearing));
            }
            return left;
        }

        var first = Run();
        Assert.InRange(100 - first[^1], 40, 80);
        Assert.Equal(first, Run());
    }

    // --- o dano que fica ---

    [Fact]
    public void Lost_maximum_health_holds_the_health_down_and_age_brings_death_closer()
    {
        var a = One("\"Harms\": [{ \"Harm\": \"health:20\" }, { \"Harm\": \"age:3\" }]");
        long years = a.Hero.LifespanOffsetHours;
        Use(a);
        Assert.Equal((80, 80), (a.Hero.Health, a.Hero.HealthCeiling()));
        a.Hero.SetHealth(100);
        Assert.Equal(80, a.Hero.Health);
        Assert.Equal(3L * a.World.Calendar.HoursPerYear, a.Hero.LifespanOffsetHours - years);
    }

    [Theory]
    [InlineData(true, 10, 0)]
    [InlineData(false, 10, 30)]
    [InlineData(true, 0, 30)]
    public void Only_care_at_home_heals_what_can_heal(bool cared, int careDays, int left)
    {
        var a = One($"\"Harms\": [{{ \"Harm\": \"sight:30\", \"CareDays\": {careDays} }}]");
        var house = a.World.FindHousehold(a.Hero.Household!.Value)!;
        if (!cared) foreach (var id in house.Members.Where(id => id != a.Hero.Id).ToList()) house.RemoveMember(id);
        else Assert.True(house.Members.Count > 1);
        Use(a);
        Assert.Equal(70, a.Hero.Left(BodyHarm.Sight));
        Days(a, 11);
        Assert.Equal(100 - left, a.Hero.Left(BodyHarm.Sight));
        Assert.Equal(left == 0, a.Hero.Harms is null);
    }

    [Fact]
    public void Who_sees_less_sees_the_power_only_from_closer_and_does_not_shoot_past_what_it_sees()
    {
        string conduct = "\"Conduct\": { \"SightM\": 60 }";
        var a = Of(3, Taxed("\"StrainPerUse\": 1", effects: "\"combat.beam:luz:40:5\""), "dom", apart: 12, block: conduct); // 18 m
        a.Fast(100);
        Assert.Contains(a.Hero, PowerWitness.Watching(a.World, a.Other));
        Assert.Null(PowerShots.Refusal(a.World, a.Hero, a.Other, null, Shot("combat.beam:luz:40:5")));
        a.Hero.SetHarms([new BodyHarm(BodyHarm.Sight, 80_000)]);
        Assert.DoesNotContain(a.Hero, PowerWitness.Watching(a.World, a.Other));
        Assert.Contains("vista", PowerShots.Refusal(a.World, a.Hero, a.Other, null, Shot("combat.beam:luz:40:5")), StringComparison.Ordinal);
    }

    private static PowerShot Shot(string token) => PowerShots.TryRead(token, out var shot) ? shot : throw new InvalidOperationException(token);

    [Theory]
    [InlineData(0, true)]
    [InlineData(100, false)]
    public void Who_does_not_hear_is_not_told(int lost, bool told)
    {
        var a = One("\"StrainPerUse\": 1", history: true);
        a.Hero.SetPsyche((a.Hero.Psyche ?? PsycheState.Empty) with { Heard = [new HeardFact(9_999, WorldEventKind.Homicide, KnowledgeKind.None, 900, 901, a.Ctx.CurrentTick, 100, 0, -1, a.Ctx.CurrentTick)] });
        a.Other.SetPsyche((a.Other.Psyche ?? PsycheState.Empty) with { Heard = null });
        if (lost > 0) a.Other.SetHarms([new BodyHarm(BodyHarm.Hearing, lost * 1000L)]);
        for (int i = 0; i < 100; i++) Gossip.Converse(a.World, a.Hero, a.Other, a.Ctx.CurrentTick + i, a.Ctx);
        Assert.Equal(told, a.Other.Psyche!.Heard?.Any(h => h.Fact == 9_999) == true);
    }

    // --- aceite: o poder letal e a causa ---

    [Theory]
    [InlineData("Active")]
    [InlineData("Passive")]
    public void A_power_that_wears_the_body_kills_on_a_day_known_beforehand_and_the_death_says_so(string mode)
    {
        var a = One("\"WearPerDay\": 5", mode: mode, costs: "", history: true);
        Days(a, 18);
        Assert.Equal((true, 10), (a.Hero.IsAlive, a.Hero.Health));
        int day = 18;
        while (a.Hero.IsAlive && day < 30)
        {
            Days(a, 1);
            day++;
        }
        Assert.InRange(day, 19, 20);
        Assert.EndsWith($"|{PowerToll.WearCause}", Assert.Single(Deaths(a, a.Hero)).Payload, StringComparison.Ordinal);
        Assert.Equal("morreu do desgaste do poder que portava", BodyPeril.CauseOf(a.World, a.Hero).Text);
    }

    [Fact]
    public void A_carrier_worn_down_dies_of_it_in_the_running_world_too()
    {
        var a = One("\"WearPerDay\": 25", player: false, costs: "");
        a.Clock.Run(a.World, 5 * a.World.Calendar.HoursPerDay);
        Assert.False(a.Hero.IsAlive);
        Assert.Single(Deaths(a, a.Hero));
    }

    [Fact]
    public void The_use_that_takes_the_last_of_the_body_kills_after_the_power_came_out()
    {
        var a = Of(3, Taxed("\"Harms\": [{ \"Harm\": \"wound:30\" }]", costs: "", effects: "\"npc.health:-7\""), "dom", apart: 1);
        int hurt = a.Other.Health;
        for (int i = 0; i < 4; i++)
        {
            Place(a.World, a.Other, new(a.Hero.CurrentLocation.X + 1, a.Hero.CurrentLocation.Y)); // ele se afasta de quem o fere
            var used = PowerCommands.Use(a.World, a.Ctx, a.Hero, "dom", a.Other.Id, null);
            Assert.True(used.Value?.Applied, $"{i}: {used.Error} {used.Value}");
        }
        Assert.False(a.Hero.IsAlive);
        Assert.Equal(28, hurt - a.Other.Health); // o quarto também saiu
        Assert.EndsWith($"|{PowerToll.UseCause}", Assert.Single(Deaths(a, a.Hero)).Payload, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)] // ao lado do corpo, mesmo quem não enxerga sabe de que ele morreu
    [InlineData(true, false)]
    public void The_family_keeps_what_killed_it_whether_it_was_there_or_was_told(bool far, bool blind)
    {
        var a = One("\"Harms\": [{ \"Harm\": \"wound:100\" }]", costs: "", history: true);
        a.Hero.Marry(a.Other.Id);
        a.Other.Marry(a.Hero.Id);
        a.Other.SetPsyche(PsycheState.Empty);
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id)) Place(a.World, npc, Away);
        Place(a.World, a.Other, far ? Away : a.Hero.CurrentLocation);
        if (blind) a.Other.SetHarms([new BodyHarm(BodyHarm.Sight, 100_000)]);
        Use(a);
        Assert.False(a.Hero.IsAlive);
        HeardFact? Kept() => a.Other.Psyche?.Heard?.Where(h => h.Who == a.Hero.Id.Value && h.What == WorldEventKind.Death).Select(h => (HeardFact?)h).FirstOrDefault();
        if (far)
        {
            Assert.Null(Kept());
            for (int day = 0; day < 40 && Kept() is null; day++) a.Clock.Run(a.World, a.World.Calendar.HoursPerDay);
        }
        Assert.Equal((PowerToll.UseCause, far), (Kept()!.Value.About, Kept()!.Value.Hops > 0));
        Assert.Contains(LivingWorld.Simulation.Llm.HeardFactText.Of(a.World, a.Other), line => line.Contains("uma morte por usar o próprio poder", StringComparison.Ordinal));
    }

    // --- aceite: o preço antes de confirmar ---

    [Fact]
    public void The_player_reads_the_price_and_the_risk_before_using()
    {
        var a = One("\"StrainPerUse\": 10, \"CostPercentPerStrain\": 1, \"HealthPerMissing\": 1, \"WearPerDay\": 0.5, \"Harms\": [{ \"Harm\": \"sight:20\", \"Chance\": 0.25, \"AboveStrain\": 10, \"CareDays\": 4 }, { \"Harm\": \"wound:100\", \"Chance\": 0.1, \"AboveStrain\": 10 }]",
            costs: "\"energy.spend:600\"");
        PowerPriceView Price() => Assert.Single(PowersView.Of(a.World, a.Ctx, a.Hero).Powers).Price!;
        var rested = Price();
        Assert.Equal((false, 0.0, 0, 0.5), (rested.Dangerous, rested.DeathPercent, rested.Health, rested.WearPerDay));
        Assert.Equal(["energy.spend:600"], rested.Costs);
        string hash = a.Hash();
        Price();
        Assert.Equal(hash, a.Hash()); // olhar não muda nada

        a.Hero.SetHealth(100);
        Use(a);
        var tired = Price(); // custa 660, há 400: 260 da saúde
        Assert.Equal((true, 100.0, 10.0), (tired.Dangerous, tired.DeathPercent, tired.Strain));
        Assert.Equal(["energy.spend:660"], tired.Costs);
        Assert.Equal(new PowerHarmView("sight:20", 25, 4), tired.Harms[0]);
        PowerEnergy.Add(a.World, a.Ctx, a.Hero, 500);
        Assert.Equal((0, 10.0), (Price().Health, Price().DeathPercent)); // descansado da reserva, só o sorteio mata
    }

    [Fact]
    public void A_power_without_the_block_has_no_price_and_a_hurt_body_says_what_it_lost()
    {
        var a = Of(3, Power("dom"), "dom");
        var view = PowersView.Of(a.World, a.Ctx, a.Hero);
        Assert.Equal((null, null), (view.Powers[0].Price, view.Harms));
        a.Hero.SetHarms([new BodyHarm(BodyHarm.Sight, 12_340) { HealMilli = 5 }]);
        Assert.Equal(new BodyHarmView("sight", 12.3, true), Assert.Single(PowersView.Of(a.World, a.Ctx, a.Hero).Harms!));
    }

    // --- aceite: o NPC pesa o risco ---

    [Fact]
    [Trait("Speed", "Slow")]
    public void An_npc_with_a_lethal_power_uses_it_less_than_the_same_one_with_a_cheap_power()
    {
        int Uses(ulong seed, string harms)
        {
            var a = Of(seed, Taxed($"\"StrainPerUse\": 0{harms}", costs: "\"carrier.hunger:1\"", effects: "\"npc.health:1\"", extra: ""), "dom", player: false);
            for (int hour = 0; hour < 20 * a.World.Calendar.HoursPerDay && a.Hero.IsAlive; hour++) // 20 dias: em 10, três das vinte não usavam nem o barato e o empate não compara nada
            {
                a.Hero.SetSocial(0, a.World.CurrentDate.TotalHours); // sozinho nos dois mundos: o mesmo motivo para usar
                a.Clock.Tick(a.World);
            }
            return a.Sink.Events.Count(e => e.Kind == WorldEventKind.PowerInvoked && e.Payload == $"{a.Hero.Id.Value}|dom|decision");
        }

        int less = 0;
        var seen = new List<(int Cheap, int Lethal)>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var pair = (Uses(seed, ""), Uses(seed, ", \"Harms\": [{ \"Harm\": \"wound:100\", \"Chance\": 0.2 }]"));
            seen.Add(pair);
            if (pair.Item2 < pair.Item1) less++;
        }
        Assert.True(less >= 18, $"{less}/20: {string.Join(" ", seen)}");
    }

    /// <summary>Morreu do uso no meio da própria decisão: a decisão para ali, ninguém escolhe mais nada por ela.</summary>
    [Fact]
    public void Who_dies_of_the_daily_use_decides_nothing_more()
    {
        var a = Of(7, Taxed("\"StrainPerUse\": 0, \"Harms\": [{ \"Harm\": \"wound:100\", \"Chance\": 0.2 }]", costs: "\"carrier.hunger:1\"", effects: "\"npc.health:1\"", extra: ""), "dom", player: false);
        for (int hour = 0; hour < 10 * a.World.Calendar.HoursPerDay && a.Hero.IsAlive; hour++)
        {
            a.Hero.SetSocial(0, a.World.CurrentDate.TotalHours);
            a.Clock.Tick(a.World);
        }
        Assert.Contains(PowerToll.UseCause, Assert.Single(Deaths(a, a.Hero)).Payload);
        Assert.True(a.Hero.ActionStartedAtTick < a.World.CurrentDate.TotalHours, "começou outra ação depois de morta");
    }

    private static void Love(PowerArena a, Npc loved)
    {
        var bond = a.World.GetOrCreateRelationship(new(a.Hero.Id, loved.Id), a.Ctx.CurrentTick);
        bond.Shift(RelationshipAxis.Affection, 100);
        bond.Shift(RelationshipAxis.Trust, 100);
    }

    [Fact]
    public void It_risks_itself_for_who_it_loves_and_not_for_comfort()
    {
        var a = One("\"Harms\": [{ \"Harm\": \"wound:100\", \"Chance\": 0.4 }]", player: false);
        a.Hero.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 20).Value!);
        var power = PowerEffects.Find(a.World, "dom")!;
        double Accepts(Npc? loved) => PowerToll.Accepts(a.World, a.Ctx, a.Hero, power, power.Costs, loved);
        Assert.Equal(0, Accepts(null));
        Assert.Equal(0, Accepts(a.Other)); // uma pessoa qualquer
        a.Hero.Marry(a.Other.Id);
        a.Other.Marry(a.Hero.Id);
        Love(a, a.Other);
        Assert.InRange(Accepts(a.Other), 0.1, 0.9);
        a.Hero.SetHealth(20); // acuado, por si também
        Assert.InRange(Accepts(null), 0.1, 0.9);
    }

    [Fact]
    public void In_a_fight_the_lethal_power_comes_out_for_the_loved_one_and_not_for_revenge()
    {
        string powers = $"{Taxed("\"Harms\": [{ \"Harm\": \"wound:100\", \"Chance\": 0.4 }]", costs: "", effects: "\"combat.beam:luz:40:30\"")}, {Power("fraco", "\"combat.beam:som:40:3\"")}";
        string Used(bool defends)
        {
            var a = Of(3, powers, "dom", player: false);
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "fraco").IsSuccess);
            a.Hero.RewritePersonality(Personality.Create(50, 50, 50, 50, 20, 50, 50, 50, 50, 20).Value!);
            var loved = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id);
            a.Hero.Marry(loved.Id);
            Love(a, loved);
            a.Fast(0);
            foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id)) Place(a.World, other, Away);
            a.Hero.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            PlayerCombat.ScheduleRetaliation(a.World, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds, defends ? loved : null);
            Assert.Equal(defends ? loved.Id.Value : 0, a.Hero.Combat!.Defends);
            a.Fast(1500);
            var use = a.Sink.Events.First(e => e.Kind == WorldEventKind.ExtraordinaryUseAttempted && e.Payload.StartsWith($"{a.Hero.Id.Value}|", StringComparison.Ordinal));
            return use.Payload.Split('|')[2];
        }

        Assert.Equal(("dom", "fraco"), (Used(defends: true), Used(defends: false)));
    }

    [Fact]
    public void What_it_cannot_pay_is_not_offered_in_the_daily_life()
    {
        var a = One("\"StrainPerUse\": 1", costs: "\"energy.spend:600\"", player: false);
        Assert.NotEmpty(PowerOpportunityProvider.ApplicableTo(a.World, a.Hero, a.Ctx.CurrentTick));
        Use(a);
        Assert.Empty(PowerOpportunityProvider.ApplicableTo(a.World, a.Hero, a.Ctx.CurrentTick));
    }

    [Theory]
    [InlineData("\"energy.spend:300\", \"carrier.hunger:40\", \"energy.spend:90\"")]
    [InlineData("\"carrier.health:30\", \"carrier.thirst:30\"")]
    [InlineData("\"energy.spend:luz:200\"")] // com tipo: vai pelo registro inteiro
    [InlineData("")]
    public void The_daily_weighing_says_the_same_as_the_full_price(string costs)
    {
        var a = One("\"StrainPerUse\": 7, \"CostPercentPerStrain\": 3, \"HealthPerMissing\": 0.3, \"Harms\": [{ \"Harm\": \"sight:20\", \"Chance\": 0.3 }, { \"Harm\": \"wound:30\", \"Chance\": 0.2, \"Overdrawn\": true }]", costs: costs);
        var power = PowerEffects.Find(a.World, "dom")!;
        var seen = new HashSet<(bool, double)>();
        for (int i = 0; i < 6; i++)
        {
            string? refused = LivingWorld.Simulation.Extraordinary.Engine.ExtraordinaryInvocationEngine.CostRefusal(a.World, a.Ctx, a.Hero, "dom", power.Costs);
            var gauge = PowerToll.Gauge(a.World, a.Hero, power);
            Assert.Equal(refused is null, gauge.Pays);
            if (gauge.Pays) Assert.Equal(PowerToll.PriceOf(a.World, a.Ctx, a.Hero, power, power.Costs)!.Danger, gauge.Danger);
            seen.Add((gauge.Pays, gauge.Danger));
            Use(a);
        }
        Assert.True(costs.Length == 0 || seen.Count > 1);
    }

    // --- guardado, ausente, igual ---

    [Fact]
    public void It_survives_both_snapshots()
    {
        var a = One("\"StrainPerUse\": 10, \"RestPerHour\": 1, \"CostPercentPerStrain\": 1, \"Harms\": [{ \"Harm\": \"sight:20\", \"CareDays\": 9 }]");
        Use(a);
        foreach (var reopened in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) })
        {
            Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
            Assert.Equal(a.Hero.Harms, reopened.FindNpc(a.Hero.Id)!.Harms);
            Assert.Equal(a.State.Runtime!.Strain, reopened.CarrierOf(a.Hero.Id)!.Runtime!.Strain);
        }
    }

    [Theory]
    [InlineData("", "Toll")]
    [InlineData("\"Cansaco\": 1", "Toll.Cansaco")]
    [InlineData("\"StrainPerUse\": -1", "Toll.StrainPerUse")]
    [InlineData("\"RestPerHour\": -1", "Toll.RestPerHour")]
    [InlineData("\"CostPercentPerStrain\": 2000", "Toll.CostPercentPerStrain")]
    [InlineData("\"HealthPerMissing\": 200", "Toll.HealthPerMissing")]
    [InlineData("\"WearPerDay\": 101", "Toll.WearPerDay")]
    [InlineData("\"Harms\": 3", "Toll.Harms")]
    [InlineData("\"Harms\": [{ \"Chance\": 1 }]", "Toll.Harms[].Harm")]
    [InlineData("\"Harms\": [{ \"Harm\": \"olfato:3\" }]", "Toll.Harms[].Harm")]
    [InlineData("\"Harms\": [{ \"Harm\": \"sight:300\" }]", "Toll.Harms[].Harm")]
    [InlineData("\"Harms\": [{ \"Harm\": \"sight:3\", \"Chance\": 2 }]", "Toll.Harms[sight:3].Chance")]
    [InlineData("\"Harms\": [{ \"Harm\": \"sight:3\", \"AboveStrain\": -2 }]", "Toll.Harms[sight:3].AboveStrain")]
    [InlineData("\"HealthPerMissing\": 1, \"Harms\": [{ \"Harm\": \"sight:3\", \"Overdrawn\": 1 }]", "Toll.Harms[sight:3].Overdrawn")]
    [InlineData("\"Harms\": [{ \"Harm\": \"sight:3\", \"Overdrawn\": true }]", "Toll.Harms[sight:3].Overdrawn")]
    [InlineData("\"Harms\": [{ \"Harm\": \"age:3\", \"CareDays\": 2 }]", "Toll.Harms[age:3].CareDays")]
    public void A_wrong_block_is_refused_at_the_door_naming_the_field(string toll, string field) =>
        Assert.Contains($"Extraordinary.Descriptors[dom].{field}", LoadError(Taxed(toll)), StringComparison.Ordinal);
}
