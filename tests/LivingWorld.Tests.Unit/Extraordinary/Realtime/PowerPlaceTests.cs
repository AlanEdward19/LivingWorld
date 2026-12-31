using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#825: o lugar dito pela cidade (<c>near:town:&lt;n&gt;</c>), para o que emana e para o objeto: o mesmo dado serve a qualquer mapa.</summary>
public class PowerPlaceTests
{
    private static readonly string Frail = Power("p", "\"attribute.strength:2\"", extra: "\"IntrinsicVulnerabilities\": [\"poeira\"]");
    private const string Ring = "{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }";

    private static string Emitter(string source) =>
        $"\"Origins\": {{ \"Emitters\": [{{ \"Id\": \"cratera\", \"Type\": \"poeira\", \"Source\": \"{source}\", \"RadiusM\": 3 }}] }}";

    private static string Object(string at) =>
        $"\"Origins\": {{ \"Artifacts\": [{{ \"Id\": \"aro\", \"Parts\": [{Ring}], \"Powers\": [\"p\"], \"LifeHours\": 5000, \"At\": {at} }}] }}";

    private static double FromTown(WorldState world, CellCoord cell)
    {
        var town = world.Cities.MinBy(c => c.Id.Value)!.Location;
        return Math.Sqrt((cell.X - town.X) * (cell.X - town.X) + (cell.Y - town.Y) * (cell.Y - town.Y));
    }

    [Theory]
    [InlineData(3UL)]
    [InlineData(11UL)]
    public void What_emanates_near_the_town_weakens_who_goes_there_in_any_map(ulong seed)
    {
        var a = Of(seed, Frail, "p", block: Emitter("near:town:12"));
        var at = PowerPlaces.Near(a.World, 12, "cratera", ground: false)!.Value;
        Assert.InRange(FromTown(a.World, at), 11.5, 12.5);

        Place(a.World, a.Hero, at);
        Assert.Equal("poeira", PowerEmissions.WeaknessOf(a.World, a.Hero, a.State, "p"));
        Place(a.World, a.Hero, new CellCoord(at.X + 4, at.Y));
        Assert.Null(PowerEmissions.WeaknessOf(a.World, a.Hero, a.State, "p"));

        // o mundo reaberto acha o mesmo lugar
        var again = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(at, PowerPlaces.Near(again, 12, "cratera", ground: false));
    }

    [Fact]
    public void An_address_this_map_does_not_have_falls_near_the_town()
    {
        var a = Of(3, Frail, "p", block: Emitter("place:9000:9000"));
        var stone = Assert.Single(PowerEmissions.StonesOf(a.World, "poeira"));
        var at = new CellCoord((int)stone[0], (int)stone[1]);
        Assert.InRange(FromTown(a.World, at), 7.5, 8.5);
        Place(a.World, a.Hero, at);
        Assert.Equal("poeira", PowerEmissions.WeaknessOf(a.World, a.Hero, a.State, "p"));
    }

    [Fact]
    public void An_object_near_the_town_is_born_on_open_ground_and_two_do_not_fall_together()
    {
        var a = Of(3, Frail, "p", block: Object("\"near:town:10\""));
        var world = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(3, 40, extraordinary: Load(Frail, Object("\"near:town:10\""))).World;
        var fallen = Assert.Single(world.Invention!.Leavings!, l => l.ItemId == Assert.Single(world.PowerOrigins!.Artifacts).ItemId);
        var at = new CellCoord(fallen.X, fallen.Y);
        Assert.InRange(FromTown(world, at), 8.5, 11.5);
        Assert.Null(PlayerGround.BuildingIdAt(world, at));
        Assert.NotEqual(PowerPlaces.Near(a.World, 10, "aro", ground: true), PowerPlaces.Near(a.World, 10, "outro", ground: true));
    }

    [Theory]
    [InlineData("{ \"X\": 1, \"Y\": 1 }", false)]
    [InlineData("\"near:town:10\"", true)]
    public void Only_the_world_that_uses_the_new_place_saves_it_and_both_reopen_the_same(string at, bool saves)
    {
        var a = Of(3, Frail, "p", block: Object(at));
        string json = WorldSnapshot.Serialize(a.World);
        Assert.Equal(saves, json.Contains("\"Near\"", StringComparison.Ordinal));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(json)));
        var reopened = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(saves ? "near:town:10" : null, reopened.Extraordinary.Origins!.Artifacts[0].Near);
    }

    [Theory]
    [InlineData("near:town:-1")]
    [InlineData("near:town:501")]
    [InlineData("near:forest:3")]
    [InlineData("near:town")]
    public void A_bad_place_is_refused_at_load_naming_the_field(string token)
    {
        Assert.StartsWith("Extraordinary.Origins.Emitters[0].Source: ", LoadError(Frail, Emitter(token)));
        Assert.StartsWith("Extraordinary.Origins.Artifacts[0].At: ", LoadError(Frail, Object($"\"{token}\"")));
    }
}
