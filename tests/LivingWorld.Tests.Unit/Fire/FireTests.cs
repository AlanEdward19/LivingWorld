using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#210: incêndio no motor — causa, quem dorme acorda, propagação por secura e vento, gente com água, perdas e o que vem depois.</summary>
public class FireTests
{
    private const int Step = 300_000;

    private static FireWorlds Unattended(ulong seed, bool dry)
    {
        var v = new FireWorlds(seed, FireWorlds.Quiet with { MaxCrew = 0 });
        v.Weather(dry);
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", v.SleepingHouse()));
        return v;
    }

    // ---------------------------------------------------------------- aceite 1: causa do motor e quem dorme acorda

    [Fact]
    public void A_house_catches_fire_from_a_drawn_cause_and_wakes_who_sleeps_in_it()
    {
        // a causa é a do motor: a taxa do dado faz o sorteio do dia pegar uma casa habitada; ninguém no teste acende nada
        var v = new FireWorlds(3, new FireRules { Causes = [new("lareira", FireCause.Heating, 1)] }, hours: 1);
        bool woke = false;
        var lived = new HashSet<long>(); // #1428: a casa onde mora alguém na hora do sorteio; o primeiro fogo pode desalojar a família de dia, antes do que acorda quem dorme
        for (int day = 0; day < 40 && !woke; day++)
            for (int h = 0; h < 24 && !woke; h++)
            {
                if (!v.Of(WorldEventKind.FireStarted).Any()) lived = [.. v.World.Households.Where(h => h.Dwelling is not null).Select(h => h.Dwelling!.Value.Value)];
                v.Clock.Run(v.World, 1);
                for (int step = 0; step < 12 && v.World.Fire!.Active.Count > 0 && !woke; step++)
                {
                    var before = v.World.Fire.Active.Where(f => f.Kind == FireTarget.Building).SelectMany(f => v.Sleepers(f.Target).Select(n => (f.Target, n))).ToList();
                    v.Clock.Tick(v.World, Step);
                    v.Clock.Tick(v.World, 60_000); // a corrida até a rua leva alguns segundos
                    woke = before.Any(s => s.n.IsAlive && s.n.CurrentAction != ActionType.Sleep && Fires.Holds(s.n) && PlayerGround.InsideBuilding(v.World, s.n) != s.Target);
                }
            }

        Assert.True(woke, "ninguém que dormia numa casa em chamas acordou e saiu");
        var start = v.Of(WorldEventKind.FireStarted).First();
        Assert.Equal("building", start[3]);
        Assert.Equal("lareira", start[5]);
        Assert.Contains(long.Parse(start[4]), lived);
    }

