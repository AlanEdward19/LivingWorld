using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#295 (AD-296): o que a medida do lazer longo achou na casa ao lado. Quem cozinhou comia a comida crua na cadeira e deixava a refeição pronta envelhecer na geladeira até
/// passar (só aos três dias ela ganhava a vez, <c>eatFirst</c>), e a última porção ia para o lixo; e quem saía para a loja de roupa sem poder comprar voltava e saía de novo,
/// dezenas de vezes por dia, sem ficar em casa para lavar a roupa. Agora a refeição pronta vai antes da crua (<c>Spoilage.items[].ready</c>, dado) e a ida sem compra conta como a do dia.</summary>
public class ReadyMeal295Tests
{
    private const int Meal = 3;

    /// <summary>Em 14 dias: quantas refeições começaram na cadeira (comida crua) com refeição pronta em casa e a mesa livre, e quantas ao todo. #355: desde o #325 o casal come junto e a mesa
    /// tem um lugar só; quem chega à mesa ocupada não escolheu a comida crua, ficou com a cadeira (o que a cadeira serve é outra lacuna). A medida é a da escolha: mesa livre, refeição pronta em casa.</summary>
    internal static (int RawWithReady, int Meals) Meals(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var seen = new HashSet<(long, long)>();
        int raw = 0, meals = 0;
        Live(run, 14, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.BodyTask is not { Use: "meal", Doing: true } task || !seen.Add((n.Id.Value, task.StartedAtMs)) || n.Household is not { } hid) continue;
                meals++;
                var pieces = HomeFurniture.Of(w.FindBuilding(new BuildingId(task.Building))!, w.ObjectCatalog!);
                if (pieces[task.Piece].Id != "chair" || FoodSpoilage.UsableStock(w, w.FindHousehold(hid)!, Meal, w.CurrentDate.TotalMilliseconds) < 1) continue;
                bool tableTaken = false;
                for (int i = 0; i < pieces.Count && !tableTaken; i++) tableTaken = pieces[i].Id == "table" && ObjectUsage.OccupiedBy(w, task.Building, i, n) is not null;
                if (!tableTaken) raw++;
            }
        });
        return (raw, meals);
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Who_cooked_eats_the_ready_meal_before_the_raw_food(ulong seed)
    {
        var (raw, meals) = Meals(seed);

        Assert.True(meals >= 100, $"{meals} refeições em 14 dias");
        Assert.True(raw <= meals / 20, $"{raw} de {meals} refeições de comida crua com a refeição pronta em casa"); // medido: 5 a 8 de ~205; sem o peso, 84 a 98
    }

    [Fact]
    public void Control_without_the_ready_weight_the_cooked_meal_waits_in_the_fridge()
    {
        var (raw, meals) = Meals(280, root =>
        {
            var spoilage = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Spoilage"]!.DeepClone();
            foreach (var item in spoilage["items"]!.AsArray()) item!.AsObject().Remove("ready");
            root["Spoilage"] = spoilage;
        });

        Assert.True(raw >= meals / 4, $"sem o peso só {raw} de {meals}"); // medido 84 de 199: é o dado que põe a refeição pronta na frente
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
