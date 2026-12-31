using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#745: os móveis e os objetos da casa queimam na proporção do estrago, com o valor contado, e a família repõe o que faltou pelo plano de compras.</summary>
public class FireBelongingsTests
{
    private const int Step = 300_000;

    /// <summary>A casa do sandbox com fogo que ninguém apaga, a queimar <paramref name="perStep"/> milésimos por passo.</summary>
    private static (WorldState World, WorldClock Clock, Household Home, Building House) Scene(int perStep = 100, bool burnt = true)
    {
        var root = SandboxFixtures.Parse();
        if (!burnt)
        {
            var plan = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
            Assert.True(plan["goals"]!.AsObject().Remove("burnt"));
            root["DayPlan"] = plan;
        }

        root["Seed"] = 263;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        world.UseFire(FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, RuinPm = 1000, BurnPmPerStep = perStep, HarmMin = 0, HarmMax = 0 });
        clock.Run(world, 24);
        var home = world.FindHousehold(world.Npcs.Single(n => n.Name == "Rafael").Household!.Value)!;
        return (world, clock, home, world.FindBuilding(home.Dwelling!.Value)!);
    }

    private static TickContext Ctx(WorldState w) => new(w, w.Rng, w.Scheduler, new FireWorlds.Sink());

    /// <summary>As peças de pé que a loja vende, com as do depósito.</summary>
    private static int Sold(WorldState w, Building house) =>
        HomeFurniture.Of(house, w.ObjectCatalog!).Count(p => p.Spot is not null && w.ObjectCatalog!.Home!.Item(p.Id) is not null)
        + (house.Edit?.Parcels.Count(p => p.Where == "depot") ?? 0);

    private static ActiveFire Burn(WorldState world, WorldClock clock, Building house, int untilPm)
    {
        var fire = Fires.IgniteBuilding(world, Ctx(world), "cozinha", house, 500)!;
        for (int i = 0; i < 200 && fire.BurntPm < untilPm && world.Fire!.Active.Contains(fire); i++) clock.Tick(world, Step);
        return fire;
    }

    [Fact]
    public void The_furniture_burns_with_the_house_and_what_it_was_worth_is_counted()
    {
        var (world, clock, _, house) = Scene();
        var shop = world.ObjectCatalog!.Home!;
        int before = Sold(world, house);
        Assert.True(before >= 5, $"só {before} peças da loja");
        var fire = Burn(world, clock, house, 500);

        int lost = before - Sold(world, house);
        int share = fire.BurntPm / 100 * 100;
        Assert.InRange(share, 500, 900);
        Assert.InRange(lost, Math.Max(1, before * share / 1000 - 5), before * share / 1000); // de décimo em décimo, para baixo
        Assert.Equal(lost, fire.GoodsLost);
        Assert.Equal(lost, house.Edit!.Burnt!.Count);
        Assert.Equal(fire.GoodsValue, house.Edit.Burnt.Sum(b => b.Value));
        Assert.All(house.Edit.Burnt, b => Assert.True(b.Value > 0 && shop.Item(b.Id) is not null));

        Assert.Equal(house.Edit.Burnt, house.Edit.Copy().Burnt); // a obra do morador (#1365) trabalha numa cópia: o que falta repor segue nela

        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
        Assert.Equal(house.Edit.Burnt, again.FindBuilding(house.Id)!.Edit!.Burnt);
    }

    /// <summary>#1365 com #745 e #754: numa casa em chamas ou interditada não se constrói nem se desfaz, e a obra de antes do fogo não devolve o dinheiro depois dele.</summary>
    [Theory]
    [InlineData("fogo")]
    [InlineData("interdição")]
    public void No_work_is_done_or_refunded_in_a_burning_or_closed_house(string what)
    {
        var (world, clock, home, house) = Scene();
        var body = world.FindNpc(home.Members[0])!;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var service = new LivingWorld.Simulation.Players.PlayerService(new FireWorlds.Sink());
        Assert.True(service.Incarnate(world, body.Id, "alan", LivingWorld.Domain.Population.PossessionMode.Full).IsSuccess);
        body.CreditWallet(new LivingWorld.Domain.Shared.Money(5000));
        string? Try(string verb) => HomeCommands.Check(world, body, house.Id.Value, verb).Error?.Replace("conflict: ", "");
        Assert.True(HomeCommands.Apply(world, Ctx(world), body, house.Id.Value, "roof:hipped").IsSuccess);
        Assert.Null(Try("undo"));
        string[] works = ["undo", "roof:slate", "storey:add", "room:bedroom:0:1:1:3:3", "wall:0:1:1:2:1", "window:0:0:0:0:1", "sell:0"];

        if (what == "fogo")
        {
            var fire = Fires.IgniteBuilding(world, Ctx(world), "cozinha", house, 500)!;
            Assert.All(works, w => Assert.Equal("a casa está pegando fogo", Try(w)));
            for (int i = 0; i < 200 && fire.BurntPm < 300; i++) clock.Tick(world, Step);
            fire.HeatPm = 0;
            clock.Tick(world, Step);
            Assert.False(Fires.Uninhabitable(world, house.Id.Value));
            Assert.Equal(house.Id, home.Dwelling); // a casa estragada segue de pé e de quem mora nela
        }
        else
        {
            (world.Ground!.Closed ??= []).Add(house.Id.Value);
            Assert.All(works, w => Assert.Equal("a casa está interditada até o conserto acabar", Try(w)));
            world.Ground.Closed = null;
            FireLosses.Empty(world, Ctx(world), house, [], "dano");
        }

        Assert.Equal("não há o que desfazer", Try("undo"));
        Assert.Equal("hipped", house.Edit!.Roof); // a obra fica; só o dinheiro não volta
    }

    [Fact]
    public void The_family_buys_back_what_the_fire_took()
    {
        var (world, clock, home, house) = Scene();
        var fire = Burn(world, clock, house, 300);
        fire.HeatPm = 1; // apagado
        for (int i = 0; i < 50 && world.Fire!.Burning; i++) clock.Tick(world, Step);
        Assert.False(world.Fire!.Burning);
        Assert.NotNull(house.Edit!.Burnt);
        int missing = house.Edit.Burnt.Count;
        foreach (var id in home.Members) world.FindNpc(id)!.CreditWallet(new LivingWorld.Domain.Shared.Money(20_000));
        var first = house.Edit.Burnt.Select(b => b.Id).ToHashSet();
        var bought = new HashSet<string>();
        for (int day = 0; day < 40 && (house.Edit.Burnt?.Count ?? 0) > missing / 2; day++)
        {
            clock.Run(world, 24);
            foreach (var piece in house.Edit.Added.Where(a => !a.Gone)) bought.Add(piece.Id);
        }

        Assert.True((house.Edit.Burnt?.Count ?? 0) <= missing / 2, $"faltavam {missing}, faltam {house.Edit.Burnt?.Count}");
        Assert.True(bought.Overlaps(first));
    }

    [Fact]
    public void A_wrong_rule_for_buying_back_is_refused_where_it_is_read()
    {
        var root = SandboxFixtures.Parse();
        var plan = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        plan["goals"]!["burnt"] = System.Text.Json.Nodes.JsonNode.Parse("""{"chance": 200, "reason": "x"}""");
        root["DayPlan"] = plan;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("goals.burnt", loaded.Error);
    }

    [Fact]
    public void What_the_house_invented_burns_too_but_not_what_is_for_sale()
    {
        var v = new FireWorlds(rules: FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, RuinPm = 1000, BurnPmPerStep = 200 });
        v.Weather(true);
        var house = v.SleepingHouse();
        var home = v.World.Households.First(h => h.Dwelling == house.Id && !h.IsEmpty);
        var ledger = v.World.Invention!;
        long far = v.Ctx.CurrentTick + 100_000;
        int design = ledger.Designs.Count > 0 ? ledger.Designs[0].Id : 1;
        var mine = Enumerable.Range(0, 10).Select(_ => ledger.NextItemId++).ToList();
        foreach (long id in mine) ledger.Items.Add(new CraftedItem(id, design, home.Id.Value, home.City, v.Ctx.CurrentTick, far, 900, MarketId: id == mine[^1] ? 1 : null));
        ledger.Touch();
        var fire = Burn(v.World, v.Clock, house, 1000);
        Assert.True(fire.BurntPm >= 500, $"queimou {fire.BurntPm}");
        var left = ledger.Items.Where(i => mine.Contains(i.Id)).Select(i => i.Id).ToList();
        Assert.Contains(mine[^1], left);
        Assert.InRange(left.Count, 1, 7);
        Assert.Equal(10 - left.Count, fire.GoodsLost);
    }

    /// <summary>O save de antes desta regra traz o catálogo dele, sem <c>goals.burnt</c>: nada se perde que a família não tenha como repor.</summary>
    [Fact]
    public void A_world_without_the_rule_for_buying_back_loses_no_furniture()
    {
        var (world, clock, _, house) = Scene(burnt: false);
        int before = Sold(world, house);
        var fire = Burn(world, clock, house, 500);
        Assert.Equal((before, 0), (Sold(world, house), fire.GoodsLost));
        Assert.Null(house.Edit?.Burnt);
    }
}
