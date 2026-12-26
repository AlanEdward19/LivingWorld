using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Visual.Scope;

/// <summary>#653: quem trabalha longe da entrada do lugar leva ao cliente o caminho até o posto (só os cantos), para o boneco não ir em
/// linha reta por dentro de prédio.</summary>
public class PostRouteTests
{
    [Fact]
    public void Who_works_away_from_the_door_carries_the_way_to_the_post_around_the_buildings()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 2);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 10) clock.Run(world, 1);
        var scope = new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.Value.ToString());
        var state = LivingScopeProjector.Build(world, scope);

        var owner = new Dictionary<CellCoord, long>();
        foreach (var building in world.Buildings)
            if (building.Position is { } origin)
                foreach (var part in LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(building))
                    owner[new CellCoord(origin.X + part.Cell.X, origin.Y + part.Cell.Y)] = building.Id.Value;
        int far = 0, straightThrough = 0;
        foreach (var visual in state.Npcs)
        {
            var npc = world.FindNpc(visual.Id)!;
            int dx = visual.Location.X - npc.CurrentLocation.X, dy = visual.Location.Y - npc.CurrentLocation.Y;
            if (dx * dx + dy * dy <= 2)
            {
                Assert.Null(visual.PostRoute);
                continue;
            }
            var corners = visual.PostRoute;
            Assert.NotNull(corners);
            Assert.Equal(npc.CurrentLocation, corners[0]);
            Assert.Equal(visual.Location, corners[^1]);
            var cells = Walk(corners);
            Assert.Equal(StreetRoutes.AroundBuildings(world, TravelPose.PathOf(world, npc.CurrentLocation, visual.Location)), cells); // os cantos bastam para refazer o caminho
            Assert.Empty(Foreign(cells));
            if (Foreign(Straight(corners[0], corners[^1])).Count > 0) straightThrough++;
            far++;
            List<CellCoord> Foreign(IEnumerable<CellCoord> way) => way.Where(c => owner.TryGetValue(c, out long id)
                && id != owner.GetValueOrDefault(corners[0], -1) && id != owner.GetValueOrDefault(corners[^1], -1)).ToList(); // o primeiro prédio tem o número 0
        }
        Assert.True(far > 10, $"gente em posto longe da entrada: {far}");
        Assert.True(straightThrough > 0, "controle: nenhuma linha reta cruzava prédio, o caso não prova nada");
    }

    [Fact]
    public void Only_the_ends_and_the_turns_are_sent()
    {
        CellCoord C(int x, int y) => new(x, y);
        Assert.Equal([C(0, 0), C(2, 0), C(4, 2)], LivingScopeProjector.Corners([C(0, 0), C(1, 0), C(2, 0), C(3, 1), C(4, 2)]));
        Assert.Equal([C(0, 0), C(1, 0)], LivingScopeProjector.Corners([C(0, 0), C(1, 0)]));
    }

    private static List<CellCoord> Walk(IReadOnlyList<CellCoord> corners)
    {
        var cells = new List<CellCoord> { corners[0] };
        for (int i = 1; i < corners.Count; i++) cells.AddRange(Straight(corners[i - 1], corners[i]).Skip(1));
        return cells;
    }

    private static List<CellCoord> Straight(CellCoord from, CellCoord to)
    {
        var cells = new List<CellCoord> { from };
        while (from != to)
            cells.Add(from = new CellCoord(from.X + Math.Sign(to.X - from.X), from.Y + Math.Sign(to.Y - from.Y)));
        return cells;
    }
}
