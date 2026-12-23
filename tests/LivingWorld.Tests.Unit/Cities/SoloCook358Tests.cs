using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Cities.ReadyMeal295Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#358 (AD-303): quem mora só (o comerciante com o fogão profissional) cozinhava as três porções do catálogo, beliscava a comida crua que estava passando (o <c>eatFirst</c> dela, 3, vencia
/// o <c>ready</c> da sobra, 2) e a sobra cozida envelhecia na geladeira. Agora o fogão faz <c>Spoilage.items[].perEater</c> porções por morador (até o que rende; o gasto cai junto) e a comida crua
/// com a sobra da panela em casa (<c>serves</c>) não ganha a vez: vale 1/<c>ready</c> da sobra. Jogador e NPC, a mesma regra.</summary>
public class SoloCook358Tests
{
    private const int Food = 1, Meal = 3;

    /// <summary>O fogão do catálogo rendendo <paramref name="made"/> porções com as mesmas duas unidades cruas (3: o fogão profissional que o comerciante compra, montado em toda casa); o cenário vence por id.</summary>
    private static Action<JsonObject> Stove(int made) => root =>
    {
        var catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var stove = catalog["Objects"]!.AsArray().Single(o => o!["id"]!.ToString() == "stove")!.DeepClone();
        stove["uses"]!.AsArray().Single(u => u!["id"]!.ToString() == "cook")!["produces"]![0]!["quantity"] = made;
        root["objectsFormat"] ??= catalog["objectsFormat"]!.DeepClone();
        root["Objects"] = new JsonArray(stove);
    };

    private static Action<JsonObject> Both(params Action<JsonObject>[] edits) => root => { foreach (var e in edits) e(root); };

    private static TickContext Ctx(Playtest13Tests.Run run) =>
        new(run.World, run.World.Rng, run.World.Scheduler, new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());

    private static void Open(Playtest13Tests.Run run) { while (run.World.Food is null) run.Host.Cycle(run.Service); } // a primeira hora cheia abre o livro da comida

