using LivingWorld.Api.Periods;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#195: a oficina e a lavoura novas nascem onde a vida de cada dia pede, não no lote mais perto do largo.</summary>
public class WorkPlacesTests
{
    private const int Farm = 1, Forge = 2, Quiet = 99;
    private static readonly ulong[] Seeds = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private static (CellCoord At, WorldState World, City City) Place(ulong seed, int type, bool on, Func<PlaceRules, PlaceRules>? change = null, int crew = 4, bool marriage = true, bool hearth = true)
    {
        var (world, _) = MenuWorlds.Load("cidade-media", seed, r => { if (!hearth) r.Remove("Hearth"); if (!marriage) r.Remove("Marriage"); }, streets: r => r with { Places = on ? (change ?? (p => p))(r.Places!) : null });
        return (Choose(world, type, crew).Lot, world, world.ActiveCities().OrderBy(c => c.Id.Value).First());
    }

    /// <summary>O lote que uma obra nova deste tipo escolhe agora, e o prédio que ela faria nele.</summary>
    private static (CellCoord Lot, Building Built) Choose(WorldState world, int type, int crew = 4)
    {
        var city = world.ActiveCities().OrderBy(c => c.Id.Value).First();
        var id = new BuildingId(world.NextBuildingId);
        var candidate = new Building(id, city.Id, type, world.CurrentDate.TotalHours, shape: BuildingSizes.For(world, id, type, crew));
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        var (lot, shape) = WorkPlaces.Resolve(candidate, city, world, bounds, type, crew, founder: null)!.Value;
        return (lot.Position, new Building(id, city.Id, type, world.CurrentDate.TotalHours, lot.Position, lot.Orientation, shape: shape));
    }

    private static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>Quanto incômodo a obra nova traz a quem ainda não tinha.</summary>
    private static double NewNuisance(WorldState world, CellCoord at) =>
        world.Households.Where(h => !h.IsEmpty).Sum(h =>
            Math.Max(0, WorkPlaces.NuisanceTo(PlaceRules.Default, 1, Apart(h.Location, at)) - WorkPlaces.NuisanceAt(world, h.Location)));

    [Fact]
    public void Rule_off_keeps_the_lot_nearest_to_the_square()
    {
        var (at, world, city) = Place(1, Forge, on: false);
        Assert.Equal(BySquare(world, city), at);
    }

