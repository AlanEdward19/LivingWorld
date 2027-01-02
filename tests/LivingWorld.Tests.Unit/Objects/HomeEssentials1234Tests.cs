using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#1234: toda casa do sandbox nasce com o que é essencial no lugar; sem cômodo de reserva no dado, quem cede a vez é uma peça que não faz falta.</summary>
public class HomeEssentials1234Tests
{
    public static TheoryData<ulong> Seeds() => [.. Enumerable.Range(1, 24).Select(i => (ulong)i)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_house_has_a_sink_in_reach_and_no_piece_over_another(ulong seed)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;

        var plain = world.ObjectCatalog! with { Home = world.ObjectCatalog.Home! with { Build = world.ObjectCatalog.Home.Build with { Essentials = null } } };
        bool traded = false;
        foreach (var house in world.Buildings.Where(b => b.BuildingTypeId == -1))
        {
            var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
            int sink = pieces.ToList().FindIndex(p => p.Id == "sink");
            Assert.NotNull(pieces[sink].Spot);
            foreach (var use in world.ObjectCatalog!.Find("sink")!.Uses!) Assert.True(ObjectUsage.Resolve(world, house.Id.Value, sink, use.Id).IsSuccess, $"casa {house.Id}: a pia não se alcança"); // há onde ficar de pé diante dela
            Assert.All(world.ObjectCatalog!.Home!.Build.Essentials!, e => Assert.Contains(pieces, p => p.Spot is not null && e.Objects.Contains(p.Id)));
            var cells = pieces.Where(p => p.Spot is not null).SelectMany(p =>
                FurnitureBody.Of(world.ObjectCatalog!.Find(p.Id), p.Spot!.Value.Cell, p.Spot.Value.Facing).Cells.Select(c => (p.Spot.Value.Floor, c))).ToList();
            Assert.Equal(cells.Count, cells.Distinct().Count());
            var before = HomeFurniture.Of(house, plain);
            var lost = pieces.Where((p, i) => p.Spot is null && before[i].Spot is not null).Select(p => p.Id).ToList();
            Assert.True(lost.Count <= 1, $"casa {house.Id}: perdeu o lugar {string.Join(", ", lost)}"); // só quem cedeu
            traded |= before.Any(p => p.Id == "sink" && p.Spot is null);
        }

        Assert.True(traded, "sem a regra, alguma casa desta semente fica sem a pia");
    }

    /// <summary>#1534: um objeto novo no catálogo (um invento) não muda a arrumação de quem não o tem, e a medida de uma peça que a casa tem a refaz: o mesmo que planejar do zero.</summary>
    [Fact]
    public void A_piece_the_house_does_not_have_keeps_its_plan_and_a_changed_one_redoes_it()
    {
        var catalog = World().ObjectCatalog!;
        var bigger = catalog.Objects.Select(o => o.Id == "sink" ? o with { Footprint = [3, 1] } : o).ToList();
        var invented = catalog with { Objects = [.. catalog.Objects, catalog.Find("sink")! with { Id = "pia-nova" }] };
        bool moved = false;
        foreach (var house in World().Buildings.Where(b => b.BuildingTypeId == -1))
        {
            var first = HomeFurniture.Of(house, catalog);
            Assert.Equal(first, HomeFurniture.Of(house, invented));
            var redone = HomeFurniture.Of(house, catalog with { Objects = bigger });
            var fresh = World().Buildings.First(b => b.Id == house.Id);
            Assert.Equal(HomeFurniture.Of(fresh, catalog with { Objects = bigger }), redone);
            moved |= !first.SequenceEqual(redone);
        }

        Assert.True(moved, "a pia de três células tinha de mudar alguma casa");

        static LivingWorld.Simulation.Core.WorldState World() => ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString()).Value.World;
    }

    /// <summary>A troca em si, com uma planta de mentira de dois lugares: a mesa cede ao vaso; e o cômodo de reserva, quando há, evita a troca.</summary>
    [Fact]
    public void Something_nobody_needs_gives_way_and_a_spare_room_avoids_the_trade()
    {
        var catalog = ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString()).Value.World.ObjectCatalog!;
        string[] ids = ["table", "shower", "toilet"];
        FurnitureSpot?[] now = [At(0), At(1), null];

        var traded = HomeEssentials.Yield(catalog, ids, now, null, (order, _, _, _) => [At(0), At(1), null]);
        Assert.Null(traded[0]);
        Assert.NotNull(traded[1]);
        Assert.NotNull(traded[2]);

        string[] withSink = ["table", "shower", "sink"];
        var moved = HomeEssentials.Yield(catalog, withSink, now, null, (order, _, rooms, _) => [At(0), At(1), rooms is null ? null : At(2)]);
        Assert.DoesNotContain(null, moved);
        Assert.Equal(now[..2], moved.Take(2));

        // o vaso que não cabe de jeito nenhum não impede a pia de tentar
        string[] both = ["table", "toilet", "sink"];
        var half = HomeEssentials.Yield(catalog, both, [At(0), null, null], null, (order, _, rooms, _) => [.. order.Select((id, i) => id == "toilet" || id == "sink" && rooms is null ? null : At(i))]);
        Assert.Null(half[1]);
        Assert.NotNull(half[2]);

        static FurnitureSpot? At(int x) => new FurnitureSpot(0, new CellCoord(x, 0), 0);
    }
}