    [Fact]
    public void The_accelerated_sleep_of_a_player_ends_with_the_fire_of_the_house()
    {
        var v = new FireWorlds();
        var house = v.SleepingHouse();
        var npc = v.Sleepers(house.Id.Value).First(n => n.AgeYears(v.World.CurrentDate) >= 16);
        var skip = new TimeSkip("p1", npc.Id.Value, true, null, v.World.CurrentDate.TotalHours, npc.Health);
        Assert.NotEqual("fogo", SkipWatch.Interruption(v.World, npc, skip));
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house);
        Assert.Equal("fogo", SkipWatch.Interruption(v.World, npc, skip));
    }

    // ---------------------------------------------------------------- aceite 2: seco com vento × úmido

    [Fact]
    public void Fire_spreads_more_in_dry_wind_than_in_wet_weather_in_at_least_18_of_20_seeds()
    {
        int more = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            FireWorlds dry = Unattended(seed, true), wet = Unattended(seed, false);
            dry.Clock.Run(dry.World, 6);
            wet.Clock.Run(wet.World, 6);
            if (dry.World.Fire!.Total > wet.World.Fire!.Total) more++;
        }

        Assert.True(more >= 18, $"o fogo se espalhou mais no seco com vento em só {more} de 20 seeds");
    }

    [Fact]
    public void The_wind_carries_the_fire_downwind()
    {
        var rules = FireWorlds.Quiet;
        var weather = new FireWeather(1, 0, 10, 0, 1); // sopra para +y
        Assert.True(weather.Along(rules, 0, 5) > 2);
        Assert.True(weather.Along(rules, 0, -5) < 0.5);
        Assert.Equal(1, weather.Along(rules, 5, 0), 6);
    }

    [Fact]
    public void A_wooden_house_burns_more_than_a_stone_one()
    {
        var v = new FireWorlds();
        Assert.True(v.World.FireRules!.Fuels.WoodWallPm > v.World.FireRules.Fuels.StoneWallPm);
        var wood = v.World.Buildings.First(b => b.BuildingTypeId % 2 != 0);
        Assert.Equal(v.World.FireRules.Fuels.WoodWallPm, Fires.FuelOf(v.World, wood));
    }

    [Fact]
    public void Ripe_crops_and_woods_burn_and_lose_what_burnt()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        v.Weather(true);
        var woods = Enumerable.Range(0, v.World.Map.Height / 8).SelectMany(y => Enumerable.Range(0, v.World.Map.Width / 8).Select(x => new CellCoord(x * 8, y * 8)))
            .First(c => Fires.TreesOf(v.World, c, 0).Count >= 3);
        int trees = Fires.TreesOf(v.World, woods, 0).Count;
        Assert.Equal(FireTarget.Woods, Fires.Ignite(v.World, v.Ctx, "raio", Fires.TreesOf(v.World, woods, 0)[0])!.Kind);
        var crop = v.World.CropBatches.First();
        crop.Ripen(v.World.CurrentDate.TotalHours, 1000);
        Assert.NotNull(Fires.Start(v.World, v.Ctx, FireTarget.Crop, crop.Id.Value, crop.Plot, "raio", 200, null, null));
        v.Clock.Run(v.World, 8);
        Assert.Empty(v.World.Fire!.Active);
        Assert.True(Fires.TreesOf(v.World, woods, v.World.CurrentDate.TotalMilliseconds).Count < trees);
        Assert.True(crop.Standing < 100, $"sobrou {crop.Standing}");
    }

    // ---------------------------------------------------------------- aceite 3: determinismo e replay

    [Fact]
    public void Same_seed_burns_the_same_and_a_reload_mid_fire_does_not_change_it()
    {
        FireWorlds a = Unattended(5, true), b = Unattended(5, true), other = Unattended(6, true);
        foreach (var v in new[] { a, b, other }) v.Clock.Run(v.World, 2);
        Assert.NotEmpty(a.World.Fire!.Active);
        b.Reload();
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        foreach (var v in new[] { a, b, other }) v.Clock.Run(v.World, 30);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(b.World));
        Assert.Equal(a.World.Fire.Total, b.World.Fire!.Total);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(other.World));
    }

    [Fact]
    public void Without_the_block_nothing_of_the_fire_enters_the_snapshot()
    {
        var (world, clock) = ScenarioRunner.Create(4);
        clock.Run(world, 48);
        Assert.Null(world.Fire);
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Fire\":", json);
        Assert.DoesNotContain("\"FireRules\"", json);
        Assert.Null(Fires.Ignite(world, new(world, world.Rng, world.Scheduler), "cozinha", world.Buildings[0].Position!.Value));
        Assert.Equal(1, Fires.OutputFactor(world, world.Workplaces[0]));
    }

    [Fact]
    public void Switched_on_without_a_fire_it_changes_nothing_else_in_the_world()
    {
        var (off, clockOff) = ScenarioRunner.Create(4);
        var (on, clockOn) = ScenarioRunner.Create(4);
        on.UseFire(new FireRules { Causes = [new("cozinha", FireCause.Hearth, 1e-9)] }); // sorteia todo dia e nunca pega
        clockOff.Run(off, 24 * 20);
        clockOn.Run(on, 24 * 20);
        Assert.Equal(0, on.Fire!.Total);
        on.UseFire(null);
        Assert.Equal(WorldSnapshot.CanonicalHash(off), WorldSnapshot.CanonicalHash(on));
    }

    // ---------------------------------------------------------------- combate, perdas e o que vem depois

    [Fact]
    public void Neighbours_with_water_put_out_what_would_take_the_house()
    {
        var v = new FireWorlds();
        var house = v.SleepingHouse();
        var family = v.World.Households.First(h => h.Dwelling == house.Id);
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house);
        int crew = 0;
        for (int i = 0; i < 60 && v.World.Fire!.Burning; i++)
        {
            v.Clock.Tick(v.World, Step);
            crew = Math.Max(crew, v.World.AliveNpcIndex.Alive.Count(n => n.BodyTask is { Action: FireCrew.Action, Use: FireCrew.Fight } && n.Household != family.Id));
        }

        Assert.True(crew > 0, "nenhum vizinho veio");
        var end = v.Of(WorldEventKind.FireOut).First();
        Assert.Equal("agua", end[10]);
        Assert.True(int.Parse(end[6]) < v.World.FireRules!.RuinPm);
        Assert.DoesNotContain(v.World.AliveNpcIndex.Alive, Fires.Holds); // todos voltaram à vida deles
        Assert.True(v.World.Fire!.DamageOf(house.Id.Value) > 0);
        v.Clock.Run(v.World, 24 * 60);
        Assert.Equal(0, v.World.Fire.DamageOf(house.Id.Value)); // a família consertou

        var alone = Unattended(3, true);
        alone.Clock.Run(alone.World, 12);
        Assert.NotEmpty(alone.Of(WorldEventKind.BuildingBurned)); // o mesmo fogo sem ninguém: perdida
    }

    [Fact]
    public void A_lost_house_costs_the_pantry_sends_the_family_out_and_becomes_a_site_again()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0 });
        var house = v.SleepingHouse();
        var family = v.World.Households.First(h => h.Dwelling == house.Id);
        var food = new ResourceType(v.World.EconomyRules.FoodResourceId);
        family.Deposit(food, 5000);
        long before = family.Stock.GetValueOrDefault(food);
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house);
        v.Clock.Run(v.World, 6);
        Assert.True(family.Stock.GetValueOrDefault(food) < before / 2);
        Assert.Contains(v.Of(WorldEventKind.ResourceLost), p => p[0] == family.Id.Value.ToString() && p[1] == food.Id.ToString());
        Assert.NotEqual(house.Id, family.Dwelling); // na casa de um parente ou sem teto
        var burnt = Assert.Single(v.Of(WorldEventKind.BuildingBurned));
        var work = Assert.Single(v.World.Ground!.Builds, w => w.Building == house.Id.Value);
        Assert.Equal(work.Id.ToString(), burnt[5]);
        Assert.Equal(house.Position, new CellCoord(work.X, work.Y));
        Assert.True(family.Members.Select(v.World.FindNpc).Where(n => n is { IsAlive: true } && n.AgeYears(v.World.CurrentDate) >= 3)
            .All(n => n!.Psyche!.Memories.Any(m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.HouseFire)));

        for (int month = 0; month < 12 && v.World.FindBuilding(house.Id)!.UnderWork is not null; month++) v.Clock.Run(v.World, 24 * 30);
        Assert.True(v.World.FindBuilding(house.Id) is { UnderWork: null }, "a casa não foi erguida de novo");
        Assert.Equal(house.Id, family.Dwelling);
    }

    [Fact]
    public void Who_cannot_get_out_is_hurt_or_dies_and_the_death_has_the_fire_as_cause()
    {
        // ninguém acorda (o dado diz): os que dormem ficam no fogo
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, WakePerStep = 0, NoticeCells = 0, SpreadPerStep = 0 });
        var house = v.SleepingHouse();
        Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 1000);
        v.World.Fire!.Active[0].HeatPm = 1000;
        var inside = v.Sleepers(house.Id.Value).ToList();
        var health = inside.Sum(n => n.Health);
        v.Clock.Tick(v.World, Step);
        Assert.True(inside.Sum(n => n.IsAlive ? n.Health : 0) < health);
        var dead = v.Log.Events.Where(e => e.Kind == WorldEventKind.Accident).ToList();
        Assert.All(dead, e => Assert.Contains("fogo", e.Payload));
    }

    [Fact]
    public void A_burnt_workshop_yields_less_until_its_workers_repair_it()
    {
        var v = new FireWorlds();
        var shop = v.World.Workplaces.First(w => w.Building is not null && w.Employees.Count > 0);
        Assert.Equal(1, Fires.OutputFactor(v.World, shop));
        v.World.Fire!.SetDamage(shop.Building!.Value.Value, 300);
        Assert.Equal(0.7, Fires.OutputFactor(v.World, shop), 6);
        v.World.Fire.SetDamage(shop.Building.Value.Value, 900);
        Assert.Equal(0, Fires.OutputFactor(v.World, shop));
        v.Clock.Run(v.World, 48);
        Assert.True(v.World.Fire.DamageOf(shop.Building.Value.Value) < 900);
    }

    [Fact]
    public void A_grudge_may_set_the_fire_and_when_someone_sees_it_it_is_a_crime_case()
    {
        int seen = 0;
        for (ulong seed = 1; seed <= 12; seed++) // de noite quase ninguém vê: a impunidade é do motor, então conta em várias seeds
        {
            var v = new FireWorlds(seed);
            var victim = v.World.AliveNpcIndex.Alive.First(n => n.Household is { } h && v.World.FindHousehold(h)!.Dwelling is not null);
            var home = v.World.FindHousehold(victim.Household!.Value)!;
            var author = v.World.AliveNpcIndex.Alive.First(n => n.AgeYears(v.World.CurrentDate) > 20 && v.World.FindHousehold(n.Household!.Value)!.Dwelling != home.Dwelling);
            string target = home.Dwelling!.Value.Value.ToString(); // depois do fogo a família pode estar de favor noutra casa
            for (int i = 0; i < 5; i++) Violence.AddGrudge(v.World, author.Id.Value, victim.Id.Value, "agressao", 90, v.World.CurrentDate.TotalHours);
            Arson.Draw(v.World, v.Ctx, v.World.FireRules!, new("criminoso", FireCause.Arson), 1000);
            v.Clock.Run(v.World, 6);
            var start = v.Of(WorldEventKind.FireStarted).First();
            Assert.Equal("criminoso", start[5]);
            Assert.Equal(target, start[4]);
            if (v.World.Crime!.Cases.Any(c => c.Kind == CrimeKind.Arson && c.Offender == author.Id.Value && c.Victim == victim.Id.Value)) seen++;
        }

        Assert.InRange(seen, 1, 12);
    }

    [Fact]
    public void Any_other_system_can_light_a_fire_by_the_same_rule_with_its_own_cause()
    {
        var v = new FireWorlds();
        long cause = v.Ctx.LogEvent(WorldEventKind.OutbreakStarted, "x");
        var fire = Fires.Ignite(v.World, v.Ctx, "meteoro", v.SleepingHouse().Position!.Value, heatPm: 700, causeEventId: cause)
            ?? Fires.IgniteBuilding(v.World, v.Ctx, "meteoro", v.SleepingHouse(), 700, cause);
        Assert.Equal(700, fire!.HeatPm);
        Assert.Equal(cause, v.Log.Events.Single(e => e.Kind == WorldEventKind.FireStarted).CauseEventId);
        Assert.Null(Fires.IgniteBuilding(v.World, v.Ctx, "meteoro", v.World.FindBuilding(new BuildingId(fire.Target))!)); // já queima
    }

    // ---------------------------------------------------------------- dado

    [Theory]
    [InlineData("""{"StepMinutes": 7}""", "Fire.StepMinutes")]
    [InlineData("""{"Causes": [{"Id": "a", "Kind": "magia"}]}""", "Fire.Causes[a].Kind")]
    [InlineData("""{"Causes": [{"Id": "a", "Kind": "hearth", "Rate": -1}]}""", "Fire.Causes[a].Rate")]
    [InlineData("""{"Fuels": {"WoodsPm": 2000}}""", "Fire.Fuels.WoodsPm")]
    [InlineData("""{"WetFactor": 2}""", "Fire.WetFactor")]
    [InlineData("""{"HelpWill": 2}""", "Fire.HelpWill")]
    [InlineData("""{"VoiceWake": 2}""", "Fire.VoiceWake")]
    [InlineData("""{"RadiantPush": -1}""", "Fire.RadiantPush")]
    [InlineData("""{"CarryMps": 0}""", "Fire.CarryMps")]
    [InlineData("""{"RescueBelowPm": -5}""", "Fire.RescueBelowPm")]
    [InlineData("""{"Causes": [{"Id": "a", "Kind": "hearth", "Hours": [25]}]}""", "Fire.Causes[a].Hours")]
    [InlineData("""{"Igniting": [{"Type": "", "HeatPmPerDamage": 5}]}""", "Fire.Igniting")]
    [InlineData("""{"Igniting": [{"Type": "calor", "HeatPmPerDamage": -5}]}""", "Fire.Igniting")]
    [InlineData("""{"ImpactHeatPm": 0}""", "Fire.ImpactHeatPm")]
    [InlineData("""{"Faisca": 2}""", "Faisca")]
    [InlineData("""{"Brigade": {"ArrivesMinutes": -1, "LitresPerMinute": 5}}""", "Fire.Brigade")]
    public void Bad_data_fails_at_the_border_naming_the_field(string block, string field)
    {
        var loaded = WorldRulesScenarioLoader.LoadFire($$"""{"Fire": {{block}}}""");
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void An_absent_or_disabled_block_is_off_and_an_empty_one_uses_the_defaults()
    {
        Assert.Null(WorldRulesScenarioLoader.LoadFire("{}").Value);
        Assert.Null(WorldRulesScenarioLoader.LoadFire("""{"Fire": {"Enabled": false}}""").Value);
        Assert.Equal(6, WorldRulesScenarioLoader.LoadFire("""{"Fire": {}}""").Value!.Causes.Count);
    }
}
