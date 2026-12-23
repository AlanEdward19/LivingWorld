using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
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
    private const int Months = 72, Seeds = 6;

    /// <summary>Seis mundos por braço, em seis anos: a pesca nasce na maioria; a obra em menos, porque depende de gente bastante ficar nela na mesma
    /// cidade. O mínimo contado é o medido; no controle não pode nascer nenhum.</summary>
    [Theory]
    [InlineData(TradeActivity.Fishing, 10, 4)]
    [InlineData(TradeActivity.SiteWork, 16, 2)]
    public void Work_without_a_place_becomes_a_trade_where_it_feeds_people_for_years_and_never_without_its_cause(string activity, int farmJobs, int atLeast)
    {
        var born = new bool[Seeds];
        var control = new bool[Seeds];
        Parallel.For(0, Seeds * 2, i =>
        {
            bool cause = i < Seeds;
            var world = Lived(activity, i % Seeds + 1, cause, farmJobs);
            (cause ? born : control)[i % Seeds] = world.TradeBook?.Trades.Exists(t => t.Activity == activity) == true;
            if (!cause || world.TradeBook?.Trades.Find(t => t.Activity == activity) is not { } trade) return;
            var people = world.AliveNpcIndex.Alive.Where(n => n.Profession.Id == trade.ProfessionId).ToList();
            Assert.All(people, n => Assert.Null(n.Employer)); // empregado, a pessoa volta ao ofício do lugar
        });

        Assert.True(born.Count(b => b) >= atLeast, $"nasceu em {born.Count(b => b)} de {Seeds}: {string.Join(' ', born)}");
        Assert.All(control, Assert.False);
    }

    private static WorldState Lived(string activity, int seed, bool cause, int farmJobs)
    {
        bool works = activity == TradeActivity.SiteWork;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!.AsObject();
        root["Seed"] = seed;
        root["InitialPopulation"] = 60;
        root["Workplaces"]![0]!["MaxVacancies"] = farmJobs; // poucas vagas nos dois braços: há quem precise de outro sustento
        root["BuildingRecipes"]!["12"] = JsonNode.Parse("""{"Inputs": {}, "TicksToBuild": 200000, "HousingCapacityProvided": 0}"""); // uma catedral
        root["Cities"]![0]!["Treasury"] = 600000;
        root["EmergentTrades"] = new JsonObject { ["MinMonths"] = 36, ["RecognitionChancePm"] = 200, ["MinPractitioners"] = 2 };
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        if (works && cause) Assert.True(ConstructionSystem.StartConstruction(world, world.Cities[0].Id, 12).IsSuccess);
        if (!works) world.UseInvention(world.InventionRules! with { FishKgPerWaterCell = 5000 });
        for (int month = 0; month < Months; month++)
        {
            if (!works && cause) GiveBoats(world); // quem perdeu a canoa ganha outra
            clock.Run(world, world.Calendar.HoursPerMonth);
        }
        return world;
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
