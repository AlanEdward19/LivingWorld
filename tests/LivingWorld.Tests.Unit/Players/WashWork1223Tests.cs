using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1223: quem chega sem casa, sem parente e sem moeda acha onde se lavar antes de perder a saúde, e paga com o próprio tempo.</summary>
public class WashWork1223Tests(ITestOutputHelper output)
{
    private const int HealthFloor = 40;

    private static JsonObject Critical() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone().AsObject();

    private static string Scenario(ulong seed, Action<JsonObject>? change = null)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        if (change is null) return root.ToJsonString();
        var critical = Critical();
        change(critical);
        root["NeedCritical"] = critical;
        return root.ToJsonString();
    }

    /// <summary>A recém-chegada, solta: sem casa, sem parente e sem jogador.</summary>
    private static (WorldState World, WorldClock Clock, Npc Npc) Newcomer(ulong seed, Action<JsonObject>? change = null)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(seed, change));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        clock.Run(world, 24);
        var service = new PlayerService(new AllEvents());
        Assert.True(service.Incarnate(world, world.Npcs.Single(n => n.Name == "Dona Lúcia").Id, "alan").IsSuccess);
        service.Logout(world, "alan");
        var npc = service.Character(world, "bia", new CharacterSpec(world.Cities.First().Id.Value, Seed: 1)).Value!;
        npc.ReleaseController();
        return (world, clock, npc);
    }

    private static void Hours(WorldState world, WorldClock clock, int hours)
    {
        var (step, ticks) = world.Players.Time.CapStep(WorldMillis.PerHour);
        clock.Run(world, ticks * hours, step);
    }

    private static (int Health, bool Frozen, int Filthy, bool Sick) TenDays(ulong seed, Action<JsonObject>? change)
    {
        var (world, clock, npc) = Newcomer(seed, change);
        bool frozen = false, sick = false;
        int filthy = 0;
        double line = HomeLife.HealthLine(world, "hygiene")!.Value;
        for (int h = 0; h < 240 && npc.IsAlive; h++)
        {
            Hours(world, clock, 1);
            frozen |= WeatherSystem.RoughNightC(world, npc) is < 0;
            if (Clean(world, npc) < line) filthy++;
            sick |= Illness.CaseOf(world, npc) is not null;
        }
        return (npc.IsAlive ? npc.Health : 0, frozen, filthy, sick);
    }

    private static (int Health, bool Frozen, int Filthy, bool Sick)[] Seeds(Action<JsonObject>? change)
    {
        var all = new (int, bool, int, bool)[24];
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => all[i] = TenDays((ulong)i + 1, change));
        return all;
    }

    /// <summary>O aceite: nas 24 sementes, dez dias sem casa e sem jogador acabam com a saúde no piso ou acima (fora a noite de geada ao relento) e menos de um dia
    /// abaixo da linha em que a sujeira adoece. Sem a regra, a maioria passa dias assim. (Até a #1150 a sujeira tirava saúde a cada hora, e o controle acabava abaixo do piso.)</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_every_seed_the_newcomer_without_a_home_keeps_her_health_and_stays_clean_for_ten_days()
    {
        var with = Seeds(null);
        var without = Seeds(critical => Assert.True(critical.Remove("washWork")));
        output.WriteLine($"horas imunda: {string.Join(' ', with.Select(x => x.Filthy))}; sem: {string.Join(' ', without.Select(x => x.Filthy))}; doentes {with.Count(x => x.Sick)} e {without.Count(x => x.Sick)}");
        output.WriteLine($"com a regra: {string.Join(' ', with.Select(r => r.Health))}; sem: {string.Join(' ', without.Select(r => r.Health))}; geada: {with.Count(r => r.Frozen)}");

        Assert.All(with, r => Assert.True(r.Frozen || r.Health >= HealthFloor, $"saúde {r.Health}"));
        Assert.True(with.Count(r => !r.Frozen) >= 20, "quase todas as sementes têm de valer");
        Assert.All(with, r => Assert.True(r.Filthy < 24, $"{r.Filthy} horas imunda"));
        Assert.True(without.Count(r => r.Filthy >= 24) >= 12, "controle: sem a regra a maioria passa dias imunda");
    }

    /// <summary>Na banca, sem moeda, sem água e suja, pronta para o serviço.</summary>
    private static (WorldState World, WorldClock Clock, Npc Npc, Workplace Stall, TickContext Ctx) AtTheStall(Action<JsonObject>? change = null)
    {
        var (world, clock, npc) = Newcomer(5, change);
        LivingWorld.Simulation.Population.Family.SoloHousehold.EnsureFor(world, npc);
        var water = Water(world);
        var stall = world.Workplaces.First(w => !w.Closed && w.Prices.ContainsKey(water) && w.Stock.GetValueOrDefault(water) > 10);
        npc.ExitBuilding();
        npc.MoveTo(stall.Location, world.CurrentDate.TotalHours);
        npc.TryDebitWallet(npc.Wallet);
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetHunger(95, world.CurrentDate.TotalHours);
        npc.SetThirst(95, world.CurrentDate.TotalHours);
        HomeLife.Add(world, npc, "hygiene", 20 - HomeLife.Value(world, npc, "hygiene", now)!.Value, now);
        return (world, clock, npc, stall, new TickContext(world, world.Rng, world.Scheduler, new AllEvents()));
    }

    private static ResourceType Water(WorldState world) => new(world.EconomyRules.WaterResourceId);

    private static double Clean(WorldState world, Npc npc) => HomeLife.Value(world, npc, "hygiene", world.CurrentDate.TotalMilliseconds)!.Value;

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount);

    /// <summary>#1534: de estômago vazio ela desmaia quase toda hora; a compra, que leva uma, recomeçava do zero a cada queda e ela passava o dia na banca com moeda no bolso, sem comer.</summary>
    [Fact]
    public void Fainting_from_hunger_at_the_stall_does_not_start_the_purchase_over()
    {
        var (world, clock, npc, stall, ctx) = AtTheStall();
        npc.CreditWallet(new Money(30));
        npc.SetCurrentActionAtMs(ActionType.Buy, world.CurrentDate.TotalMilliseconds);
        var (step, ticks) = world.Players.Time.CapStep(WorldMillis.PerHour);
        int falls = 0;
        bool ate = false;
        for (int i = 1; i <= 4 * ticks && !ate; i++)
        {
            if (npc.HungerAt(world.CurrentDate.TotalHours) > 0) npc.SetHunger(0, world.CurrentDate.TotalHours);
            if (i * 6 % (ticks * 5) < 6)
            {
                Fainting.Overcome(world, ctx, npc);
                if (Fainting.Down(npc)) falls++;
            }
            clock.Run(world, 1, step);
            ate = npc.Wallet.Amount < 30;
        }

        output.WriteLine($"quedas {falls}, comprou {ate}, ação {npc.CurrentAction}");
        Assert.True(falls > 0, "a cena precisa da queda");
        Assert.True(ate, "em quatro horas na banca, com moeda, ela não comprou");
    }

    [Fact]
    public void An_hour_of_help_pays_for_the_bath_without_moving_a_coin_and_the_water_leaves_the_stall()
    {
        var (world, _, npc, stall, ctx) = AtTheStall();
        long before = stall.Stock.GetValueOrDefault(Water(world)), coins = Coins(world), treasury = stall.Treasury.Amount;

        Assert.True(WashWork.Begin(world, ctx, npc, stall));

        var busy = PlayerTasks.Of(world, npc)!;
        Assert.Equal((WashWork.Action, 60 * 60_000L), (busy.Action, busy.TotalMs));
        Assert.Equal(before, stall.Stock.GetValueOrDefault(Water(world))); // a água só sai no fim
        Assert.True(Clean(world, npc) < 25);

        WashWork.End(world, npc, npc.BodyTask!.StartedAtMs);

        Assert.Null(npc.BodyTask);
        Assert.True(Clean(world, npc) > 95);
        Assert.Equal(before - 2, stall.Stock.GetValueOrDefault(Water(world)));
        Assert.Equal((coins, treasury, 0L), (Coins(world), stall.Treasury.Amount, npc.Wallet.Amount));
    }

    [Fact]
    public void Who_leaves_before_the_end_gets_no_bath_and_the_stall_keeps_the_water()
    {
        var (world, _, npc, stall, ctx) = AtTheStall();
        long before = stall.Stock.GetValueOrDefault(Water(world));
        Assert.True(WashWork.Begin(world, ctx, npc, stall));
        long started = npc.BodyTask!.StartedAtMs;

        Assert.True(PlayerTasks.Interrupt(world, ctx, npc).IsSuccess);
        WashWork.End(world, npc, started); // o fim marcado ainda chega

        Assert.True(Clean(world, npc) < 25);
        Assert.Equal(before, stall.Stock.GetValueOrDefault(Water(world)));
    }

    [Fact]
    public void Who_can_pay_is_too_young_or_has_an_order_is_not_put_to_work()
    {
        var (world, _, npc, stall, ctx) = AtTheStall();
        npc.CreditWallet(new Money(50));
        Assert.False(WashWork.Begin(world, ctx, npc, stall));

        var (young, _, child, childStall, childCtx) = AtTheStall(critical => critical["washWork"]!["minAgeYears"] = 100);
        Assert.False(WashWork.Begin(young, childCtx, child, childStall));

        var (ordered, _, body, bodyStall, bodyCtx) = AtTheStall();
        body.SetControlledAction(ActionType.Buy);
        Assert.False(WashWork.Begin(ordered, bodyCtx, body, bodyStall));
    }

    [Fact]
    public void The_bath_outdoors_rinses_the_dirty_clothes_and_wears_them()
    {
        var (world, _, npc, stall, ctx) = AtTheStall();
        long now = world.CurrentDate.TotalMilliseconds;
        Wardrobe.Seed(world, npc);
        Wardrobe.Dress(world, npc, Wardrobe.Rules(world)!, now);
        var state = npc.Wardrobe!;
        npc.SetWardrobe(state with { Items = [.. state.Items.Select(g => g.Id == state.Worn ? g with { WornMs = 40L * WorldMillis.PerHour } : g)] });
        Wardrobe.Sweat(world, npc, now);
        double dirtyRate = npc.ExtraNeeds!["hygiene"].DecayRatePerHour, condition = npc.Wardrobe!.WornGarment!.Condition;

        Assert.True(WashWork.Begin(world, ctx, npc, stall));
        WashWork.End(world, npc, npc.BodyTask!.StartedAtMs);

        Assert.True(npc.ExtraNeeds!["hygiene"].DecayRatePerHour < dirtyRate);
        Assert.Equal(0, npc.Wardrobe!.WornGarment!.WornMs);
        Assert.True(npc.Wardrobe.WornGarment.Condition < condition);
    }

    [Fact]
    public void A_world_saved_in_the_middle_of_the_help_reopens_the_same_and_ends_the_same()
    {
        var (world, clock, npc, stall, ctx) = AtTheStall();
        Assert.True(WashWork.Begin(world, ctx, npc, stall));
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));

        Hours(world, clock, 3);
        Hours(reopened, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents()), 3);

        Assert.True(Clean(world, npc) > 60);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }

    [Theory]
    [InlineData("minutes", 0)]
    [InlineData("minAgeYears", -1)]
    [InlineData("sleepAbove", 101)]
    [InlineData("label", 3)]
    public void A_wrong_value_is_refused_by_name(string field, int value)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(1, critical => critical["washWork"]![field] = value));

        Assert.False(loaded.IsSuccess);
        Assert.Contains($"washWork.{field}", loaded.Error);
    }
}
