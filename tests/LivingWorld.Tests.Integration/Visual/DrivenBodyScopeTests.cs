using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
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

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void Around_the_reach_of_the_town_both_portraits_bring_the_body_and_who_is_near_it(int beyond)
    {
        var (world, city, bounds, body, mate) = Village();
        Assert.True(body.Incarnate("p-1").IsSuccess);
        body.MoveTo(bounds.Beyond(BodyReach.Cells + beyond), world.CurrentDate.TotalHours);
        mate.MoveTo(bounds.Beyond(BodyReach.Cells + beyond + 2), world.CurrentDate.TotalHours);

        Assert.Equal((true, true, true, true), (Shows(world, World, body), Shows(world, World, mate), Shows(world, city, body), Shows(world, city, mate)));
    }

    /// <summary>Perto da cidade, a gente em volta do corpo vem só no retrato dela: no do Mundo seria a vila inteira de novo.</summary>
    [Fact]
    public void Beside_the_town_the_world_portrait_brings_the_body_and_not_the_town()
    {
        var (world, city, bounds, body, mate) = Village();
        body.MoveTo(bounds.Beyond(2), world.CurrentDate.TotalHours);
        mate.MoveTo(bounds.Beyond(-1), world.CurrentDate.TotalHours);
        Assert.True(body.Incarnate("p-1").IsSuccess);
        Assert.Equal((true, false, true, true), (Shows(world, World, body), Shows(world, World, mate), Shows(world, city, body), Shows(world, city, mate)));

        Assert.True(mate.Incarnate("p-2").IsSuccess);
        Assert.True(Shows(world, World, mate));
    }

    /// <summary>A caminhada de uma cidade à outra e de volta, célula a célula, com o cliente trocando de retrato pela regra dele
    /// (<c>body_scope.gd</c>) e o retrato novo chegando atrasado: em nenhum passo falta o corpo nem alguém a até um alcance dele, então ninguém
    /// some nem aparece perto do jogador na troca.</summary>
    [Theory]
    [InlineData(6, true)]
    [InlineData(6, false)]
    [InlineData(BodyReach.Cells + 8, true)]
    [InlineData(BodyReach.Cells + 8, false)]
    [InlineData(BodyReach.Cells * 2 + 1, false)]
    [InlineData(BodyReach.Cells * 3, true)]
    [InlineData(BodyReach.Cells * 3, false)]
    public void Walking_between_two_towns_nobody_near_the_body_is_missing(int gap, bool livesInTheFirst)
    {
        var (world, a, b) = TwoTowns(gap);
        var frame = new ScopeProjectionFrame(world);
        CityBounds inA = frame.CityBounds[a.Id], inB = frame.CityBounds[b.Id];
        int row = inA.Origin.Y + inA.Height / 2, from = inA.Origin.X + inA.Width / 2, to = inB.Origin.X + inB.Width / 2;
        var body = Person(world, 1, livesInTheFirst ? a : b, new CellCoord(from, row));
        Npc[] company = [Person(world, 2, a, body.CurrentLocation), Person(world, 3, b, body.CurrentLocation)];
        for (int i = 0, x = from; x <= to; i++, x += 5) Person(world, 10 + i, i % 2 == 0 ? a : b, new CellCoord(x, row));
        Assert.True(body.Incarnate("p-1").IsSuccess);

        var steps = Enumerable.Range(from, to - from + 1).ToList();
        VisualScope seen = new(VisualScopeKind.City, a.Id.ToString()), asked = seen;
        int due = 0;
        var missing = new List<string>();
        var visited = new HashSet<string>();
        foreach (int x in steps.Concat(Enumerable.Reverse(steps)))
        {
            body.MoveTo(new CellCoord(x, row), world.CurrentDate.TotalHours);
            company[0].MoveTo(new CellCoord(x - 2, row), world.CurrentDate.TotalHours);
            company[1].MoveTo(new CellCoord(x + 2, row), world.CurrentDate.TotalHours);
            if (seen == asked && Wanted(seen, body.CurrentLocation, frame.CityBounds) is { } next) (asked, due) = (next, BodyReach.Handover / 2 - 1);
            else if (seen != asked && --due <= 0) seen = asked;
            visited.Add(seen.ToString());

            var shown = LivingScopeProjector.Build(world, seen).Npcs.Select(n => n.Id).ToHashSet();
            missing.AddRange(world.Npcs.Where(n => Math.Abs(n.CurrentLocation.X - x) <= BodyReach.Cells && !shown.Contains(n.Id))
                .Select(n => $"{seen} em {x - from}: falta {n.Id} a {n.CurrentLocation.X - x}"));
        }

        Assert.Empty(missing);
        Assert.Equal(gap > BodyReach.Cells * 2 ? 3 : 2, visited.Count); // as duas cidades, e o Mundo só quando há campo entre elas
    }

    /// <summary>O espelho de <c>wanted</c> em <c>body_scope.gd</c>, com o alcance que o motor manda.</summary>
    private static VisualScope? Wanted(VisualScope seen, CellCoord cell, IReadOnlyDictionary<CityId, CityBounds> cities)
    {
        static bool In(CityBounds b, CellCoord c, int grow) =>
            c.X >= b.Origin.X - grow && c.X < b.Origin.X + b.Width + grow && c.Y >= b.Origin.Y - grow && c.Y < b.Origin.Y + b.Height + grow;
        VisualScope? At(int grow) => cities.Where(c => In(c.Value, cell, grow - 1)).OrderBy(c => c.Key.ToString(), StringComparer.Ordinal)
            .Select(c => new VisualScope(VisualScopeKind.City, c.Key.ToString())).FirstOrDefault();
        if (seen.Kind == VisualScopeKind.World) return At(0) ?? At(BodyReach.Cells);
        var own = cities.Single(c => c.Key.ToString() == seen.RefId).Value;
        if (In(own, cell, 0)) return null;
        if (At(0) is { } other && other != seen) return other;
        return In(own, cell, BodyReach.Cells) ? null : At(BodyReach.Cells) ?? World;
    }

    /// <summary>Um mundo vazio com duas cidades na mesma linha, com <paramref name="gap"/> células de campo entre os limites.</summary>
    private static (WorldState World, City A, City B) TwoTowns(int gap)
    {
        const ulong seed = 21;
        WorldState Empty() => new(
            ScenarioRunner.DefaultCalendar, seed, ScenarioRunner.InitialMap(seed, 500), ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules);
        City Town(WorldState world, int x)
        {
            var city = new City(world.NextCityId(), new CellCoord(x, 100), 0, null, AggregatePopulationPool.Empty);
            world.AddCity(city);
            return city;
        }
        var probe = Empty();
        int width = BoundsOf(probe, Town(probe, 40)).Width;
        var world = Empty();
        var (a, b) = (Town(world, 40), Town(world, 40 + width + gap));
        CityBounds boundsA = BoundsOf(world, a), boundsB = BoundsOf(world, b);
        Assert.Equal(gap, boundsB.Origin.X - boundsA.Origin.X - boundsA.Width);
        return (world, a, b);
    }

    private static CityBounds BoundsOf(WorldState world, City city) => new ScopeProjectionFrame(world).CityBounds[city.Id];

    private static Npc Person(WorldState world, long id, City home, CellCoord at)
    {
        var npc = new Npc(new NpcId(id), $"npc-{id}", Sex.Male, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, home.Location, motherId: null, fatherId: null,
            household: null, health: 80, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!, profession: ProfessionType.None, currentLocation: at, city: home.Id);
        world.AddNpc(npc);
        return npc;
    }

    /// <summary>Duas cidades a mais de um alcance uma da outra: a posição de quem joga numa não chega a quem assina a outra.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_body_driven_in_one_town_is_not_in_the_portrait_of_a_distant_one(bool visitor)
    {
        const ulong seed = 21;
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, seed, ScenarioRunner.InitialMap(seed, 200), ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules);
        var a = new City(world.NextCityId(), new CellCoord(10, 10), 0, null, AggregatePopulationPool.Empty);
        var b = new City(world.NextCityId(), new CellCoord(100, 100), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(a);
        world.AddCity(b);
        var body = Person(world, 1, visitor ? a : b, b.Location); // o visitante mora em A e está em B
        var near = Person(world, 2, b, b.Location);
        Assert.True(body.Incarnate("p-1").IsSuccess);
        VisualScope inA = new(VisualScopeKind.City, a.Id.ToString()), inB = new(VisualScopeKind.City, b.Id.ToString());

        Assert.Equal((false, false), (Shows(world, inA, body), Shows(world, inA, near)));
        Assert.Equal((true, true), (Shows(world, inB, body), Shows(world, inB, near)));
        Assert.Equal((true, false), (Shows(world, World, body), Shows(world, World, near)));
    }

    [Fact]
    public void A_power_construct_outside_the_border_is_in_the_portrait_while_the_body_is_in_reach()
    {
        var (world, city, bounds, body, _) = Village();
        world.AddExtraordinaryConstruct(new ExtraordinaryConstruct(
            0, body.Id, "wall", 1, bounds.Beyond(4), [bounds.Beyond(4)], 10, 10, world.CurrentDate.TotalHours, world.CurrentDate.TotalHours + 10, "barrier"));
        bool Raised() => LivingScopeProjector.Build(world, city).Processes.Any(p => p.Kind == "extraordinary-construct");
        body.MoveTo(bounds.Beyond(4 + BodyReach.Cells), world.CurrentDate.TotalHours);
        Assert.False(Raised()); // sem jogador, só o que cai no limite

        Assert.True(body.Incarnate("p-1").IsSuccess);
        bool atTheEdge = Raised();
        body.MoveTo(bounds.Beyond(5 + BodyReach.Cells), world.CurrentDate.TotalHours);

        Assert.Equal((true, false), (atTheEdge, Raised()));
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

    /// <summary>O índice dos corpos conduzidos diz o mesmo que varrer os vivos quando alguém entra, sai, chega já conduzido ou o mundo reabre.</summary>
    [Fact]
    public void The_index_of_driven_bodies_says_what_a_scan_of_the_living_says()
    {
        var (world, _, _, body, mate) = Village();
        void Check(int expected, WorldState at)
        {
            Assert.Equal(at.Npcs.Where(n => n.IsAlive && n.ControllerId is not null).Select(n => n.Id.Value).Order(), at.AliveNpcIndex.Driven.Select(n => n.Id.Value).Order());
            Assert.Equal(expected, at.AliveNpcIndex.Driven.Count);
        }
        Check(0, world);
        Assert.True(body.Incarnate("p-1").IsSuccess);
        Assert.True(mate.Incarnate("p-2").IsSuccess);
        Check(2, world);
        Check(2, WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)));
        mate.ReleaseController();
        Check(1, world);
        world.RemoveNpc(body.Id);
        Check(0, world);
        world.AddNpc(body);
        Check(1, world);
        body.Disappear(world.CurrentDate.TotalHours);
        Check(0, world);
    }
}
