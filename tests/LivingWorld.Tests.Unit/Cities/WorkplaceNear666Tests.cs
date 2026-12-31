using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#666: o local de trabalho autorado "perto de" um ponto não fica em cima da rua do traçado; o autorado na célula exata fica onde o autor pôs.</summary>
public class WorkplaceNear666Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    [InlineData("grande-metropole")]
    public void No_building_of_a_menu_world_stands_on_a_street(string period)
    {
        foreach (ulong seed in new ulong[] { 1, 3, 7, 4242 })
        {
            var world = MenuWorlds.Load(period, seed).World;
            var stats = CityLayoutStats.Measure(world);
            output.WriteLine(stats.Line($"{period} {seed}"));
            Assert.True(stats.OnStreet == 0, stats.Line($"{period} {seed}"));
            Assert.Equal(0, stats.Overlapping);
        }
    }

    /// <summary>O mesmo mundo com os pontos exatos: a lavoura fica na célula pedida, em cima da rua. "Perto de", vai para o lote de rua ao lado.</summary>
    [Fact]
    public void Near_a_point_on_the_street_is_a_street_lot_close_by_and_the_exact_cell_is_kept()
    {
        List<CellCoord> asked = [];
        var exact = MenuWorlds.Load("grande-metropole", 1, edit: root =>
        {
            foreach (var place in root["Workplaces"]!.AsArray())
            {
                Assert.True(place!.AsObject().Remove("Near"));
                if ((int)place["LocationTypeId"]! == 1) asked.Add(new((int)place["X"]!, (int)place["Y"]!));
            }
        }).World;
        var near = MenuWorlds.Load("grande-metropole", 1).World;
        Assert.True(CityLayoutStats.Measure(exact).OnStreet > 0);
        var (before, after) = (Farms(exact), Farms(near));
        Assert.Equal(before.Count, after.Count);
        int moved = 0;
        for (int i = 0; i < before.Count; i++)
        {
            if (before[i] != asked[i] || after[i] == asked[i]) continue; // já não cabia no ponto, ou o ponto não é rua
            moved++;
            Assert.InRange(Math.Max(Math.Abs(after[i].X - asked[i].X), Math.Abs(after[i].Y - asked[i].Y)), 1, 60);
        }
        Assert.True(moved > 0);

        static List<CellCoord> Farms(WorldState world) => world.Workplaces.Where(w => w.LocationType.Id == 1).OrderBy(w => w.Id.Value).Select(w => w.Location).ToList();
    }

    [Theory]
    [InlineData("\"sim\"", "verdadeiro ou falso")]
    [InlineData("true", "fica na célula pedida")]
    public void A_wrong_near_names_the_field(string value, string says)
    {
        var place = JsonNode.Parse($$"""{"LocationTypeId":1,"X":1,"Y":1,"MaxVacancies":0,"NoBuilding":true,"Treasury":0,"Stock":{},"Prices":{},"Near":{{value}}}""");
        var read = EconomyScenarioLoader.LoadWorkplace(place);
        Assert.False(read.IsSuccess);
        Assert.StartsWith("Workplaces[].Near", read.Error);
        Assert.Contains(says, read.Error);
    }
}
