using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#1367: as metrópoles prontas do menu são só dado: gente morando em prédio de vários andares, empregada nos lugares da cidade, com aluguel diferente em cada bairro.</summary>
public class Metropolis1367Tests
{
    private const int House = -1, Hospital = 33, Police = 31;

    private static JsonObject City(string id) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", $"{id}.json")))!.AsObject();

    private static (WorldState World, WorldClock Clock) Open(JsonObject root)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    /// <summary>Onde há quartel, a vaga do hospital não cai nele: cada ofício do catálogo tem o seu lugar e a sua habilidade.</summary>
    [Fact]
    public void The_nurse_does_not_work_at_the_fire_station()
    {
        static List<JsonObject> Careers(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", file)))!["Careers"]!["careers"]!.AsArray().Select(c => c!.AsObject()).ToList();
        var fire = Careers("firefighters.json");
        var station = fire.Select(c => (int)c["employerType"]!).ToHashSet();
        Assert.DoesNotContain(Careers("careers.json"), c => station.Contains((int)c["employerType"]!));
        Assert.All(Careers("careers.json").Concat(fire).GroupBy(c => (int)c["skillId"]!), g => Assert.Single(g.Select(c => (string)c["skillName"]!).Distinct()));
    }

    [Theory]
    [InlineData("porto-aurora")]
    [InlineData("serra-clara")]
    public void A_ready_city_opens_lived_in_and_at_work(string id)
    {
        var (world, clock) = Open(City(id));

        Assert.True(world.Npcs.Count >= 150);
        Assert.All(world.Households, h => Assert.NotNull(h.Dwelling));
        var byBuilding = world.Households.GroupBy(h => h.Dwelling!.Value).ToDictionary(g => g.Key, g => g.Count());
        Assert.All(world.Buildings, b => Assert.True(byBuilding.GetValueOrDefault(b.Id) <= DwellingCapacity.Of(world, b)));
        Assert.True(world.Buildings.Count(b => DwellingCapacity.FloorsOf(b) >= 3 && byBuilding.GetValueOrDefault(b.Id) >= 3) >= 4); // prédios de apartamento cheios de gente
        Assert.Equal(byBuilding.Where(b => world.FindBuilding(b.Key)!.BuildingTypeId != House).Sum(b => b.Value), world.Careers!.Tenancies!.Count);
        Assert.True(world.Careers.Tenancies!.Max(t => t.Rent) >= 4 * world.Careers.Tenancies!.Min(t => t.Rent)); // o bairro pesa no bolso
        Assert.All(world.Careers.Tenancies!, t => Assert.Contains(world.Careers.Bills, b => b.Household == t.Household && b.Bill == "aluguel"));

        var staffed = world.Careers.Jobs.Select(j => j.Employer).ToHashSet();
        Assert.All(world.Workplaces.Where(w => w.Building is not null), w => Assert.Contains(w.Id.Value, staffed));
        Assert.All(new[] { Hospital, Police }, type => Assert.Contains(world.Buildings, b => b.BuildingTypeId == type && DwellingCapacity.FloorsOf(b) >= 2));
        foreach (var building in world.Buildings.Where(b => b.BuildingTypeId != House)) // a mobília do dado cabe no prédio que o dado pede
            Assert.DoesNotContain(HomeFurniture.Of(building, world.ObjectCatalog!), p => p.Spot is null && p.Id != "single-bed"); // a cama de solteiro entra quando alguém precisa dela

        var (again, clock2) = Open(City(id));
        clock.Run(world, 6);
        clock2.Run(again, 6);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(again));
    }

    /// <summary>No prédio com várias famílias cada um dorme na sua cama: a de casal só se divide com o cônjuge.</summary>
    [Theory]
    [InlineData("porto-aurora")]
    [InlineData("serra-clara")]
    public void Nobody_shares_a_bed_but_with_the_spouse(string id)
    {
        var (world, clock) = Open(City(id));
        int asleep = 0, noBed = 0;
        for (int hour = 0; hour < 72; hour++)
        {
            clock.Run(world, 1);
            foreach (var home in world.Buildings)
            {
                var beds = new Dictionary<int, List<Domain.Population.Npc>>();
                foreach (var npc in world.HouseholdsIn(home.Id).SelectMany(h => h.Members).Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.CurrentAction == Domain.Behavior.ActionType.Sleep && n.Interior?.Building == home.Id))
                {
                    asleep++;
                    if (SleepPlace.Of(world, home, npc) is not { IsBed: true } bed) { noBed++; continue; }
                    if (!beds.TryGetValue(bed.Piece, out var there)) beds[bed.Piece] = there = [];
                    Assert.All(there, other => Assert.True(other.Spouse == npc.Id, $"{npc.Name} e {other.Name} na mesma cama, em {home.Id}"));
                    there.Add(npc);
                }
            }
        }

