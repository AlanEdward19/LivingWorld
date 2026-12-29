using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Emergence;

/// <summary>#96: a obra e a pesca viram ofício no mundo inteiro, pelo relógio, quando existe a causa delas: uma obra grande que paga por anos, ou
/// casas com canoa à beira de água farta. Na vila padrão o emprego sobra e ninguém vive disso tempo bastante. Cada braço de controle tira só a causa.</summary>
public class ActivityTradesTests
{
    private const int Seeds = 12;

    /// <summary>Doze mundos por braço, seis anos (a obra) ou dez (a pesca). Medido: a pesca nasceu em 12 de 12 sementes, sem fazenda nova em nenhum
    /// dos braços, a obra em 8 de 20 e, sem a causa, nenhuma das duas em nenhuma. O mínimo fica abaixo da taxa medida, porque qualquer mudança do motor sorteia mundos novos; o controle é que não admite exceção.</summary>
    [Theory]
    [InlineData(TradeActivity.Fishing, 10, 120, 9)]
    [InlineData(TradeActivity.SiteWork, 16, 72, 2)]
    public void Work_without_a_place_becomes_a_trade_where_it_feeds_people_for_years_and_never_without_its_cause(string activity, int farmJobs, int months, int least)
    {
        var born = new bool[Seeds];
        var control = new bool[Seeds];
        Parallel.For(0, Seeds * 2, i =>
        {
            bool cause = i < Seeds;
            var world = Lived(activity, i % Seeds + 1, cause, farmJobs, months);
            (cause ? born : control)[i % Seeds] = world.TradeBook?.Trades.Exists(t => t.Activity == activity) == true;
            if (!cause || world.TradeBook?.Trades.Find(t => t.Activity == activity) is not { } trade) return;
            var people = world.AliveNpcIndex.Alive.Where(n => n.Profession.Id == trade.ProfessionId).ToList();
            Assert.All(people, n => Assert.Null(n.Employer)); // empregado, a pessoa volta ao ofício do lugar
        });

        Assert.True(born.Count(b => b) >= least, $"nasceu em {born.Count(b => b)} de {Seeds}: {string.Join(' ', born)}");
        Assert.All(control, Assert.False);
    }

    private static WorldState Lived(string activity, int seed, bool cause, int farmJobs, int months)
    {
        bool works = activity == TradeActivity.SiteWork;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!.AsObject();
        root["Seed"] = seed;
        root["InitialPopulation"] = 60;
        root["Workplaces"]![0]!["MaxVacancies"] = farmJobs; // poucas vagas nos dois braços: há quem precise de outro sustento
        root["BuildingRecipes"]!["12"] = JsonNode.Parse("""{"Inputs": {}, "TicksToBuild": 200000, "HousingCapacityProvided": 0}"""); // uma catedral
        root["Cities"]![0]!["Treasury"] = 600000;
        root["EmergentTrades"] = new JsonObject { ["MinMonths"] = 36, ["RecognitionChancePm"] = 200, ["MinPractitioners"] = 2 };
        if (!works)
        {
            MoveToTheShore(root);
            // nos dois braços, a cidade não ergue fazenda (a receita 11, a única com lugar de trabalho): a nova absorve quem pescaria (5 de 12 com ela)
            root["BuildingRecipes"]!.AsObject().Remove("11");
            // o passo de verdade (1,4 m/s em células de 1,5 m), como nos mundos do menu: no mapa padrão três células custam quatro horas
            foreach (string weight in new[] { "Base", "AltitudeWeight" }) root["CostWeights"]![weight] = WorldScale.CellMeters / 1.4 / 3600;
        }
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        if (works && cause) Assert.True(ConstructionSystem.StartConstruction(world, world.Cities[0].Id, 12).IsSuccess);
        if (!works)
        {
            // peixe que chega para todos e 30 m de água à vista (20 células de 1,5 m): a vila inteira é ribeirinha, e não só a casa que caiu na margem
            world.UseInvention(world.InventionRules! with { FishKgPerWaterCell = 5000, WaterObservationRadius = 20 });
            // nos dois braços: a água chega à casa; com a ida à fonte, que vem antes de todo trabalho livre, o dia de quem pescaria vai nela
            world.NaturalWaterRules = world.NaturalWaterRules with { Fetch = LivingWorld.Domain.Economy.WaterFetchRules.Off };
        }
        for (int month = 0; month < months; month++)
        {
            if (!works && cause) GiveBoats(world); // quem perdeu a canoa ganha outra
            clock.Run(world, world.Calendar.HoursPerMonth);
        }
        return world;
    }

