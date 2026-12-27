using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1147: a fome a zero das casas pequenas: o banheiro único que atendia uma pessoa a cada duas horas, a casa sem mesa em que o mantimento não virava comida e o andar de cima vazio com peça sem lugar embaixo.</summary>
public class ZeroHunger1147Tests
{
    /// <summary>O mundo de passo de uma hora na hora <paramref name="hour"/> de um dia comum, com todos de necessidades em dia menos o que o teste baixar.</summary>
    private static (WorldState World, WorldClock Clock, Npc Rafael, Npc Marina) Hourly(ulong seed, int hour)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = hour;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        Assert.False(world.FineTime);
        return (world, clock, world.Npcs.Single(n => n.Name == "Rafael"), world.Npcs.Single(n => n.Name == "Marina"));
    }

    private static double Level(WorldState world, Npc npc, string need) => HomeLife.Value(world, npc, need, world.CurrentDate.TotalMilliseconds) ?? 100;

    private static void Set(WorldState world, Npc npc, string need, double value) =>
        HomeLife.Add(world, npc, need, value - Level(world, npc, need), world.CurrentDate.TotalMilliseconds);

    private static void Content(WorldState world, params Npc[] people)
    {
        foreach (var npc in people)
            foreach (var need in new[] { "hunger", "thirst", "sleep", "bladder", "hygiene", "fun", "social" }) Set(world, npc, need, 95);
    }

    /// <summary>O casal se reveza com a bexiga no fim, uma pessoa por hora, com um vaso só. O vaso que alguém largou na hora passada está livre para quem decide antes dela na seguinte: ninguém passa a
    /// hora esperando uma peça vazia (sem o conserto, 9 das 26 vezes).</summary>
    [Fact]
    public void By_the_hour_nobody_waits_for_a_toilet_someone_already_left()
    {
        int turns = 0, waited = 0;
        foreach (ulong seed in new ulong[] { 275, 11, 263, 264 })
        {
            var (world, clock, rafael, marina) = Hourly(seed, 17);
            for (int h = 0; h < 7; h++)
            {
                var (needy, other) = h % 2 == 0 ? (rafael, marina) : (marina, rafael);
                Content(world, rafael, marina);
                Set(world, needy, "bladder", 5);
                clock.Tick(world);
                if (!CriticalNeeds.AtHomeNow(world, needy) || !CriticalNeeds.AtHomeNow(world, other)) continue;
                turns++;
                if (Level(world, needy, "bladder") < 50 && needy.BodyTask?.Use != "toilet") waited++;
            }
        }

        string seen = $"vezes {turns}, esperou {waited}";
        Assert.True(turns >= 12, seen);
        Assert.True(waited == 0, seen);
    }

    /// <summary>De dia, quem está à toa em casa com a bexiga no fim se alivia dentro da hora, sem esperar a hora cheia para começar um uso de minutos (de noite já era assim, #412). Sem a ida no meio da hora (#1150), que não deixa ninguém chegar a esse ponto.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void By_the_hour_someone_idle_at_home_does_not_wait_for_the_full_hour()
    {
        var world = Altos(out var clock, midHour: false);
        int needy = 0, within = 0;
        for (int h = 0; h < 24 * 40; h++)
        {
            long now = world.CurrentDate.TotalMilliseconds;
            bool day = now / WorldMillis.PerHour % 24 is >= 8 and < 18;
            var idle = !day ? [] : world.Npcs.Where(n => n.IsAlive && n.BodyTask is null && n.CurrentAction == ActionType.Idle && Level(world, n, "bladder") < 14 && CriticalNeeds.AtHomeNow(world, n) && !Rhythm.WantsBed(world, n, now)).ToList();
            clock.Tick(world);
            needy += idle.Count;
            within += idle.Count(n => Level(world, n, "bladder") > 50);
        }

        Assert.True(within > 0, $"{within} de {needy}");
    }

    private static WorldState Altos(out WorldClock clock, bool midHour = true)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs"); // só a cidade
        root["Seed"] = 280;
        if (!midHour)
        {
            var critical = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone();
            Assert.True(critical["interrupt"]!.AsObject().Remove("midHour"));
            root["NeedCritical"] = critical;
        }

        (var world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        return world;
    }

    /// <summary>Sem mesa nem cadeira em casa come-se de pé: o lanche leva o arroz e feijão da despensa. Com a mesa, o lanche segue com a comida fresca e o básico fica para a refeição.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_table_the_snack_serves_the_dry_food_of_the_pantry(bool table)
    {
        var run = Playtest13Tests.Couple(body: false, startHour: 12);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        var home = HomeLife.HomeOf(world, run.Marina)!;
        var house = world.FindHousehold(run.Marina.Household!.Value)!;
        foreach (int resource in new[] { 1, 3 })
            if (house.Stock.GetValueOrDefault(new ResourceType(resource)) is > 0 and var had) Assert.True(house.Withdraw(new ResourceType(resource), had).IsSuccess);
        house.Deposit(new ResourceType(4), 6);
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        var seats = Enumerable.Range(0, pieces.Count).Where(i => world.ObjectCatalog!.Find(pieces[i].Id)?.Uses?.Any(u => u.UntilFull is not null) == true).ToList();
        Assert.NotEmpty(seats);
        if (!table) home.Edit = new HomeEdit { Removed = seats };
        var snack = world.ObjectCatalog!.Find("fridge")!.Uses!.Single(u => u.Id == "snack");
        Assert.Equal(table ? 1 : 4, FoodSpoilage.Served(world, run.Marina, snack, now).Consumes!.Single().Resource);
    }

    /// <summary>A peça do térreo que não coube nele vai para o andar de cima: nenhuma casa de mais de um andar fica sem o vaso, o fogão ou a mesa com o quarto de cima vazio.</summary>
    [Fact]
    public void What_does_not_fit_on_the_ground_floor_goes_upstairs()
    {
        var world = Altos(out _);
        int upstairs = 0;
        foreach (var household in world.Households.Where(h => h.Members.Count > 0))
        {
            if (HomeLife.HomeOf(world, world.FindNpc(household.Head)!) is not { } home) continue;
            var pieces = HomeFurniture.Of(home, world.ObjectCatalog!).Take(world.ObjectCatalog!.FurnishingFor(home.BuildingTypeId).Count).ToList();
            if (!pieces.Any(p => p.Spot is { Floor: > 0 })) continue;
            upstairs++;
            Assert.All(new[] { "toilet", "stove", "table" }, id => Assert.Contains(pieces, p => p.Id == id && p.Spot is not null));
        }

        Assert.True(upstairs > 0, "nenhuma casa pôs peça no andar de cima");
    }
}
