using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#386 (AD-314): o mercado do sandbox tem o tipo de lugar dele (dado do cenário), não o da lavoura (<see cref="CropSystem.DefaultFarmLocationTypeId"/>): o posto do
/// comerciante é o piso do prédio, não o chão em volta. Controle: o mesmo cenário com o mercado no tipo da lavoura (o que era antes) e a lavoura de uma vila, que continua campo.</summary>
public class MarketPlace386Tests(ITestOutputHelper output)
{
    /// <summary>O controle: o cenário como era, o mercado com o tipo de lugar da lavoura (resolve os catálogos e troca o tipo do mercado pelo da lavoura em todo o dado).</summary>
    internal static void MarketAsField(JsonObject root)
    {
        int market = (int)root["Workplaces"]![0]!["LocationTypeId"]!;
        Assert.NotEqual(CropSystem.DefaultFarmLocationTypeId, market);
        Assert.True(HomeLifeLoader.Extend(root).IsSuccess);
        var text = root.ToJsonString()
            .Replace($"\"locationType\":{market}", $"\"locationType\":{CropSystem.DefaultFarmLocationTypeId}")
            .Replace($"\"employerType\":{market}", $"\"employerType\":{CropSystem.DefaultFarmLocationTypeId}")
            .Replace($"\"LocationTypeId\":{market}", $"\"LocationTypeId\":{CropSystem.DefaultFarmLocationTypeId}");
        var swapped = JsonNode.Parse(text)!.AsObject();
        swapped["MarketLocationTypeIds"] = new JsonArray(CropSystem.DefaultFarmLocationTypeId);
        swapped["LocationTypeByProfession"]!.AsObject()["2"] = CropSystem.DefaultFarmLocationTypeId;
        var recipes = swapped["Recipes"]!.AsObject();
        var recipe = recipes[market.ToString()]!;
        recipes.Remove(market.ToString());
        recipes[CropSystem.DefaultFarmLocationTypeId.ToString()] = recipe; // a receita do mercado é a da lavoura no controle
        var capacity = swapped["CapacityByResourceLocation"]!.AsObject();
        foreach (var key in capacity.Select(p => p.Key).ToList())
            if (key.EndsWith($",{market}")) { var v = (long)capacity[key]!; capacity.Remove(key); capacity[$"{key.Split(',')[0]},{CropSystem.DefaultFarmLocationTypeId}"] = v; }
        foreach (var location in swapped["Descriptors"]!["LocationType"]!.AsArray())
            if ((int)location!["Id"]! == market) location["Id"] = CropSystem.DefaultFarmLocationTypeId;
        root.Clear();
        foreach (var (key, value) in swapped.ToList()) { swapped.Remove(key); root[key] = value; }
    }

    internal sealed record Post(int Samples, int Outside, int Cold, int Coat, int StandsInside, int Stands, bool FirstInside);

    /// <summary>14 dias do sandbox, a cada 10 min: Seu Joaquim no posto (chegou, não voltou, o turno não acabou): quantas amostras, quantas fora do prédio do mercado (no chão em volta),
    /// quantas com frio no corpo e com o agasalho vestido; e dos postos do mercado, quantos caem na planta do prédio.</summary>
    internal static Post Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var market = run.World.Workplaces.First();
        var joaquim = run.World.Npcs.Single(n => n.Name == "Seu Joaquim");
        var building = run.World.FindBuilding(market.Building!.Value)!;
        var footprint = new HashSet<CellCoord>();
        foreach (var cell in BuildingFootprintGenerator.Generate(building))
            footprint.Add(new CellCoord(building.Position!.Value.X + cell.Cell.X, building.Position.Value.Y + cell.Cell.Y));
        var stands = WorkStands.StandsOf(run.World, building, market);
        int samples = 0, outside = 0, cold = 0, coat = 0;
        long last = -1;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now / 600_000 == last) return;
            last = now / 600_000;
            if (w.Careers?.JobOf(joaquim.Id.Value) is not { ArriveMs: > 0, ReturnMs: 0 } job || job.WorkEndMs <= now || joaquim.CurrentAction == ActionType.Sleep) return;
            samples++;
            if (PlayerGround.InsideBuilding(w, joaquim) != building.Id.Value) outside++;
            if (Wardrobe.Measure(w, joaquim, "chill", now) > 0) cold++;
            if (joaquim.Wardrobe?.OverGarment is not null) coat++;
        });
        return new Post(samples, outside, cold, coat, stands.Count(footprint.Contains), stands.Length, footprint.Contains(stands[0]));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    [InlineData(277UL)]
    public void The_market_has_its_own_place_type_and_the_trader_works_inside_the_building_unlike_the_old_field_post(ulong seed)
    {
        var after = Measure(seed);
        var before = Measure(seed, MarketAsField);
        output.WriteLine($"seed {seed}: antes {before}; depois {after}");

        Assert.True(after.Samples > 100 && before.Samples > 100, $"o comerciante precisa estar no posto para medir ({after.Samples}, {before.Samples})");
        Assert.True(before.Outside > before.Samples / 2 && before.StandsInside == 0, $"controle: o mercado como lavoura tem o posto no chão em volta ({before})");
        Assert.True(after.Outside == 0, $"no prédio do mercado o comerciante fica dentro dele nas horas do posto ({after})");
        Assert.True(after.FirstInside && after.StandsInside > 0 && !before.FirstInside, $"os postos do mercado são o piso do prédio ({after})");
        Assert.True(after.Cold <= before.Cold, $"o posto coberto não esfria mais que o chão em volta ({after} contra {before})");
    }

    [Fact]
    public void The_market_is_not_a_field_and_the_farm_of_a_village_still_is()
    {
        var run = Couple(body: false, 7, 275);
        var market = run.World.Workplaces.First();
        Assert.NotEqual(CropSystem.DefaultFarmLocationTypeId, market.LocationType.Id);
        Assert.False(WorkStands.IsField(market));
        Assert.Contains(market.LocationType.Id, run.World.EconomyCatalog.MarketLocationTypeIds);

        var (village, _) = MenuWorlds.Load("vila-pequena", 2);
        var farm = village.Workplaces.First(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId);
        Assert.True(WorkStands.IsField(farm)); // controle: a lavoura continua campo
        var building = village.FindBuilding(farm.Building!.Value)!;
        var footprint = new HashSet<CellCoord>();
        foreach (var cell in BuildingFootprintGenerator.Generate(building))
            footprint.Add(new CellCoord(building.Position!.Value.X + cell.Cell.X, building.Position.Value.Y + cell.Cell.Y));
        Assert.DoesNotContain(WorkStands.StandsOf(village, building, farm), footprint.Contains); // o campo fica fora da planta
    }
}