    /// <summary>A mesma vila, inteira, na beira d'água mais próxima, nos dois braços: no mapa sorteado ela às vezes nasce sem água nenhuma ao alcance, ou com a
    /// beira a quatro horas de caminhada, e aí a causa da pesca não existe.</summary>
    private static void MoveToTheShore(JsonObject root)
    {
        var map = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World.Map;
        var places = root["Workplaces"]!.AsArray().Concat(root["Cities"]!.AsArray()).Select(p => p!.AsObject()).ToList();
        var centre = new CellCoord((int)root["Cities"]![0]!["X"]!, (int)root["Cities"]![0]!["Y"]!);
        bool Dry(CellCoord c) => map.TryGetCell(c, out var cell) && !cell.HasWater;
        var by = map.Cells.Select(c => new CellCoord(c.Coord.X - centre.X, c.Coord.Y - centre.Y))
            .Where(d => Fishing.WaterCellsNear(map, new CellCoord(centre.X + d.X, centre.Y + d.Y), 1) > 0
                && places.TrueForAll(p => Dry(new CellCoord((int)p["X"]! + d.X, (int)p["Y"]! + d.Y))))
            .OrderBy(d => d.X * d.X + d.Y * d.Y).ThenBy(d => d.X).ThenBy(d => d.Y).First();
        foreach (var place in places) (place["X"], place["Y"]) = ((int)place["X"]! + by.X, (int)place["Y"]! + by.Y);
        (root["VillageX"], root["VillageY"]) = ((int)root["VillageX"]! + by.X, (int)root["VillageY"]! + by.Y);
    }

    /// <summary>Uma canoa em cada casa com água por perto: a causa da pesca (a peça que o mundo pode inventar), posta no começo.</summary>
    private static void GiveBoats(WorldState world)
    {
        var rules = world.InventionRules!;
        var wood = rules.Materials.First(m => !m.CoatingOnly && m.FloatsIn(rules.WaterDensityKgM3) && m.MaxThicknessMm >= 400);
        var rng = new WorldRng(3);
        IReadOnlyList<DesignPart> seed = [DesignSearch.NaturalPiece(wood)];
        Design? boat = null;
        for (int i = 0; i < 5000 && boat is null; i++)
        {
            var v = DesignSearch.Variant(seed, [], [wood], FailureMode.Capsizes, rng);
            if (PhysicsEvaluator.Evaluate(v, rules, rules.ReferenceRiderKg).Works) boat = Design.Create(v, 1, 1, 0, 0, DesignOrigin.Invented);
            else if (i % 7 == 0) seed = v;
        }
        if (world.Invention!.Designs.All(d => d.Id != boat!.Id)) world.Invention.AddDesign(boat!);
        foreach (var home in world.Households.Where(h => Fishing.WaterCellsNear(world.Map, h.Location, rules.WaterObservationRadius) > 0
            && world.Invention.BestCraft(h.Id.Value, rules).SpeedMmS <= 0).OrderBy(h => h.Id.Value))
            world.Invention.Items.Add(new CraftedItem(world.Invention.NextItemId++, boat!.Id, home.Id.Value, home.City, 1, long.MaxValue, 1000));
        world.Invention.Touch();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
