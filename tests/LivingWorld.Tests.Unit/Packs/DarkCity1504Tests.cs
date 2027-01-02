using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Organizations;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1504: a cidade do vigilante e a cidade irmã dela: o que o dado das duas pede ao motor.</summary>
public class DarkCity1504Tests(DarkCity1504Tests.Seen seen) : IClassFixture<DarkCity1504Tests.Seen>
{
    public sealed class Seen
    {
        internal WorldState World { get; } = PackFixtures.World(PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key))).World;
    }

    private Npc Who(string name) => seen.World.Npcs.Single(n => n.Name == name);

    /// <summary>A garoa é de Goteira: cai em toda casa e loja das ilhas e em nenhuma outra cidade. Se as ilhas andarem no mapa e o retângulo não, isto falha.</summary>
    [Fact]
    public void It_rains_more_over_all_of_goteira_and_over_no_other_city()
    {
        bool Rainy(CellCoord at) => LivingWorld.Simulation.Climate.WeatherNow.PlaceOf(seen.World, new() { Region = seen.World.Map.Regions.First(r => r.Cells.Contains(at)).Id.Value }) is { WetDays: > 1, Rain: > 1 };
        foreach (var city in seen.World.ActiveCities())
        {
            bool goteira = city.Name == "Goteira City";
            Assert.True(Rainy(city.Location) == goteira, city.Name);
            var wrong = seen.World.Buildings.Where(b => b.City == city.Id && Rainy(b.Position!.Value) != goteira).Select(b => $"{b.BuildingTypeId} em {b.Position}").ToList();
            Assert.True(wrong.Count == 0, $"{city.Name}: {wrong.Count} com o tempo errado: {string.Join("; ", wrong.Take(8))}");
        }
    }

    /// <summary>A quadra, a praça e o pátio ficam fora da área que a gente da cidade ocupa, e nem assim o mato nasce neles.</summary>
    [Fact]
    public void No_wild_tree_grows_in_a_court_a_square_or_a_yard()
    {
        var areas = seen.World.StreetRules.ClearAreas!;
        Assert.NotEmpty(areas);
        foreach (var a in areas)
            for (int y = a[1]; y < a[1] + a[3]; y++)
                for (int x = a[0]; x < a[0] + a[2]; x++) Assert.Null(LivingWorld.Simulation.Players.PlayerNature.TreeAt(seen.World, new CellCoord(x, y)));
    }

    /// <summary>O que o cliente recebe de uma cidade é o que cabe na área dela, e a área de uma não entra na da outra: prédio de uma cidade colado na vizinha encolhe as duas, e metade some da tela.</summary>
    [Fact]
    public void Every_building_of_every_city_reaches_the_screen()
    {
        foreach (var city in seen.World.ActiveCities())
        {
            var shown = LivingWorld.Api.Visual.Projection.CityProjector.Build(seen.World, city.Id).Value!.Buildings.Select(b => b.Id).ToHashSet();
            var lost = seen.World.Buildings.Where(b => b.City == city.Id && !shown.Contains(b.Id)).Select(b => $"{b.BuildingTypeId} em {b.Position}").ToList();
            Assert.True(lost.Count == 0, $"{city.Name}: {lost.Count} fora da tela: {string.Join("; ", lost.Take(8))}");
        }
    }

    /// <summary>A pista do aeródromo, a calçada do cais e o gramado da mansão também não são mato.</summary>
    [Fact]
    public void No_wild_tree_grows_on_a_runway_a_sidewalk_or_a_lot()
    {
        var grown = new List<string>();
        void Look(string what, int x, int y)
        {
            if (LivingWorld.Simulation.Players.PlayerNature.TreeAt(seen.World, new CellCoord(x, y)) is not null) grown.Add($"{what} {x},{y}");
        }
        for (int x = 1348; x <= 1540; x++)
            for (int y = 448; y <= 474; y++)
                if (y <= 454 && y >= 449 || y >= 465) Look("pista", x, y);
        for (int x = 1596; x < 1640; x++) for (int y = 510; y < 540; y++) Look("mansão", x, y);
        foreach (var city in seen.World.ActiveCities())
            if (city.Name is "Goteira City" or "Blefaven") foreach (var street in seen.World.Map.Settlements.Single(s => s.Cell == city.Location).Streets!) Look("calçada", street.X, street.Y);
        Assert.Empty(grown);
    }

    /// <summary>O motor só conhece a rua que se liga ao centro da cidade: com o centro dentro de uma quadra, a cidade fica sem rua, e o carro, sem vaga. O resto são tabuleiros de ponte e pedaços além da água, em que não se constrói.</summary>
    [Fact]
    public void Each_city_of_the_scenario_knows_its_own_streets()
    {
        foreach (var city in seen.World.ActiveCities())
            if (seen.World.Map.Settlements.FirstOrDefault(s => s.Cell == city.Location) is { Streets.Count: > 0 } drawn)
                Assert.True(CityStreets.Of(seen.World, city).Count >= drawn.Streets.Count * 0.69, $"{city.Name}: {CityStreets.Of(seen.World, city).Count} de {drawn.Streets.Count}");
    }

    [Fact]
    public void One_drives_from_any_hero_city_to_the_dark_one_and_to_its_sister()
    {
        var world = seen.World;
        var streets = world.Map.Settlements.SelectMany(s => s.Streets).ToHashSet();
        var reached = new HashSet<CellCoord> { streets.First() };
        var next = new Queue<CellCoord>(reached);
        while (next.TryDequeue(out var at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (new CellCoord(at.X + dx, at.Y + dy) is var near && streets.Contains(near) && reached.Add(near)) next.Enqueue(near);
        foreach (string name in new[] { "Megalópolis", "Centrolândia", "Goteira City", "Blefaven" })
        {
            var city = world.ActiveCities().Single(c => c.Name == name);
            Assert.Contains(reached, c => Math.Abs(c.X - city.Location.X) <= 12 && Math.Abs(c.Y - city.Location.Y) <= 12);
        }
    }

    /// <summary>As famílias do crime são patrões: o chefe é dono da fachada, e quem trabalha nela recebe dele.</summary>
    [Fact]
    public void The_crime_families_own_their_fronts_and_give_jobs()
    {
        var world = seen.World;
        foreach (var (boss, kinds) in new[] { ("Carmino Falcão", new[] { 208, 212 }), ("Salvador Maronita", [211]), ("Osvaldo Copa-Pote", [209, 210]), ("Rolando Demonte", [224]) })
        {
            var who = Who(boss);
            Assert.Contains(world.Organizations!.Of(who.Id.Value), o => o.CurrentLeader == who.Id.Value && o.Treasury.Amount > 0);
            foreach (int kind in kinds)
            {
                var front = world.Workplaces.Single(w => w.LocationType.Id == kind);
                Assert.Equal(who.Id, front.Owner);
                Assert.Contains(world.Npcs, n => world.Careers!.JobOf(n.Id.Value)?.Employer == front.Id.Value);
            }
        }
    }

    [Fact]
    public void Who_wears_a_mask_or_belongs_to_a_family_is_an_adult_with_something_to_live_on()
    {
        var world = seen.World;
        foreach (string name in new[] { "Breno Uéine", "Alfredo Pena", "Tito Dracco", "Bárbara Jordão", "Ricardo Graúna", "Celina Quilha", "João Ninguém", "Razal Gulão", "Tália Gulão" })
        {
            Assert.True(Who(name).AgeYears(world.CurrentDate) >= 18, name);
            Assert.True(world.Careers!.JobOf(Who(name).Id.Value) is not null, name);
        }
        Assert.All(world.Organizations!.All.SelectMany(o => o.Members), m => Assert.True(world.FindNpc(new NpcId(m.Npc))!.AgeYears(world.CurrentDate) >= 18));
        var breno = Who("Breno Uéine");
        Assert.Equal(breno.Household, Who("Tito Dracco").Household);
        Assert.Equal(breno.Id, world.Workplaces.Single(w => w.LocationType.Id == 207).Owner);
        Assert.NotNull(OrganizationMechanic.Ineligible(world, world.OrganizationRules!.Find("familia-do-crime")!, breno.City, null, breno) ?? Rackets.Ineligible(world, world.OrganizationRules.Find("familia-do-crime")!.Racket!, breno));
    }

    [Fact]
    public void Each_dark_city_has_its_fire_station_and_its_police_is_the_guard()
    {
        var world = seen.World;
        foreach (string name in new[] { "Goteira City", "Blefaven" })
        {
            var city = world.Cities.Single(c => c.Name == name);
            var station = world.Workplaces.Single(w => w.City == city.Id && w.LocationType.Id == 30);
            Assert.Equal(4, world.Careers!.Jobs.Count(j => j.Employer == station.Id.Value));
        }
        Assert.Equal([201, 221], world.CrimeRules!.CourtOn!.GuardPlaces!);
        CityWatch.Review(world, new TickContext(world, world.Rng, world.Scheduler, null));
        foreach (var (who, kind, name) in new[] { ("Vando Flores", 201, "Goteira City"), ("Dadá Redondo", 221, "Blefaven") })
        {
            Assert.Equal(kind, world.FindWorkplace(new WorkplaceId(world.Careers!.JobOf(Who(who).Id.Value)!.Employer))!.LocationType.Id);
            Assert.Contains(Who(who).Id.Value, world.Crime!.Court!.CityOf(world.Cities.Single(c => c.Name == name).Id.Value)!.Guards);
        }
    }

    [Fact]
    public void No_family_opens_the_world_with_the_whole_city()
    {
        var world = seen.World;
        var families = world.Organizations!.All.Where(o => o.Type == "familia-do-crime").ToList();
        var goteira = world.Cities.Single(c => c.Name == "Goteira City").Id;
        var shops = world.Workplaces.Where(w => w.City == goteira && !w.Closed).Select(w => (w.LocationType.Id, Rackets.Holder(world, families, w)?.Id)).Where(s => s.Item2 is not null).ToList();
        var streets = shops.GroupBy(s => s.Item2).Select(g => g.Count()).Order().ToList();
        Assert.True(streets.Count == families.Count(f => f.City == goteira) && streets[^1] * 2 <= shops.Count, string.Join(" ", shops));
    }

    [Fact]
    public void Nobody_was_a_parent_before_twenty()
    {
        var world = seen.World;
        foreach (var npc in world.Npcs.Where(n => world.Cities.First(c => c.Id == n.City).Name is "Goteira City" or "Blefaven"))
            foreach (var parent in new[] { npc.MotherId, npc.FatherId })
                if (parent is { } id && world.FindNpc(id) is { } who) Assert.True(who.AgeYears(world.CurrentDate) - npc.AgeYears(world.CurrentDate) >= 19.9, npc.Name);
    }

    /// <summary>O pacote e o jogo traduzem cada um os seus textos: o que está nos dois tem o mesmo nome em inglês.</summary>
    [Fact]
    public void In_english_everyone_has_a_single_name()
    {
        var game = JsonNode.Parse(PackFixtures.Read("..", "client", "godot", "lang", "en_US", "worlds.json"))!.AsObject();
        var pack = JsonNode.Parse(PackFixtures.Read("packs", "noite-de-goteira", "pack.json"))!;
        var both = pack["texts"]!["en_US"]!.AsArray().Select(p => (Text: p![0]!.GetValue<string>(), English: p[1]!.GetValue<string>())).Where(p => game.ContainsKey(p.Text)).ToList();
        Assert.NotEmpty(both);
        Assert.All(both, p => Assert.Equal(game[p.Text]!.GetValue<string>(), p.English));
    }
}
