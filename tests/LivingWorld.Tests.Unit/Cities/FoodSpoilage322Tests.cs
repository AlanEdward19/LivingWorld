using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#322 (AD-270): a comida da despensa estraga (validade por lugar de guarda, em dado), a geladeira sem luz deixa de guardar, quem cheira o estragado joga fora e quem come
/// passa mal pelo gancho dos sintomas (#320: <c>food-poisoning</c>), vomitando no banheiro. Antes: a despensa nunca estragava (14 dias, 800 → 715 sem perda nenhuma).</summary>
public class FoodSpoilage322Tests
{
    private const int Meal = 3;

    private sealed record Tally(long Sick, long Wasted, long WastedCoins, long Eaten, long EatenCoins, int Episodes, string MarinaStorage);

    /// <summary>Anda <paramref name="days"/> dias; com <paramref name="cut"/>, a conta de luz de toda casa fica cortada (a geladeira para) do começo ao fim.</summary>
    private static Tally Measure(ulong seed, int days, bool cut, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var episodes = new HashSet<(long, long)>();
        Live(run, days, w =>
        {
            if (cut && w.Careers is { } ledger)
                foreach (var bill in ledger.Bills)
                    if (bill.Bill == "luz" && !bill.Cut) { bill.Cut = true; FoodSpoilage.Restorage(w, bill.Household, w.CurrentDate.TotalMilliseconds); }
            foreach (var n in w.Npcs)
                if (n.Symptoms is { } s)
                    foreach (var e in s.Episodes)
                        if (e.Cause == "food-poisoning") episodes.Add((n.Id.Value, e.StartMs));
        });
        var houses = run.World.Food!.Houses;
        var marina = CareerViews.Of(run.World, run.Marina)!.Food!.Account;
        return new Tally(houses.Sum(h => h.Sick), houses.Sum(h => h.Wasted), houses.Sum(h => h.WastedMilli) / 1000, marina.Eaten, marina.EatenCoins, episodes.Count, marina.Storage);
    }

    /// <summary>#380: no dado inteiro de hoje, sem isolar o teste das regras da compra e da companhia. Adoecer é um sorteio por refeição estragada (<c>Spoilage.sick</c>), e uma ou duas sementes
    /// podiam dar zero por acaso: soma muitas, com o mesmo piso por semente de antes (1 em 2). #341: com a chegada na hora (#607) a média caiu para 0,6 por semente, com o tempo único do bairro (56 em 96 sementes) ou com o
    /// das regiões (59), e oito sementes eram um sorteio (3 e 5): agora são 48, com 31.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void Without_power_the_fridge_stops_the_food_spoils_and_someone_gets_sick_and_with_it_nobody_does()
    {
        ulong[] seeds = [275, 11, 280, 5, 99, 272, 273, 274, .. Enumerable.Range(1, 42).Select(i => (ulong)i).Where(i => i is not (5 or 11))];
        Assert.Equal(48, seeds.Length);
        long sick = 0, episodes = 0, sickToday = 0, episodesToday = 0;
        // #1234: e sem a pia nova do vizinho (com ela são 22 em 48, e o piso é 24)
        // #349: o piso (1 em 2) é do mundo em que foi medido, com a despensa parada durante o turno. Com a marmita, o que sobrou da véspera vai para o almoço antes de passar (a casa come 25% mais da despensa) e a
        // feira traz o fresco mais novo: em 32 sementes sem luz, 36 intoxicações sem a comida de fora e 16 com ela. O sandbox de hoje segue estragando em toda semente e adoecendo gente, contra zero com luz
        foreach (var (seed, before, dark) in seeds.AsParallel().AsOrdered().WithDegreeOfParallelism(4)
                     .Select(s => (s, Measure(s, 14, cut: true, root => SandboxFixtures.WithoutEssentials1234(SandboxFixtures.WithoutMealsOut349(root))), Measure(s, 14, cut: true))).ToList()) // um mundo por semente, sem nada em comum
        {
            sick += before.Sick;
            episodes += before.Episodes;
            sickToday += dark.Sick;
            episodesToday += dark.Episodes;

            Assert.Equal("room", dark.MarinaStorage);
            Assert.True(dark.Wasted > 0 && dark.WastedCoins > 0, $"sem luz nada foi para o lixo (semente {seed})");
            Assert.True(dark.EatenCoins > 0); // o custo do que se comeu aparece na conta da casa
        }

        foreach (var seed in seeds[..2])
        {
            var normal = Measure(seed, 14, cut: false);
            Assert.Equal("fridge", normal.MarinaStorage);
            Assert.Equal(0, normal.Sick); // 14 dias normais: com a geladeira ligada, ninguém se intoxica (antes desta issue nada estragava)
            Assert.Equal(0, normal.Episodes);
            Assert.True(normal.Eaten > 0 && normal.EatenCoins > 0, "a conta da comida da casa ficou vazia");
        }

        Assert.True(sick >= seeds.Length / 2 && episodes >= seeds.Length / 2, $"sem luz só {sick} intoxicações e {episodes} mal-estares em {seeds.Length} sementes");
        Assert.True(sickToday > 0 && episodesToday > 0, $"no sandbox de hoje, sem luz, ninguém adoeceu em {seeds.Length} sementes");
    }

