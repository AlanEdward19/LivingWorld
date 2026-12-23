using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>#956: o corpo que um jogador conduz, e quem está perto dele, vem no retrato da cidade e no do mundo, dentro ou fora do limite.
/// Sem jogador, o retrato é o de sempre.</summary>
public sealed class DrivenBodyScopeTests
{
    private static (WorldState World, VisualScope City, CellBox Bounds, Npc Body, Npc Mate) Village()
    {
        var (world, _) = ScenarioRunner.Create(42, initialPopulation: 20);
        var city = world.ActiveCities().First();
        var scope = new VisualScope(VisualScopeKind.City, city.Id.ToString());
        var bounds = new ScopeProjectionFrame(world).CityBounds[city.Id];
        var inside = LivingScopeProjector.Build(world, scope).Npcs.Take(2).Select(n => world.FindNpc(n.Id)!).ToList();
        return (world, scope, new CellBox(bounds.Origin.X, bounds.Origin.Y, bounds.Width, bounds.Height), inside[0], inside[1]);
    }

    private readonly record struct CellBox(int X, int Y, int Width, int Height)
    {
        /// <summary>Uma célula a <paramref name="away"/> da borda direita (fora) ou, negativo, para dentro dela.</summary>
        public CellCoord Beyond(int away) => new(X + Width - 1 + away, Y + Height / 2);
    }

    private static bool Shows(WorldState world, VisualScope scope, Npc npc) =>
        LivingScopeProjector.Build(world, scope).Npcs.Any(n => n.Id == npc.Id);

    private static readonly VisualScope World = new(VisualScopeKind.World, "");

    [Fact]
    public void A_driven_body_and_who_is_near_it_stay_in_the_city_portrait_outside_the_border()
    {
        var (world, city, bounds, body, mate) = Village();
        body.MoveTo(bounds.Beyond(3), world.CurrentDate.TotalHours);
        mate.MoveTo(bounds.Beyond(5), world.CurrentDate.TotalHours);
        Assert.Equal((false, false), (Shows(world, city, body), Shows(world, city, mate))); // sem jogador: fora do limite, fora do retrato

        Assert.True(body.Incarnate("p-1").IsSuccess);

        Assert.Equal((true, true), (Shows(world, city, body), Shows(world, city, mate)));
        Assert.True(Shows(world, World, body));
    }

    [Fact]
    public void Inside_a_town_the_world_portrait_brings_the_driven_body_and_not_who_is_around_it()
    {
        var (world, _, bounds, body, mate) = Village();
        body.MoveTo(bounds.Beyond(-1), world.CurrentDate.TotalHours);
        mate.MoveTo(bounds.Beyond(-2), world.CurrentDate.TotalHours);
        Assert.Equal((false, false), (Shows(world, World, body), Shows(world, World, mate)));

        Assert.True(body.Incarnate("p-1").IsSuccess);

        Assert.Equal((true, false), (Shows(world, World, body), Shows(world, World, mate)));
    }

    [Fact]
    public void Outside_the_town_the_world_portrait_brings_who_is_near_the_body_and_each_player_has_its_own_surroundings()
    {
        var (world, city, bounds, body, mate) = Village();
        body.MoveTo(bounds.Beyond(2), world.CurrentDate.TotalHours);
        mate.MoveTo(bounds.Beyond(-1), world.CurrentDate.TotalHours);
        Assert.True(body.Incarnate("p-1").IsSuccess);
        Assert.True(Shows(world, World, mate));

        Assert.True(mate.Incarnate("p-2").IsSuccess);
        Assert.Equal((true, true, true, true), (Shows(world, World, body), Shows(world, World, mate), Shows(world, city, body), Shows(world, city, mate)));
    }

    [Fact]
    public void Who_leaves_the_surroundings_of_the_body_leaves_the_portrait()
    {
        var (world, city, bounds, body, mate) = Village();
        Assert.True(body.Incarnate("p-1").IsSuccess);
        body.MoveTo(bounds.Beyond(1), world.CurrentDate.TotalHours);
        mate.MoveTo(bounds.Beyond(5), world.CurrentDate.TotalHours);
        var near = LivingScopeProjector.Build(world, city);

        mate.MoveTo(bounds.Beyond(2 + BodyReach.Cells), world.CurrentDate.TotalHours);
        var delta = ScopeDeltaBuilder.Diff(world.CurrentDate.TotalHours, near, LivingScopeProjector.Build(world, city));

        Assert.Contains(mate.Id, delta.NpcRemoved);
        Assert.DoesNotContain(body.Id, delta.NpcRemoved);
    }

    [Fact]
    public void The_reach_ends_at_the_same_number_the_client_receives()
    {
        var (world, city, bounds, body, mate) = Village();
        Assert.True(body.Incarnate("p-1").IsSuccess);
        body.MoveTo(bounds.Beyond(1), world.CurrentDate.TotalHours);
        int reach = LivingScopeProjector.Build(world, city).BodyReach;

        mate.MoveTo(bounds.Beyond(1 + reach), world.CurrentDate.TotalHours);
        bool atTheEdge = Shows(world, city, mate);
        mate.MoveTo(bounds.Beyond(2 + reach), world.CurrentDate.TotalHours);

        Assert.Equal((BodyReach.Cells, true, false), (reach, atTheEdge, Shows(world, city, mate)));
    }
}
