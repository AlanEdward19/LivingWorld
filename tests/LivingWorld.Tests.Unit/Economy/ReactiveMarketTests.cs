using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#170: salário, preço e quadro da oficina reagem ao estado. Os pares são da mesma seed, com e sem o choque (ou a regra).</summary>
public sealed class ReactiveMarketTests
{
    private const int Day = 24, Month = 30 * Day;
    private const int Seeds = 20, Needed = 18;
    private static readonly ResourceType Iron = new(4), Food = new(1);

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock, Sink Sink) Create(ReactiveRules? reactive, ulong seed = 5, int people = 40)
    {
        var (world, clock) = ScenarioRunner.Create(seed, initialPopulation: people, economyRules: ScenarioRunner.DefaultEconomyRules with { Reactive = reactive });
        var sink = new Sink();
        return (world, new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink), sink);
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());
    private static Workplace Farm(WorldState world) => world.Workplaces.First(w => w.LocationType.Id == 1);
    private static Workplace Forge(WorldState world) => world.Workplaces.First(w => w.LocationType.Id == 2);
    private static ShopManagementSystem Manager() => new(ScenarioRunner.DefaultSkillsRules);

    private static long Coin(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    /// <summary>Leva <paramref name="count"/> adultos da fazenda para a ferraria.</summary>
    private static List<Npc> SendToForge(WorldState world, int count)
    {
        var forge = Forge(world);
        var moved = new List<Npc>();
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Id != forge.Owner && n.Employer != forge.Id
            && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult).OrderBy(n => n.Id.Value).Take(count).ToList())
        {
            if (npc.Employer is { } id) { world.FindWorkplace(id)!.Fire(npc.Id); npc.Fire(); }
            Assert.True(forge.Hire(npc.Id).IsSuccess);
            npc.Hire(forge.Id);
            npc.ChangeTrade(new ProfessionType(2), world.CurrentDate.TotalHours);
            moved.Add(npc);
        }
        return moved;
    }

    // ---------------------------------------------------------------- pares de 20 seeds

    [Fact]
    [Trait("Speed", "Slow")]
    public void After_a_forced_harvest_failure_food_gets_dear_before_the_stall_empties_and_people_buy_less()
    {
        var arms = ParallelSeeds.Map(1, Seeds, seed =>
        {
            var normal = Create(ReactiveRules.Default, seed);
            var broken = Create(ReactiveRules.Default, seed);
            normal.Clock.Run(normal.World, 10 * Day);
            broken.Clock.Run(broken.World, 10 * Day);
            var field = broken.World.FindCropAt(Farm(broken.World).Location)!;
            field.TakeBarn(field.Barn * 7 / 10); // a safra que não veio
            bool dearWithStock = false;
            long n0 = normal.World.PurchaseTally.FoodUnits, b0 = broken.World.PurchaseTally.FoodUnits;
            for (int d = 0; d < 180; d++) // meio ano: nos dois primeiros meses a casa ainda come da despensa e a diferença é pequena (em 80 vilas, 0,7 de 15 unidades); até a safra seguinte, um terço a menos
            {
                normal.Clock.Run(normal.World, Day);
                broken.Clock.Run(broken.World, Day);
                dearWithStock |= Farm(broken.World).Prices[Food] > Farm(normal.World).Prices[Food] && Farm(broken.World).Stock.GetValueOrDefault(Food) > 0;
            }
            double perHead((WorldState World, WorldClock Clock, Sink Sink) a, long start) => (a.World.PurchaseTally.FoodUnits - start) / (double)a.World.AliveNpcIndex.Alive.Count;
            return (dearWithStock, Less: perHead(broken, b0) < perHead(normal, n0), Text: $"{perHead(broken, b0):F1}/{perHead(normal, n0):F1}");
        });
        Assert.True(arms.Count(a => a.dearWithStock) >= Needed, $"caro com estoque em {arms.Count(a => a.dearWithStock)}/20");
        Assert.True(arms.Count(a => a.Less) >= Needed, string.Join(" ", arms.Select(a => a.Text)));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_forced_shortage_of_smiths_raises_the_wage_of_the_forge()
    {
        var arms = ParallelSeeds.Map(1, Seeds, seed =>
        {
            int Wage(bool shortage)
            {
                var (world, clock, _) = Create(ReactiveRules.Default, seed);
                clock.Run(world, 10 * Day);
                var forge = Forge(world);
                for (int m = 0; m < 3; m++)
                {
                    if (shortage)
                    {
                        // a ferramenta da fazenda quebra e ninguém mais é ferreiro. O mestre também larga a forja: nesta vila de 40, um só já dá conta da encomenda, e aí não há falta
                        var farm = Farm(world);
                        farm.Withdraw(Iron, farm.Stock.GetValueOrDefault(Iron));
                        forge.Withdraw(Iron, forge.Stock.GetValueOrDefault(Iron));
                        long now = world.CurrentDate.TotalHours;
                        foreach (var id in forge.Employees.ToList()) { forge.Fire(id); world.FindNpc(id)!.Fire(); }
                        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Profession.Id == 2)) npc.ChangeTrade(new ProfessionType(1), now);
                    }
                    Manager().Tick(world, Ctx(world));
                    clock.Run(world, 5 * Day);
                }
                return forge.WagePm;
            }
            return (Short: Wage(true), Normal: Wage(false));
        });
        Assert.True(arms.Count(a => a.Short > a.Normal) >= Needed, string.Join(" ", arms.Select(a => $"{a.Short}/{a.Normal}")));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_forge_whose_orders_fall_lets_hands_go_before_it_goes_broke()
    {
        var arms = ParallelSeeds.Map(1, Seeds, seed =>
        {
            (int LetGo, bool Broke, int Left) Run(ReactiveRules rules)
            {
                var (world, clock, sink) = Create(rules, seed);
                clock.Run(world, 5 * Day);
                var forge = Forge(world);
                foreach (var smith in SendToForge(world, 5)) smith.MarkJobChange(world.CurrentDate.TotalHours);
                Farm(world).Deposit(Iron, 1_000, world.EconomyRules); // a fazenda está servida por anos: a encomenda some
                bool broke = false;
                for (int m = 0; m < 3; m++)
                {
                    foreach (var id in forge.Employees) world.FindNpc(id)!.MarkJobChange(world.CurrentDate.TotalHours); // ninguém sai por conta própria
                    clock.Run(world, Month);
                    broke |= forge.PayrollFailed || forge.Closed;
                }
                int letGo = sink.Events.Count(e => e.Kind == WorldEventKind.Fired && e.Payload.EndsWith(ShopManagementSystem.ShrunkMotive, StringComparison.Ordinal));
                return (letGo, broke, forge.Employees.Count);
            }
            return (On: Run(ReactiveRules.Default), Off: Run(ReactiveRules.Default with { Layoff = null }));
        });
        Assert.True(arms.Count(a => a.On.LetGo > 0 && !a.On.Broke) >= Needed, string.Join(" ", arms.Select(a => a.On)));
        Assert.All(arms, a => Assert.Equal(0, a.Off.LetGo));
    }

    /// <summary>A oficina de quem um jogador conduz não demite nem muda o salário sem ordem dele; solto o corpo, volta a regra.</summary>
    [Fact]
    public void The_shop_of_who_a_player_conducts_keeps_its_hands_and_its_wage()
    {
        var (world, clock, _) = Create(ReactiveRules.Default);
        clock.Run(world, 5 * Day);
        var forge = Forge(world);
        SendToForge(world, 5);
        Farm(world).Deposit(Iron, 1_000, world.EconomyRules); // sem encomenda: a regra soltaria as mãos
        var owner = forge.Owner is { } id ? world.FindNpc(id)! : world.FindNpc(forge.Employees[0])!;
        forge.AssignOwner(owner.Id);
        Assert.True(owner.Incarnate("jogador").IsSuccess);
        var sink = new Sink();
        int hands = forge.Employees.Count, wage = forge.WagePm;
        for (int m = 0; m < 12; m++) Manager().Tick(world, Ctx(world, sink));
        Assert.Equal((hands, wage), (forge.Employees.Count, forge.WagePm));

        owner.ReleaseController();
        for (int m = 0; m < 12; m++) Manager().Tick(world, Ctx(world, sink));
        Assert.True(forge.Employees.Count < hands);
        Assert.NotEqual(wage, forge.WagePm);
    }

    // ---------------------------------------------------------------- salário

    [Fact]
    public void The_more_able_earn_more_and_the_payroll_stays_the_same()
    {
        var (world, clock, _) = Create(ReactiveRules.Default);
        clock.Run(world, 5 * Day);
        var farm = Farm(world);
        long equal = Payroll.Due(world, farm).Sum(d => d.Wage.Amount);
        WageMarket.Reshare(world, ScenarioRunner.DefaultSkillsRules, new WageRules(), farm, []);
        var due = Payroll.Due(world, farm);
        Assert.InRange(due.Sum(d => d.Wage.Amount), equal - due.Count, equal + due.Count); // só o arredondamento de cada um
        var best = due.MaxBy(d => WageMarket.YieldOf(ScenarioRunner.DefaultSkillsRules, d.Npc));
        var worst = due.MinBy(d => WageMarket.YieldOf(ScenarioRunner.DefaultSkillsRules, d.Npc));
        Assert.True(best.Wage.Amount > worst.Wage.Amount, $"{best.Wage.Amount} {worst.Wage.Amount}");
    }

    [Fact]
    public void Wage_falls_more_slowly_than_it_rises_and_stays_within_the_band()
    {
        var rules = new WageRules();
        var (world, clock, _) = Create(ReactiveRules.Default);
        clock.Run(world, 5 * Day);
        var farm = Farm(world);
        long payroll = Payroll.Due(world, farm).Sum(d => d.Wage.Amount);
        farm.SetPrice(Food, 20);
        LaborValueIndexReset(world);
        int up = WageMarket.Next(world, rules, farm, 90, idle: 0, payroll);
        int down = WageMarket.Next(world, rules, farm, 90, idle: 1000, payroll);
        Assert.Equal((1000 + rules.RaisePm, 1000 - rules.CutPm), (up, down));
        farm.SetWagePm(rules.CeilingPm);
        Assert.Equal(rules.CeilingPm, WageMarket.Next(world, rules, farm, 90, idle: 0, payroll));
        farm.SetWagePm(rules.FloorPm);
        Assert.Equal(rules.FloorPm, WageMarket.Next(world, rules, farm, 90, idle: 1000, payroll));
    }

    /// <summary>O índice do valor do trabalho vale o dia: anda um dia para ele ler o preço novo.</summary>
    private static void LaborValueIndexReset(WorldState world) => new WorldClock([]).Run(world, Day);

    // ---------------------------------------------------------------- preço

    [Fact]
    public void The_tool_price_follows_the_queue_and_undercuts_a_rival_but_never_below_cost()
    {
        var (world, clock, _) = Create(ReactiveRules.Default);
        clock.Run(world, 5 * Day);
        var forge = Forge(world);
        long Settle(long stock)
        {
            forge.Withdraw(Iron, forge.Stock.GetValueOrDefault(Iron));
            if (stock > 0) forge.Deposit(Iron, stock, world.EconomyRules);
            for (int d = 0; d < 7 * 60; d++)
            {
                if (CraftPricing.PriceOf(world, forge, Iron, forge.Prices[Iron]) is { } price) forge.SetPrice(Iron, price);
                LaborValueIndexReset(world);
            }
            return forge.Prices[Iron];
        }
        if (forge.Employees.Count == 0) SendToForge(world, 1);
        long served = Settle(900), queued = Settle(0);
        Assert.True(queued > served, $"fila {queued}, servida {served}");
        Assert.InRange(queued, 1, world.EconomyRules.PriceCeiling[Iron.Id]);
    }

    [Fact]
    public void Dear_food_shrinks_the_purchase_and_the_usual_price_does_not()
    {
        var (world, _, _) = Create(ReactiveRules.Default);
        var farm = Farm(world);
        farm.SetUsualFoodPrice(4);
        Assert.Equal(1, CraftPricing.DemandShare(world, farm, 4));
        double dear = CraftPricing.DemandShare(world, farm, 8), dearer = CraftPricing.DemandShare(world, farm, 16);
        Assert.True(1 > dear && dear > dearer && dearer >= new FoodDemandRules().MinShare, $"{dear} {dearer}");
        var off = Create(null).World;
        Farm(off).SetUsualFoodPrice(4);
        Assert.Equal(1, CraftPricing.DemandShare(off, Farm(off), 16));
    }

    // ---------------------------------------------------------------- conservação, snapshot, desligado

    [Fact]
    public void Coin_is_conserved_every_day_and_a_saved_world_goes_on_the_same()
    {
        var (world, clock, _) = Create(ReactiveRules.Default);
        long coin = Coin(world);
        for (int d = 0; d < 65; d++)
        {
            clock.Run(world, Day);
            Assert.Equal(coin, Coin(world));
        }
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(Farm(world).WagePm, Farm(copy).WagePm);
        clock.Run(world, Month);
        new WorldClock(clock.Systems, clock.MaxIterationsPerTick).Run(copy, Month);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
    }

    [Fact]
    public void Without_the_rules_nothing_new_is_written_and_every_wage_is_the_table()
    {
        var (world, clock, _) = Create(null);
        clock.Run(world, Month + 5);
        string json = WorldSnapshot.Serialize(world);
        foreach (var name in new[] { "\"Reactive\"", "\"WageOffPm\"", "\"WageShares\"", "\"SlackMonths\"", "\"UsualFoodPrice\"" })
            Assert.DoesNotContain(name, json, StringComparison.Ordinal);
        Assert.All(world.Workplaces, w => Assert.Equal(1000, WageMarket.PmOf(world, w)));
    }

    [Fact]
    public void A_rule_out_of_its_domain_is_named()
    {
        Assert.Null(ReactiveRules.Default.Invalid());
        Assert.Equal("Wage", new ReactiveRules { Wage = new() { CeilingPm = 1 } }.Invalid());
        Assert.Equal("CraftPrice", new ReactiveRules { CraftPrice = new() { ScarcityMax = 0 } }.Invalid());
        Assert.Equal("FoodDemand", new ReactiveRules { FoodDemand = new() { MinShare = 0 } }.Invalid());
        Assert.Equal("Layoff", new ReactiveRules { Layoff = new() { SlackMonths = 0 } }.Invalid());
    }

    /// <summary>#170: um mundo gravado antes da regra (sem os campos novos no JSON) abre com o mesmo hash e segue andando.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_with_the_same_hash()
    {
        var (world, clock, _) = Create(ReactiveRules.Default);
        clock.Run(world, 35 * 24);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(saved, inRules: false) > 0); // a vila de hoje tem a regra
        string old = WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString()));
        var reopened = JsonNode.Parse(WorldSnapshot.Serialize(WorldSnapshot.Deserialize(saved.ToJsonString())))!;
        // o que entra no hash; os contadores voláteis (ResourceConsumed) já recomeçavam ao abrir
        foreach (var property in WorldSnapshot.ReflectedProperties.Where(p => p.IsDefined(typeof(LivingWorld.Domain.Shared.CanonicalAttribute), false)))
            Assert.Equal("", FirstDifference(saved[property.Name], reopened[property.Name], property.Name));
        var going = WorldSnapshot.Deserialize(reopened.ToJsonString());
        Assert.Equal(old, WorldSnapshot.CanonicalHash(going));
        clock.Run(going, 24);
    }

    /// <summary>Onde os dois JSON diferem primeiro (vazio = iguais).</summary>
    private static string FirstDifference(JsonNode? a, JsonNode? b, string path)
    {
        if (JsonNode.DeepEquals(a, b)) return "";
        if (a is JsonObject x && b is JsonObject y)
            foreach (string key in x.Select(p => p.Key).Union(y.Select(p => p.Key)))
                if (FirstDifference(x[key], y[key], $"{path}.{key}") is { Length: > 0 } inner) return inner;
        if (a is JsonArray m && b is JsonArray n && m.Count == n.Count)
            for (int i = 0; i < m.Count; i++) if (FirstDifference(m[i], n[i], $"{path}[{i}]") is { Length: > 0 } inner) return inner;
        return $"{path}: {a?.ToJsonString()} / {b?.ToJsonString()}";
    }

    private static readonly string[] NewFields = ["Reactive", "WageOffPm", "WageShares", "SlackMonths", "UsualFoodPrice"];

    /// <summary>Tira do JSON os campos que a regra trouxe.</summary>
    private static int Strip(JsonNode? node, bool inRules)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            if (!inRules) foreach (string name in NewFields) if (o.Remove(name)) removed++;
            foreach (var (key, child) in o.ToList()) removed += Strip(child, key == "StreetRules" || inRules);
        }
        else if (node is JsonArray a) foreach (var child in a) removed += Strip(child, inRules);
        return removed;
    }
}
