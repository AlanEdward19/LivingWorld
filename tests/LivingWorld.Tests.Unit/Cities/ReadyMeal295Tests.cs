using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#295 (AD-296): o que a medida do lazer longo achou na casa ao lado. Quem cozinhou comia a comida crua na cadeira e deixava a refeição pronta envelhecer na geladeira até
/// passar (só aos três dias ela ganhava a vez, <c>eatFirst</c>), e a última porção ia para o lixo; e quem saía para a loja de roupa sem poder comprar voltava e saía de novo,
/// dezenas de vezes por dia, sem ficar em casa para lavar a roupa. Agora a refeição pronta vai antes da crua (<c>Spoilage.items[].ready</c>, dado) e a ida sem compra conta como a do dia.</summary>
public class ReadyMeal295Tests
{
    private const int Food = 1, Meal = 3;

    /// <summary>Em 14 dias: quantas refeições (à mesa, na cadeira e a dois) foram de comida crua com refeição pronta em casa, e quantas ao todo. #362: conta todas — a mesa ocupada pelo outro não
    /// tira a refeição da conta (#355 contava só a mesa livre: a cadeira servia a crua). O prato não é adivinhado pela regra: é a comida crua que saiu da despensa no passo em que a refeição
    /// começou, descontado o que o fogão e o lanche gastaram (passo com compra ou lixo: conta como crua, o lado severo); com refeição pronta em casa = sobrava uma para ela depois de quem sentou à mesa.</summary>
    internal static (int RawWithReady, int Meals) Meals(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var seen = new HashSet<(long, long)>();
        var before = new Dictionary<long, (long Raw, long Ready, long Bought, long Wasted)>();
        int raw = 0, meals = 0;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            var steps = new Dictionary<long, (int Table, int Side, long Spent)>();
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.BodyTask is not { Doing: true, Use: { } use } task || n.Household is not { } hid || !seen.Add((n.Id.Value, task.StartedAtMs))) continue;
                var piece = HomeFurniture.Of(w.FindBuilding(new BuildingId(task.Building))!, w.ObjectCatalog!)[task.Piece];
                var def = w.ObjectCatalog!.Find(piece.Id)?.Uses?.FirstOrDefault(u => u.Id == use);
                var step = steps.GetValueOrDefault(hid.Value);
                if (use is "meal" or "meal-together") { meals++; step = piece.Id == "table" ? step with { Table = step.Table + 1 } : step with { Side = step.Side + 1 }; }
                else step = step with { Spent = step.Spent + (def?.Consumes?.Where(c => c.Resource == Food).Sum(c => c.Quantity) ?? 0) }; // o fogão e o lanche gastam a crua pelo catálogo
                steps[hid.Value] = step;
            }

            foreach (var h in w.Households)
            {
                var house = w.Food?.Of(h.Id.Value);
                var now4 = (h.Stock.GetValueOrDefault(new ResourceType(Food)), FoodSpoilage.UsableStock(w, h, Meal, now), house?.Bought ?? 0, house?.Wasted ?? 0);
                if (before.TryGetValue(h.Id.Value, out var was) && steps.TryGetValue(h.Id.Value, out var step) && step.Side > 0)
                {
                    long withReady = Math.Clamp(was.Ready - step.Table, 0, step.Side); // as porções que sobravam para quem não coube na mesa
                    long plates = now4.Item3 != was.Bought || now4.Item4 != was.Wasted ? step.Side : Math.Clamp(was.Raw - now4.Item1 - step.Spent, 0, step.Side);
                    raw += (int)Math.Min(plates, withReady);
                }

                before[h.Id.Value] = now4;
            }
        });
        return (raw, meals);
    }

    /// <summary>O bloco <c>Spoilage</c> do catálogo sem os campos <paramref name="fields"/> nos alimentos (o braço de controle). #360: o básico seco do aperto (<c>share</c> 0) fica como está: o
    /// <c>serves</c> dele não é a panela pronta, é o que o faz comida (sem ele o loader recusa o bloco <c>shortfall</c>).</summary>
    internal static Action<JsonObject> Without(params string[] fields) => root =>
    {
        var spoilage = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Spoilage"]!.DeepClone();
        foreach (var item in spoilage["items"]!.AsArray())
        {
            if (item!["share"]?.GetValue<double>() == 0) continue;
            foreach (var field in fields) item.AsObject().Remove(field);
        }
        root["Spoilage"] = spoilage;
    };

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Who_cooked_eats_the_ready_meal_before_the_raw_food(ulong seed)
    {
        var (raw, meals) = Meals(seed);

        Assert.True(meals >= 100, $"{meals} refeições em 14 dias");
        Assert.True(raw <= meals / 20, $"{raw} de {meals} refeições de comida crua com a refeição pronta em casa"); // #362, todas as refeições: medido 0 a 1 de ~210; sem serves, 9 a 11; sem ready nem serves, 74
    }

    [Fact]
    public void Control_without_the_ready_data_the_cooked_meal_waits_in_the_fridge()
    {
        var (raw, meals) = Meals(280, Without("ready", "serves"));

        Assert.True(raw >= meals / 4, $"sem o dado só {raw} de {meals}"); // medido 74 de 206: é o dado que põe a refeição pronta na frente
    }

    /// <summary>#362: o casal come junto (#325) e a mesa tem um lugar: quem fica com a cadeira come a segunda porção da panela (<c>Spoilage.items[].serves</c>), não a comida crua. Montado: a casa tem as
    /// duas porções que acabaram de sair do fogão e comida crua; Rafael senta à mesa e Marina — NPC ou o corpo do jogador, a mesma regra — fica com a cadeira. O controle sem <c>serves</c> é o bug.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void The_couple_shares_the_pot_whoever_gets_the_chair_eats_the_second_portion(bool body, bool serves)
    {
        var run = Couple(body, 20, 275, serves ? null : Without("serves"));
        var world = run.World;
        while (world.Food is null) run.Host.Cycle(run.Service); // a primeira hora cheia abre o livro da comida
        var home = HomeLife.HomeOf(world, run.Rafael)!;
        var household = world.FindHousehold(run.Marina.Household!.Value)!;
        var house = world.Food.Of(household.Id.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        household.Withdraw(new ResourceType(Meal), household.Stock.GetValueOrDefault(new ResourceType(Meal)));
        house.Lots.RemoveAll(l => l.Resource == Meal);
        household.Deposit(new ResourceType(Meal), 2); // a panela: duas porções frescas (o lote entra na conferência)
        world.FoodChanged();
        long raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food));
        Assert.True(raw0 >= 2);
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!).ToList();
        int table = pieces.FindIndex(p => p.Id == "table"), chair = pieces.FindIndex(p => p.Id == "chair");
        foreach (var n in new[] { run.Rafael, run.Marina }) { n.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now); n.SetBuiltinNeedAtMs("hunger", 40, now); }
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());

        Assert.True(ObjectUsage.Begin(world, ctx, run.Rafael, home.Id.Value, table, "meal").IsSuccess);
        Assert.False(ObjectUsage.Begin(world, ctx, run.Marina, home.Id.Value, table, "meal").IsSuccess); // a mesa tem um lugar
        Assert.True(ObjectUsage.Begin(world, ctx, run.Marina, home.Id.Value, chair, "meal").IsSuccess);
        for (int i = 0; i < 200 && (run.Marina.BodyTask is not { Doing: true } || run.Rafael.BodyTask is not { Doing: true }); i++) run.Host.Cycle(run.Service); // o corpo do jogador anda até a cadeira

        Assert.True(run.Rafael.BodyTask is { Use: "meal", Doing: true } && run.Marina.BodyTask is { Use: "meal", Doing: true });
        Assert.Equal(chair, run.Marina.BodyTask!.Piece);
        long meals = household.Stock.GetValueOrDefault(new ResourceType(Meal)), raw = household.Stock.GetValueOrDefault(new ResourceType(Food));
        if (serves) Assert.Equal((0L, raw0), (meals, raw)); // as duas porções foram para os dois pratos; a crua ficou na despensa
        else Assert.Equal((1L, raw0 - 1), (meals, raw)); // sem o dado: a segunda porção espera na geladeira e Marina come a crua
    }

    [Theory]
    [InlineData(3)]
    [InlineData(9999)]
    public void A_ready_meal_that_serves_itself_or_an_unknown_resource_fails_the_load(int serves)
    {
        var root = SandboxFixtures.Parse();
        var spoilage = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Spoilage"]!.DeepClone();
        spoilage["items"]![1]!["serves"] = serves;
        root["Spoilage"] = spoilage;

        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());

        Assert.False(loaded.IsSuccess);
        Assert.Contains("serves", loaded.Error);
    }

    /// <summary>#362: o lanche da geladeira não é refeição: com a panela em casa ele segue pegando a comida crua (servido da panela, comia a sobra antes de ela passar e mudava a história da comida do #322).</summary>
    [Fact]
    public void The_fridge_snack_still_takes_the_raw_food_with_the_pot_at_home()
    {
        var run = Couple(false, 20, 275);
        var world = run.World;
        while (world.Food is null) run.Host.Cycle(run.Service);
        var home = HomeLife.HomeOf(world, run.Marina)!;
        var household = world.FindHousehold(run.Marina.Household!.Value)!;
        long now = world.CurrentDate.TotalMilliseconds;
        household.Deposit(new ResourceType(Meal), 2);
        world.FoodChanged();
        long meals0 = household.Stock.GetValueOrDefault(new ResourceType(Meal)), raw0 = household.Stock.GetValueOrDefault(new ResourceType(Food));
        run.Marina.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);
        run.Marina.SetBuiltinNeedAtMs("hunger", 40, now);
        int fridge = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "fridge");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());

        Assert.True(ObjectUsage.Begin(world, ctx, run.Marina, home.Id.Value, fridge, "snack").IsSuccess);
        Assert.True(run.Marina.BodyTask is { Use: "snack", Doing: true });
        Assert.Equal((meals0, raw0 - 1), (household.Stock.GetValueOrDefault(new ResourceType(Meal)), household.Stock.GetValueOrDefault(new ResourceType(Food))));
    }

    [Theory]
    [InlineData(280UL)]
    [InlineData(11UL)]
    public void Nobody_goes_to_the_clothes_store_more_than_once_a_day(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var trips = new Dictionary<(long, long), int>();
        var last = new Dictionary<long, object?>();
        Live(run, 14, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wardrobe) continue;
                if (wardrobe.Trip is { } trip && !Equals(last.GetValueOrDefault(n.Id.Value), trip)) trips[(n.Id.Value, w.CurrentDate.TotalHours / 24)] = trips.GetValueOrDefault((n.Id.Value, w.CurrentDate.TotalHours / 24)) + 1;
                last[n.Id.Value] = wardrobe.Trip;
            }
        });

        Assert.All(trips, t => Assert.True(t.Value == 1, $"{run.World.FindNpc(new NpcId(t.Key.Item1))!.Name} foi {t.Value} vezes à loja no dia {t.Key.Item2}")); // antes: 25 a 27 por dia (a aposentada sem dinheiro)
    }
}