        Assert.True(asleep > 1000);
        Assert.True(noBed * 50 <= asleep, $"{noBed} de {asleep} fora da cama"); // ninguém dorme no chão por falta de cama
    }

    /// <summary>Sem a regra das camas no dado, vale a trava do motor: a cama de casal não junta famílias.</summary>
    [Fact]
    public void Without_the_bed_rule_two_families_still_never_share_a_bed()
    {
        var root = City("porto-aurora");
        root.Remove("FamilyBeds");
        var (world, clock) = Open(root);
        int asleep = 0;
        for (int hour = 0; hour < 48; hour++)
        {
            clock.Run(world, 1);
            foreach (var home in world.Buildings)
                foreach (var bed in world.HouseholdsIn(home.Id).SelectMany(h => h.Members).Select(m => world.FindNpc(m)!).Where(n => n.IsAlive)
                    .Select(n => (Npc: n, Bed: SleepPlace.Of(world, home, n))).Where(x => x.Bed is { IsBed: true }).GroupBy(x => x.Bed!.Value.Piece))
                {
                    asleep += bed.Count();
                    Assert.All(bed, a => Assert.All(bed, b => Assert.True(a.Npc.Household == b.Npc.Household || a.Npc.Spouse == b.Npc.Id, $"{a.Npc.Name} e {b.Npc.Name}")));
                }
        }

        Assert.True(asleep > 500);
    }

    [Fact]
    public void A_family_that_starts_renting_needs_a_real_vacancy()
    {
        var root = City("porto-aurora");
        root["AuthoredHouseholds"]![0]!["Rental"] = "Edifício que não existe";
        Assert.Contains("não existe em Rentals", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);

        root = City("porto-aurora");
        string crowded = root["AuthoredHouseholds"]![0]!["Rental"]!.GetValue<string>();
        foreach (var family in root["AuthoredHouseholds"]!.AsArray().Where(f => f!["Rental"] is not null)) family!["Rental"] = crowded;
        Assert.Contains("já está cheia", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    /// <summary>As casas próprias formam três bairros separados no mapa, cada uma de frente para a rua, e sobra lote na cidade velha.</summary>
    [Theory]
    [InlineData("porto-aurora")]
    [InlineData("serra-clara")]
    public void Own_houses_form_three_districts_on_the_map(string id)
    {
        var root = City(id);
        var world = Open(City(id)).World;
        var owned = root["AuthoredHouseholds"]!.AsArray().Select(h => h!["Home"]).OfType<JsonNode>().Select(h => (X: (int)h["X"]!, Y: (int)h["Y"]!, Floors: (int)h["Floors"]!)).ToList();
        Assert.Equal(28, owned.Count);
        int old = owned.Where(h => h.Floors == 2).Min(h => h.X) - 6; // onde a cidade velha acaba
        Assert.Equal((7, 14, 7), (owned.Count(h => h.Floors == 2), owned.Count(h => h.X > old && h.Floors == 1), owned.Count(h => h.X < old)));
        Assert.True(owned.Where(h => h.Floors == 2).Max(h => h.Y) < owned.Where(h => h.X > old && h.Floors == 1).Min(h => h.Y));

        var streets = CityStreets.AllStreetCells(world).ToHashSet();
        foreach (var at in owned)
        {
            var house = world.Buildings.Single(b => b.Position == new CellCoord(at.X, at.Y));
            var step = Simulation.Players.PlayerGround.DoorOf(house)!.Value.Doorstep;
            Assert.DoesNotContain(step, streets); // a porta tem calçada na frente
            Assert.Contains(streets, c => Math.Abs(c.X - step.X) + Math.Abs(c.Y - step.Y) <= 4);
        }
    }

    /// <summary>Numa cidade com apartamentos, a família que constrói encomenda a casa do cenário, não um prédio de seis famílias.</summary>
    [Theory]
    [InlineData("porto-aurora")]
    [InlineData("serra-clara")]
    public void A_family_that_builds_orders_a_house_and_not_a_block_of_flats(string id) =>
        Assert.Equal(House, BuildWorks.HouseTypeOf(Open(City(id)).World));

    [Fact]
    public void The_new_house_gets_the_size_the_scenario_draws()
    {
        var world = Open(City("serra-clara")).World;
        var home = world.Households.First(h => h.Members.Any(m => world.FindNpc(m)!.AgeYears(world.CurrentDate) >= 18));
        var members = home.Members.Select(m => world.FindNpc(m)!).ToList();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.True(BuildWorks.StartHouse(world, ctx, world.FindActiveCity(home.City)!, home, members, by: home.Head.Value));
        var site = world.Buildings.Single(b => b.UnderWork is not null);
        Assert.Equal(House, site.BuildingTypeId);
        Assert.Equal(1, DwellingCapacity.Of(world, site));
        Assert.Contains(site.Shape, BuildingSizes.Choices(world, House, world.ObjectCatalog!.Rooms!.ShapeFor(House))); // a do cenário, ou a menor dela
    }

    [Theory]
    [InlineData("porto-aurora")]
    [InlineData("serra-clara")]
    public void Crimes_against_people_are_on_and_the_sexual_ones_never_reach_a_minor(string id)
    {
        var world = Open(City(id)).World;
        var rules = world.CrimeRules!;
        Assert.True(rules.Enabled && rules.SexualViolenceOn && rules.DomesticOn && rules.KidnappingOn);
        Assert.Equal((18, 18, 18, 18), (rules.SexualViolence!.MinAgeYears, rules.SexualViolence.MinVictimAgeYears, rules.Kidnapping!.MinAgeYears, rules.Kidnapping.PossessionMinVictimAgeYears));
        Assert.Equal((0.0, 0.0, 0.0), (rules.Justice.ExecutionShare, rules.SexualViolence.ExecutionShare, rules.Kidnapping.ExecutionShare)); // hoje não há pena de morte

        int Age(Npc npc) => npc.AgeYears(world.CurrentDate);
        var rng = world.Rng.OneShot("t");
        int chosen = 0, minors = world.Npcs.Count(n => Age(n) < 18);
        Assert.True(minors > 10);
        foreach (var offender in world.Npcs.Where(n => Age(n) >= 18))
            foreach (var other in world.Npcs.Where(n => n.Id != offender.Id)) // todo mundo se conhece: o pior caso, com criança e adolescente ao alcance
                world.GetOrCreateRelationship(new RelationshipKey(offender.Id, other.Id), 0);
        foreach (var offender in world.Npcs.Where(n => Age(n) >= 18))
            for (int i = 0; i < 20; i++)
                if (SexualViolence.Target(world, rules.SexualViolence, offender, rng) is { } victim)
                {
                    chosen++;
                    Assert.True(Age(victim) >= 18, $"{victim.Name}, {Age(victim)} anos");
                }

        Assert.True(chosen > 100);
    }

    [Fact]
    public void Painted_ground_covers_the_map_and_refuses_what_leaves_it()
    {
        var world = Open(City("serra-clara")).World;
        Assert.Contains(Cells(world), c => c.HasWater);
        Assert.Contains(Cells(world), c => c.Terrain.Id == 1);
        Assert.Equal(world.Map.Width * world.Map.Height, Cells(world).Count());

        var root = City("serra-clara");
        root["Cells"]!["Patches"]![0]!["X"] = 150;
        Assert.Contains("Cells.Patches[0]: sai do mapa", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);

        static IEnumerable<Domain.Geography.Map.MapCell> Cells(WorldState world) =>
            from y in Enumerable.Range(0, world.Map.Height) from x in Enumerable.Range(0, world.Map.Width) where world.Map.TryGetCell(new CellCoord(x, y), out _) select world.Map.TryGetCell(new CellCoord(x, y), out var cell) ? cell : null!;
    }
}