    /// <summary>O lote livre mais perto do largo para uma ferraria.</summary>
    private static CellCoord BySquare(WorldState world, City city)
    {
        var id = new BuildingId(world.NextBuildingId);
        var candidate = new Building(id, city.Id, Forge, world.CurrentDate.TotalHours, shape: BuildingSizes.For(world, id, Forge, 4));
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        return BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true)!.Value.Lot.Position;
    }

    [Fact]
    public void New_forge_disturbs_fewer_homes_than_the_lot_by_the_square()
    {
        int better = 0;
        double sumOn = 0, sumOff = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, _) = Place(seed, Forge, on: true);
            var (old, _, _) = Place(seed, Forge, on: false);
            double on = NewNuisance(world, at), off = NewNuisance(world, old);
            sumOn += on;
            sumOff += off;
            if (on <= off) better++;
        }
        Assert.True(better >= 9 && sumOn < sumOff, $"incomoda menos ou igual em {better} de {Seeds.Length}: {sumOn:F1} contra {sumOff:F1}");
    }

    /// <summary>Na vila em que todo adulto já casou, a da medida. Com o costume (#192) e 60 sementes ela acerta 56 (sem ele, 58), e em 10 o acaso já dá 8.</summary>
    [Fact]
    public void Without_nuisance_the_forge_goes_where_the_walk_of_workers_and_customers_is_shorter()
    {
        int better = 0;
        double sumOn = 0, sumOff = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, _) = Place(seed, Forge, on: true, p => p with { NuisanceByLocationType = new Dictionary<int, double>() }, marriage: false);
            var (old, _, _) = Place(seed, Forge, on: false, marriage: false);
            // as horas de caminho num ano: a turma (quatro adultos sem ofício, os mais perto) vem todo dia; a lavoura que compra a ferramenta, uma vez por mês
            double days = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
            var idle = world.Households.Where(h => !h.IsEmpty).SelectMany(h => h.Members.Select(m => world.FindNpc(m))
                .Where(n => n is { IsAlive: true, Employer: null } && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult)
                .Select(_ => h.Location)).ToList();
            Assert.True(idle.Count >= 4, $"semente {seed}: {idle.Count} sem ofício");
            double Walk(CellCoord cell) => days * idle.Select(home => StreetRoutes.CostOf(world, home, cell).Cost).Order().Take(4).Sum()
                + world.Calendar.MonthsPerYear * world.Workplaces.Where(w => w.LocationType.Id == Farm).Min(w => StreetRoutes.CostOf(world, w.Location, cell).Cost);
            sumOn += Walk(at);
            sumOff += Walk(old);
            if (Walk(at) <= Walk(old)) better++;
        }
        Assert.True(better >= 9 && sumOn < sumOff, $"caminho menor ou igual em {better} de {Seeds.Length}: {sumOn:F1} contra {sumOff:F1} h por ano\n");
    }

    [Fact]
    public void New_farm_goes_to_the_edge_where_its_field_takes_less_land_from_the_town()
    {
        int better = 0, sumOn = 0, sumOff = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, city) = Place(seed, Farm, on: true, crew: 20);
            var (old, _, _) = Place(seed, Farm, on: false, crew: 20);
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
            int InTown(CellCoord cell)
            {
                int cells = 0;
                for (int dy = -10; dy <= 10; dy++)
                    for (int dx = -10; dx <= 10; dx++)
                        if (bounds.Contains(new CellCoord(cell.X + dx, cell.Y + dy))) cells++;
                return cells;
            }
            int on = InTown(at), off = InTown(old);
            sumOn += on;
            sumOff += off;
            if (on <= off && Apart(at, city.Location) >= Apart(old, city.Location)) better++;
        }
        Assert.True(better >= 9 && sumOn < sumOff, $"mais na borda em {better} de {Seeds.Length}: {sumOn} contra {sumOff} células da vila no campo");
    }

    /// <summary>A vizinhança que já ouve o martelo custa menos à ferraria nova. O par é o mesmo mundo com um ofício que não incomoda no mesmo lote.
    /// Isso não basta para juntar os ofícios (#900): com lote longe das casas a ferraria vai para lá (medido: mais perto em 2 de 20 no traçado antigo e
    /// em 0 de 20 com as ruas do #681), mas nunca se afasta por causa da outra.
    /// O prédio vizinho é o mesmo nos dois lados e só o ofício muda: o de outro tipo tem outra planta, e a da ferraria tomava um lote que o quieto deixava livre.
    /// Com o pátio de lenha (#189) as três vilas em que ninguém ouviria o martelo novo não têm o que baratear.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")] // um par de mundos por semente, vinte sementes
    public void A_new_forge_is_never_farther_from_a_forge_than_from_a_quiet_shop_on_the_same_lot(bool hearth)
    {
        int nearer = 0, farther = 0, cheaper = 0, dearer = 0, heard = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            (int Cells, double Added) Gap(int neighbour)
            {
                var (_, world, city) = Place(seed, Forge, on: true, hearth: hearth);
                var at = BySquare(world, city); // no meio das casas
                var shop = new Building(world.NextBuildingIdAndAdvance(), city.Id, Forge, 0, at);
                world.AddBuilding(shop);
                world.AddWorkplace(new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(neighbour), at, 4, [],
                    new Dictionary<ResourceType, long>(), Money.Zero, new Dictionary<ResourceType, long>(), city.Id, shop.Id));
                return (Apart(at, Choose(world, Forge).Lot), NewNuisance(world, at));
            }
            var (forge, quiet) = (Gap(Forge), Gap(Quiet));
            if (forge.Cells < quiet.Cells) nearer++;
            if (forge.Cells > quiet.Cells) farther++;
            if (quiet.Added > 0) heard++;
            if (forge.Added < quiet.Added) cheaper++;
            if (forge.Added > quiet.Added) dearer++;
        }
        Assert.True(heard >= (hearth ? 17 : 18) && cheaper == heard && dearer == 0 && farther == 0, $"incômodo novo menor em {cheaper} de {heard} que ouvem, maior em {dearer}, mais perto em {nearer}, mais longe em {farther} de 20");
    }

    /// <summary>Sem água no mapa a vila é a de antes: a oficina fica no lote de sempre e a casa não ouve ofício nenhum.</summary>
    [Fact]
    public void A_world_without_water_on_the_map_places_as_before()
    {
        static WorldState Dry(bool on)
        {
            var (world, _) = MenuWorlds.Load("cidade-media", 2, streets: r => r with { Places = on ? r.Places : null });
            var root = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
            int wet = 0;
            void Drain(System.Text.Json.Nodes.JsonNode? node)
            {
                if (node is System.Text.Json.Nodes.JsonArray list) foreach (var item in list) Drain(item);
                if (node is not System.Text.Json.Nodes.JsonObject o) return;
                foreach (var key in o.Select(p => p.Key).ToList())
                    if (key == "HasWater") { if (o[key]!.GetValue<bool>()) wet++; o[key] = false; }
                    else Drain(o[key]);
            }
            Drain(root);
            Assert.True(wet > 0);
            return WorldSnapshot.Deserialize(root.ToJsonString());
        }
        var (dryOn, dryOff) = (Dry(on: true), Dry(on: false));
        foreach (int type in new[] { Farm, Forge }) Assert.Equal(Choose(dryOff, type).Lot, Choose(dryOn, type).Lot);
        Assert.All(dryOn.Households, h => Assert.Equal(0, WorkPlaces.NuisanceAt(dryOn, h.Location)));
        Assert.NotEqual(Place(2, Forge, on: false).At, Place(2, Forge, on: true).At); // com água, a mesma semente escolhe outro lote
    }

    /// <summary>O incômodo é do cenário: o mesmo tipo 2 é ferraria na vila do menu e museu no Bairro das Horas, conselho no Vale da Brasa.</summary>
    [Theory]
    [InlineData("cidade-media", "Ferraria")]
    [InlineData("vale-da-brasa", "Marcenaria")]
    [InlineData("campina-do-poente", "Marcenaria")]
    [InlineData("bairro-das-horas", null)]
    [InlineData("altos-do-varal", null)]
    [InlineData("sandbox-casal", null)]
    public void Only_the_noisy_trade_of_each_world_disturbs_the_homes_beside_it(string period, string? noisy)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(DefaultPeriodSeeder.DataPayloadFor(period) ?? DefaultPeriodSeeder.PayloadFor(period))!.AsObject();
        root.Remove(PeriodPacks.Key); // os poderes do pacote não mudam o traçado
        var names = root["Descriptors"]!["LocationType"]!.AsArray().ToDictionary(t => (int)t!["Id"]!, t => (string)t!["Name"]!);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        Assert.Equal(noisy is null ? [] : [noisy], world.StreetRules.Places!.NuisanceByLocationType.Keys.Select(id => names[id]));
        Assert.Contains(world.Workplaces, w => w.LocationType.Id == Forge); // todos têm o tipo 2, cada um o seu
        foreach (var place in world.Workplaces.Where(w => names[w.LocationType.Id] == noisy)) Assert.True(WorkPlaces.NuisanceAt(world, place.Location) > 0);
        if (noisy is null) Assert.All(world.Workplaces, w => Assert.Equal(0, WorkPlaces.NuisanceAt(world, w.Location)));
    }

    /// <summary>A mesma obra do tipo 2, no mesmo mundo: onde ele é ferraria foge das casas; onde não é, fica onde o caminho manda.</summary>
    [Fact]
    public void Type_two_flees_the_homes_only_where_the_scenario_says_it_is_a_forge()
    {
        Assert.Empty(PlaceRules.Default.NuisanceByLocationType);
        double forge = 0, museum = 0;
        foreach (ulong seed in Seeds)
        {
            var (at, world, _) = Place(seed, Forge, on: true);
            forge += NewNuisance(world, at);
            museum += NewNuisance(world, Place(seed, Forge, on: true, p => p with { NuisanceByLocationType = PlaceRules.Default.NuisanceByLocationType }).At);
        }
        Assert.True(forge < museum, $"casas perto: ferraria {forge:F1}, sem ofício que incomode {museum:F1}");
    }

    [Fact]
    public void Same_world_chooses_the_same_lot() => Assert.Equal(Place(5, Forge, on: true).At, Place(5, Forge, on: true).At);

    /// <summary>Épica #687: o mundo gravado antes da regra reabre com o mesmo hash, e nele a regra fica desligada.</summary>
    [Fact]
    public void A_world_saved_before_the_places_reopens_with_the_same_hash_and_the_rule_off()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var (removed, same, reopened) = SavedBefore.Reopen(world, "Places", "FounderHouse");
        Assert.Equal(1, removed);
        Assert.True(same);
        Assert.Null(reopened.StreetRules.Places);
        Assert.NotNull(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)).StreetRules.Places);
    }
}