    /// <summary>Quem cozinha (<paramref name="cook"/>) começa o fogão de casa com a fome cheia (ninguém come a panela no meio) e anda até o preparo acabar: (cru gasto, porções feitas).</summary>
    private static (long Raw, long Made) CookOnce(Playtest13Tests.Run run, Npc cook)
    {
        var world = run.World;
        var home = HomeLife.HomeOf(world, cook)!;
        var household = world.FindHousehold(cook.Household!.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var m in household.Members.Select(world.FindNpc)) { m!.SetCurrentActionAtMs(ActionType.Idle, now); m.SetBuiltinNeedAtMs("hunger", 100, now); }
        household.Deposit(new ResourceType(Food), 10);
        world.FoodChanged();
        long raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food)), meal0 = household.Stock.GetValueOrDefault(new ResourceType(Meal));
        int stove = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "stove");
        Assert.True(ObjectUsage.Begin(world, Ctx(run), cook, home.Id.Value, stove, "cook").IsSuccess);
        for (int i = 0; i < 400 && cook.BodyTask is not { Use: "cook", Doing: true }; i++) run.Host.Cycle(run.Service); // o corpo do jogador anda até o fogão
        long raw = raw0 - household.Stock.GetValueOrDefault(new ResourceType(Food));
        for (int i = 0; i < 400 && cook.BodyTask is { Use: "cook" }; i++) run.Host.Cycle(run.Service);
        return (raw, household.Stock.GetValueOrDefault(new ResourceType(Meal)) - meal0);
    }

    /// <summary>O comerciante mora só: com o dado, faz uma porção (uma unidade crua) no fogão que rende três; sem o dado, as três (o bug). O fogão comum (duas) também cai para uma.</summary>
    [Theory]
    [InlineData(3, true, 1L, 1L)]
    [InlineData(3, false, 2L, 3L)]
    [InlineData(2, true, 1L, 1L)]
    [InlineData(2, false, 2L, 2L)]
    public void Who_lives_alone_cooks_one_portion(int made, bool data, long raw, long portions)
    {
        var run = Couple(false, 20, 275, Both(r => SandboxFixtures.WithoutTradesman(r), Stove(made), data ? _ => { } : Without("perEater"))); // #431: quem mora só (o Seu Joaquim antes do filho Paulo)
        Open(run);
        var joaquim = run.World.Npcs.Single(n => n.Name == "Seu Joaquim");
        Assert.Single(run.World.FindHousehold(joaquim.Household!.Value)!.Members);

        Assert.Equal((raw, portions), CookOnce(run, joaquim));
    }

    /// <summary>Controle: o casal segue cozinhando para dois — no fogão comum, como antes (duas cruas); no que rende três, duas porções com uma crua (o gasto cai na proporção, arredondado para o
    /// mais perto: o fogão melhor segue rendendo mais), e não a terceira que envelhecia. NPC e o corpo do jogador.</summary>
    [Theory]
    [InlineData(false, 2, 2L)]
    [InlineData(true, 2, 2L)]
    [InlineData(false, 3, 1L)]
    [InlineData(true, 3, 1L)]
    public void The_couple_still_cooks_for_two(bool body, int made, long raw)
    {
        var run = Couple(body, 20, 275, Stove(made));
        Open(run);

        Assert.Equal((raw, 2L), CookOnce(run, run.Marina));
    }

    /// <summary>A sobra antes do cru: com uma porção pronta em casa e a comida crua passando (o lote a 0,8 da validade), o lanche da geladeira pesa abaixo da mesa e a pessoa senta para a sobra.
    /// Sem <c>serves</c> (o controle), o lanche da crua passando pesa 3 contra 2 da mesa — o comerciante beliscava a crua e a sobra estragava.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_leftover_goes_before_the_raw_food_that_is_passing(bool serves)
    {
        var run = Couple(false, 20, 275, serves ? null : Without("serves"));
        var (joaquim, household, pieces, now) = LeftoverAndPassingRaw(run);
        var catalog = run.World.ObjectCatalog!;
        var snack = catalog.Find("fridge")!.Uses!.Single(u => u.Id == "snack");
        var meal = catalog.Find("table")!.Uses!.Single(u => u.Id == "meal");

        double snackWeight = FoodSpoilage.Priority(run.World, joaquim, snack, now), mealWeight = FoodSpoilage.Priority(run.World, joaquim, meal, now);
        if (!serves) { Assert.Equal((3.0, 2.0), (snackWeight, mealWeight)); return; }
        Assert.Equal((0.5, 2.0), (snackWeight, mealWeight));

        long raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food));
        Assert.NotNull(ObjectUsage.TryCritical(run.World, Ctx(run), joaquim, "hunger"));
        Assert.True(joaquim.BodyTask is { Use: "meal" } task && pieces[task.Piece].Id == "table", $"foi a {joaquim.BodyTask?.Use}");
        Assert.Equal((0L, raw0), (household.Stock.GetValueOrDefault(new ResourceType(Meal)), household.Stock.GetValueOrDefault(new ResourceType(Food))));
    }

    /// <summary>O comerciante em casa, com fome (55) e parado, com uma porção pronta da panela e 4 de comida crua passando (o lote a 0,8 da validade).</summary>
    private static (Npc Joaquim, LivingWorld.Domain.Population.Family.Household Household, List<HomePiece> Pieces, long Now) LeftoverAndPassingRaw(Run run)
    {
        Open(run);
        var world = run.World;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        var home = HomeLife.HomeOf(world, joaquim)!;
        var household = world.FindHousehold(joaquim.Household!.Value)!;
        var house = world.Food!.Of(household.Id.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        household.Withdraw(new ResourceType(Meal), household.Stock.GetValueOrDefault(new ResourceType(Meal)));
        house.Lots.RemoveAll(l => l.Resource == Meal);
        household.Deposit(new ResourceType(Meal), 1); // a sobra da panela, fresca
        household.Deposit(new ResourceType(Food), 4);
        world.FoodChanged();
        FoodSpoilage.Hourly(world, now); // a conferência põe os lotes no livro
        foreach (var lot in house.Lots.Where(l => l.Resource == Food)) { lot.Wear = 0.8; lot.AtMs = now; } // a crua passando (0,75 ≤ 0,8 < 1): ninguém a recusa
        joaquim.SetCurrentActionAtMs(ActionType.Idle, now);
        joaquim.SetBuiltinNeedAtMs("hunger", 55, now);
        return (joaquim, household, HomeFurniture.Of(home, world.ObjectCatalog!).ToList(), now);
    }

    /// <summary>Em 28 dias (o fogão profissional entra nas casas na segunda quinzena), nas casas de quem mora só: a comida crua comida fora do fogão com a sobra cozida em casa e as porções de
    /// refeição que foram para o lixo. Passo a passo: o cru que saiu da despensa e o fogão não gastou (passo sem compra nem lixo), com a sobra boa no começo e ainda no fim do passo (se acabou no passo, ela foi comida e a crua veio depois).
    /// #443 (AD-347): a porção que já nasce estragada (o fogão herdou o ingrediente estragado: <c>FoodSpoilage.Produced</c>) vai para o lixo pelo cru, não pela sobra; conta à parte (<c>Tainted</c>).</summary>
    private static (long RawWithLeftover, long MealsThrown, long Tainted) Solo(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(false, 7, seed, edit);
        var seenTask = new HashSet<(long, long)>();
        var seenNotice = new HashSet<long>();
        var before = new Dictionary<long, (long Raw, long Usable, long Bought, long Wasted)>();
        var seenLot = new HashSet<long>();
        var taint = new Dictionary<long, long>();
        long raw = 0, thrown = 0, tainted = 0;
        Live(run, 28, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            var cooked = new Dictionary<long, long>();
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.BodyTask is not { Doing: true, Use: "cook" or "bake" } task || n.Household is not { } hid || !seenTask.Add((n.Id.Value, task.StartedAtMs))) continue;
                var piece = HomeFurniture.Of(w.FindBuilding(new BuildingId(task.Building))!, w.ObjectCatalog!)[task.Piece];
                var def = FoodSpoilage.Portioned(w, n, w.ObjectCatalog!.Find(piece.Id)!.Uses!.Single(u => u.Id == task.Use)); // #297: cozinhar com capricho também cozinha a crua
                cooked[hid.Value] = cooked.GetValueOrDefault(hid.Value) + def.Consumes!.Where(c => c.Resource == Food).Sum(c => c.Quantity);
            }

            foreach (var h in w.Households)
            {
                if (h.Members.Count != 1 || w.Food?.Of(h.Id.Value) is not { } house) continue;
                foreach (var lot in house.Lots)
                    if (lot.Resource == Meal && seenLot.Add(lot.Seq) && lot.AtMs == now && lot.Wear > 0) taint[h.Id.Value] = taint.GetValueOrDefault(h.Id.Value) + lot.Units; // nasceu do cru estragado
                var cur = (h.Stock.GetValueOrDefault(new ResourceType(Food)), FoodSpoilage.UsableStock(w, h, Meal, now), house.Bought, house.Wasted);
                if (before.TryGetValue(h.Id.Value, out var was) && cur.Bought == was.Bought && cur.Wasted == was.Wasted && was.Usable >= 1 && cur.Item2 >= 1)
                    raw += Math.Max(0, was.Raw - cur.Item1 - cooked.GetValueOrDefault(h.Id.Value));
                before[h.Id.Value] = cur;
            }

            foreach (var notice in w.Careers?.Notices ?? [])
                if (notice.Kind == "food-threw" && seenNotice.Add(notice.Id) && w.FindHousehold(new HouseholdId(notice.Household)) is { Members.Count: 1 } && notice.Text.Contains("refeição"))
                {
                    long units = long.Parse(System.Text.RegularExpressions.Regex.Match(notice.Text, @"(\d+) de").Groups[1].Value), born = Math.Min(units, taint.GetValueOrDefault(notice.Household));
                    taint[notice.Household] = taint.GetValueOrDefault(notice.Household) - born;
                    (thrown, tainted) = (thrown + units - born, tainted + born);
                }
        });
        return (raw, thrown, tainted);
    }

    /// <summary>#386: na madrugada (só o uso curto de até <c>wake.night.maxMin</c> é aceito) quem tem a sobra pronta em casa leva o lanche dela, não da crua (<c>Spoilage.nightServes</c>, dado). A semente 15
    /// acordava de madrugada com fome e comia uma crua com a sobra na geladeira. O achado, por construção: o comerciante dormiu, acorda às 3 h no escuro (antes da hora dele), com fome, a sobra pronta e
    /// a crua passando; o lanche leva (sobra, crua). O controle é o mesmo dado sem o campo. Nos 28 dias, a teoria abaixo (a semente 15 com o dado: nada cru com a sobra em casa).</summary>
    private static (string? Use, long Leftover, long Raw, long Raw0) NightSnack(Action<JsonObject>? edit)
    {
        var run = Couple(false, 20, 275, edit);
        Open(run);
        var joaquim = run.World.Npcs.Single(n => n.Name == "Seu Joaquim");
        long Hour() => run.World.CurrentDate.TotalMilliseconds / WorldMillis.PerHour % run.World.Calendar.HoursPerDay;
        for (int i = 0; i < 4000 && !(joaquim.CurrentAction == ActionType.Sleep && Hour() == 3); i++) run.Host.Cycle(run.Service); // deitou e dorme às 3 h
        Assert.Equal(ActionType.Sleep, joaquim.CurrentAction);
        var (_, household, _, now) = LeftoverAndPassingRaw(run); // acorda (parado), com fome, a sobra e a crua
        Assert.True(RestedWake.NightWake(run.World, joaquim, now), "a madrugada dele");
        long raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food));
        ObjectUsage.TryCritical(run.World, Ctx(run), joaquim, "hunger");
        return (joaquim.BodyTask?.Use, household.Stock.GetValueOrDefault(new ResourceType(Meal)), household.Stock.GetValueOrDefault(new ResourceType(Food)), raw0);
    }

    [Fact]
    public void The_night_snack_of_who_lives_alone_takes_the_leftover_not_the_raw_food()
    {
        var with = NightSnack(null);
        var without = NightSnack(root => { ReadyMeal295Tests.Without()(root); root["Spoilage"]!.AsObject().Remove("nightServes"); });
        Assert.Equal(("snack", 0L, with.Raw0), (with.Use, with.Leftover, with.Raw)); // o lanche da madrugada leva a sobra
        Assert.Equal(("snack", 1L, without.Raw0 - 1), (without.Use, without.Leftover, without.Raw)); // o controle: sem o campo, a crua, e a sobra fica para estragar
    }

    /// <summary>#341: a ceia: na hora de deitar o uso curto vem antes da refeição inteira (<c>bedtime.topUp</c>), e o lanche leva a sobra pronta, não a crua (a Dona Lúcia da semente 15, às 22:30). Jogador e NPC, a
    /// mesma regra. O controle é o mesmo dado sem <c>nightServes</c>: come a crua e a sobra fica para estragar.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_bedtime_snack_takes_the_leftover_not_the_raw_food(bool data)
    {
        var run = Couple(false, 20, 275, data ? null : root => { ReadyMeal295Tests.Without()(root); root["Spoilage"]!.AsObject().Remove("nightServes"); });
        var (joaquim, household, _, now) = LeftoverAndPassingRaw(run);
        Assert.True(Rhythm.WantsBed(run.World, joaquim, now), "a hora de deitar dele");
        joaquim.SetBuiltinNeedAtMs("hunger", 67, now); // a fome da Dona Lúcia: o lanche já enche o que falta (abaixo de 60 nenhum uso curto enche, e a refeição segue)
        long raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food));

        Assert.NotNull(ObjectUsage.TryCritical(run.World, Ctx(run), joaquim, "hunger", topUp: true));

        Assert.Equal("snack", joaquim.BodyTask?.Use);
        Assert.Equal(data ? (0L, raw0) : (1L, raw0 - 1), (household.Stock.GetValueOrDefault(new ResourceType(Meal)), household.Stock.GetValueOrDefault(new ResourceType(Food))));
    }

    [Trait("Speed", "Slow")]
    [Theory]
    [InlineData(33UL)]
    [InlineData(39UL)]
    [InlineData(15UL)]
    public void Who_lives_alone_eats_the_leftover_before_the_raw_food_and_nothing_cooked_is_thrown(ulong seed)
    {
        var (raw, thrown, _) = Solo(seed); // #443: na 15, a Dona Lúcia cozinha no dia 27 com uma crua estragada (desgaste 1,12) e a porção nascida estragada vai ao lixo às 19 h: é o cru, não a sobra

        Assert.Equal((0L, 0L), (raw, thrown)); // medido antes (a base): 10, 9 e 2 cruas com a sobra em casa (todas o lanche da geladeira) e 1 porção no lixo na 15; nas 40 sementes, 105 cruas em 27 e 1 porção → 0
    }

    /// <summary>O controle do achado, por construção (#375/#376: a soma de 28 dias das sementes 33/39/15, 16 → 7 cruas com a sobra em casa, é ruído de agenda: com 11/275/277 juntas o total
    /// ficou em 23 → 21, só redistribuído pela porta mudando a hora de sair; nos 28 dias quase todas são a refeição da mesa comendo a crua). Sem o dado (<c>perEater</c> e <c>serves</c>), o
    /// comerciante com fome, a sobra pronta e a crua passando come a crua e a sobra fica na panela para estragar; com o dado, come a sobra (o teste acima) e, nos 28 dias, nada cru com sobra em
    /// casa (a teoria acima).</summary>
    [Fact]
    public void Control_without_the_data_who_lives_alone_snacks_on_the_raw_food_with_the_leftover_at_home()
    {
        var run = Couple(false, 20, 275, Without("perEater", "serves"));
        var (joaquim, household, _, _) = LeftoverAndPassingRaw(run);
        long raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food));

        Assert.NotNull(ObjectUsage.TryCritical(run.World, Ctx(run), joaquim, "hunger"));
        Assert.True(joaquim.BodyTask?.Use is "meal" or "snack", $"foi a {joaquim.BodyTask?.Use}");
        Assert.Equal((1L, raw0 - 1), (household.Stock.GetValueOrDefault(new ResourceType(Meal)), household.Stock.GetValueOrDefault(new ResourceType(Food)))); // come a crua e a sobra fica para estragar: é o dado que põe a sobra na frente
    }
}