    [Fact]
    public void Fourteen_normal_days_with_the_fridge_on_the_third_seed_have_almost_no_food_poisoning()
    {
        // #505 (AD-365): sem a validade por tipo: com ela o peixe e o frango passam em 2 a 3 dias na geladeira e parte vai ao lixo (5 unidades em 14 dias nesta semente), o que
        // FoodKinds505Tests mede; aqui, a geladeira ligada contra a desligada com o fresco de 7 dias
        var normal = Measure(280, 14, cut: false, root => SandboxFixtures.WithoutKindLife505(root));

        Assert.True(normal.Sick <= 1, $"{normal.Sick} intoxicações em 14 dias com a geladeira ligada");
        Assert.Equal(0, normal.Wasted);
        Assert.True(normal.Eaten > 0 && normal.EatenCoins > 0);
    }

    /// <summary>Põe na despensa da casa de Marina duas refeições claramente estragadas (o desgaste além de <c>obviousAt</c>), com a comida crua ainda na despensa.</summary>
    private static (Run Run, HouseFood House, LivingWorld.Domain.Population.Family.Household Household) WithRottenMeal(int startHour)
    {
        var run = Couple(body: false, startHour, 275);
        var world = run.World;
        while (world.Food is null) run.Host.Cycle(run.Service); // a primeira hora cheia abre o livro da comida
        var household = world.FindHousehold(run.Marina.Household!.Value)!;
        var house = world.Food.Of(household.Id.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        household.Deposit(new ResourceType(Meal), 2);
        house.Lots.Add(new FoodLot { Seq = world.Food.NextSeq++, Resource = Meal, Units = 2, Wear = 2.0, AtMs = now, UnitCostMilli = 5000 });
        world.FoodChanged();
        return (run, house, household);
    }

    [Fact]
    public void The_clearly_spoiled_meal_is_refused_while_there_is_other_food_and_eaten_only_by_the_starving_with_nothing_else()
    {
        var (run, house, household) = WithRottenMeal(7);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        long meals = household.Stock.GetValueOrDefault(new ResourceType(Meal));

        Assert.Equal(meals - 2, FoodSpoilage.Usable(world, marina, household, Meal, now)); // com comida crua em casa, o fedido não conta
        Assert.Equal(meals - 2, FoodSpoilage.UsableStock(world, household, Meal, now)); // nem para cozinhar ou para a lista de compras

        household.Withdraw(new ResourceType(1), household.Stock.GetValueOrDefault(new ResourceType(1)));
        household.Withdraw(new ResourceType(Meal), meals - 2);
        marina.SetBuiltinNeedAtMs("hunger", 5, now);
        Assert.Equal(2, FoodSpoilage.Usable(world, marina, household, Meal, now)); // faminta e sem mais nada: come mesmo assim
        marina.SetBuiltinNeedAtMs("hunger", 60, now);
        Assert.Equal(0, FoodSpoilage.Usable(world, marina, household, Meal, now));
        Assert.True(house.Lots.Count > 0);
    }

    [Fact]
    public void Nobody_eats_the_clearly_spoiled_meal_when_there_is_other_food_it_goes_to_the_trash()
    {
        var (run, house, _) = WithRottenMeal(18);
        var world = run.World;
        bool threw = false, ateAnyway = false;
        Live(run, 1, w => // o livro guarda os últimos avisos (noticeKeep): olha a cada passo
        {
            threw |= w.Careers?.Notices.Any(n => n.Kind == "food-threw" && n.Household == house.Household) == true;
            ateAnyway |= w.Careers?.Notices.Any(n => n.Kind == "food-ateAnyway") == true;
        });

        Assert.True(house.Wasted >= 2, $"o estragado não foi para o lixo ({house.Wasted})");
        Assert.Equal(0, house.Sick);
        Assert.DoesNotContain(world.Npcs, n => n.Symptoms?.Episodes.Any(e => e.Cause == "food-poisoning") == true);
        Assert.False(ateAnyway);
        Assert.True(threw, "quem jogou fora não avisou a casa");
    }

    [Fact]
    public void Food_poisoning_makes_the_body_run_to_the_toilet_and_vomit_and_the_control_does_not()
    {
        static (bool Vomited, bool Notice) Night(bool poisoned)
        {
            var run = Couple(body: false, 18, 275);
            var (world, rafael) = (run.World, run.Rafael);
            if (poisoned) Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", world.CurrentDate.TotalMilliseconds));
            bool vomited = false;
            var told = new List<CareerNotice>(); // o livro guarda só os últimos avisos (noticeKeep): o teste os junta enquanto a noite corre
            Live(run, 1, w => { vomited |= rafael.BodyTask is { Action: ObjectUsage.Action, Use: "vomit" }; Symptoms320Tests.Collect(w, told); });
            return (vomited, told.Any(n => n.Kind == "vomited" && n.Npc == rafael.Id.Value));
        }

        Assert.Equal((true, true), Night(poisoned: true));
        Assert.Equal((false, false), Night(poisoned: false));
    }

    [Fact]
    public void The_food_ledger_survives_the_snapshot_byte_for_byte()
    {
        var (run, _, _) = WithRottenMeal(18);
        var world = run.World;
        for (int i = 0; i < 24; i++) run.Host.Cycle(run.Service);

        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.NotNull(loaded.Food);
        Assert.Equal(world.Food!.Houses.Count, loaded.Food!.Houses.Count);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(loaded));
    }

    [Fact]
    public void A_spoilage_block_with_an_unknown_sickness_cause_fails_the_load()
    {
        var root = SandboxFixtures.Parse();
        var catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!.AsObject();
        var spoilage = catalog["Spoilage"]!.DeepClone();
        spoilage["sick"]!["cause"] = "nao-existe";
        root["Spoilage"] = spoilage;

        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains("Spoilage", loaded.Error);
    }
}
