using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#257: onde está a gente de cada cidade do mundo de herói, hora a hora, num dia em passo fino: em casa, no serviço, na rua, fora do mapa (e por quê) e quantos carros rodam.
/// Relatório, sem asserção: <c>LW_CENSUS_OUT=arquivo bash scripts/test.sh --project longrunning --filter StreetCensusReport</c>.</summary>
[Trait("Category", "Report")]
[Trait("Category", "Measure")]
public class StreetCensusReport
{
    private const int StepMs = 5_000, EveryMs = 60_000;

    [Fact]
    public void Census()
    {
        var (world, clock) = Load(root =>
        {
            if (Environment.GetEnvironmentVariable("LW_CENSUS_ONSITE") == "1") foreach (var career in root["Careers"]!["careers"]!.AsArray()) career!["onSite"] = true;
        });
        Walk(world, clock);
    }

    /// <summary>O que custa ao motor de hoje um agregado cheio (só a conta dos moradores, sem ninguém na rua) e quanto leva derivar uma pessoa dele.</summary>
    [Fact]
    public void Pool_cost()
    {
        var text = new StringBuilder();
        foreach (int run in Enumerable.Range(0, 3))
            foreach (int people in run % 2 == 0 ? new[] { 0, 1500 } : [1500, 0])
            {
                var (world, clock) = Load(root =>
                {
                    foreach (var city in root["Cities"]!.AsArray())
                        if ((string)city!["Name"]! is "Goteira City" or "Megalópolis" or "Centrolândia" or "Pedra-Chave")
                            city["AggregatePool"] = new JsonObject { ["Count"] = people, ["WealthSum"] = people * 400L, ["HealthSum"] = people * 80L };
                });
                clock.Run(world, 24);
                double Spend(Action act, out double bytes)
                {
                    GC.Collect();
                    long before = GC.GetTotalAllocatedBytes(true);
                    var watch = Stopwatch.StartNew();
                    act();
                    double us = watch.Elapsed.TotalMicroseconds;
                    bytes = GC.GetTotalAllocatedBytes(true) - before;
                    return us;
                }
                double alive = world.AliveNpcIndex.Alive.Count;
                double hourly = Spend(() => clock.Run(world, 48), out double hourlyBytes) / (48 * alive);
                double fine = Spend(() => clock.Run(world, 720, StepMs), out double fineBytes) / (720 * alive);
                text.AppendLine($"agregado {people} por cidade: hora a hora {hourly:F1} us e {hourlyBytes / 48 / alive:F0} B por NPC-tick; passo fino {fine:F2} us e {fineBytes / 720 / alive:F0} B");
                if (people == 0) continue;
                var goteira = world.ActiveCities().Single(c => c.Name == "Goteira City");
                var prior = MaterializationPrior.Of(world, goteira);
                long sum = 0;
                double each = Spend(() => { foreach (var id in goteira.PoolNpcIds) sum += prior.Profile(id).AgeYears; }, out double profileBytes) / people;
                text.AppendLine($"  derivar uma pessoa: {each:F2} us e {profileBytes / people:F0} B (idade média {sum / (double)people:F0})");
            }

        File.WriteAllText((Environment.GetEnvironmentVariable("LW_CENSUS_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-street-census.txt")) + ".pool", text.ToString());
    }

    private static (WorldState World, WorldClock Clock) Load(Action<JsonObject> edit)
    {
        string scenarios = Scenarios();
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(scenarios, "periods", "campina-do-poente.json"))).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!).ToList();
        var root = JsonNode.Parse(WorldPackMerger.Apply(json, packs).Value!.Json)!.AsObject();
        edit(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static void Walk(WorldState world, WorldClock clock)
    {
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        clock.Run(world, 1, StepMs);

        var rows = new SortedDictionary<(string City, int Hour), Dictionary<string, double>>();
        var whys = new SortedDictionary<string, double>(StringComparer.Ordinal);
        var inside = world.ActiveCities().SelectMany(c => CityStreets.Placed(world, c)).SelectMany(p => BuildingFootprintGenerator.Generate(p.Building).Select(c => new CellCoord(c.Cell.X + p.Origin.X, c.Cell.Y + p.Origin.Y))).ToHashSet();
        var trips = new SortedDictionary<string, (int Trips, int Minutes)>(StringComparer.Ordinal);
        var walking = new HashSet<NpcId>();
        var watch = new Stopwatch();
        long allocated = 0;
        int samples = EveryMs / StepMs, perHour = (int)(WorldMillis.PerHour / EveryMs);
        for (int minute = 0; minute < 18 * perHour; minute++)
        {
            long before = GC.GetTotalAllocatedBytes(true);
            watch.Start();
            clock.Run(world, samples, StepMs);
            watch.Stop();
            allocated += GC.GetTotalAllocatedBytes(true) - before;
            foreach (var city in world.ActiveCities())
            {
                var key = (city.Name, world.CurrentDate.Hour);
                if (!rows.TryGetValue(key, out var row)) rows[key] = row = [];
                void Add(string what, double n = 1) => row[what] = row.GetValueOrDefault(what) + n / perHour;
                foreach (var npc in world.AliveNpcIndex.LivingIn(city.Id))
                {
                    if (npc.TravelLegTo is null) walking.Remove(npc.Id);
                    if (FairGround.OutOfSight(world, npc) && !DailyCar.OnRoad(world, npc))
                    {
                        Add("fora");
                        string why = $"{city.Name}: {(CareerWork.ErrandOf(world, npc) is { } errand ? errand.Kind : "turno")}";
                        whys[why] = whys.GetValueOrDefault(why) + 1.0 / perHour;
                    }
                    else if (npc.Interior is null) 
                    {
                        bool walks = npc.TravelLegTo is not null;
                        Add(walks ? "andando" : inside.Contains(npc.CurrentLocation) ? "outro prédio" : "parado na rua");
                        if (walks)
                        {
                            var t = trips.GetValueOrDefault(city.Name);
                            trips[city.Name] = (t.Trips + (walking.Add(npc.Id) ? 1 : 0), t.Minutes + 1);
                        }
                    }
                    else if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep) Add("dormindo");
                    else if (npc.Household is { } h && world.FindHousehold(h)?.Dwelling == npc.Interior.Building) Add("casa");
                    else Add("outro prédio");
                }
                foreach (var car in DailyCar.InCity(world, city.Id)) { Add("carros"); if (car.Trip is not null) Add("carros fora da vaga"); }
            }
        }

        var text = new StringBuilder();
        string[] cols = ["dormindo", "casa", "outro prédio", "fora", "parado na rua", "andando", "carros", "carros fora da vaga"];
        text.AppendLine($"dia da semana {world.CurrentDate}, vivos {world.AliveNpcIndex.Alive.Count}, prédios {world.Buildings.Count}, {watch.Elapsed.TotalSeconds:F1} s para 18 h em passo de {StepMs} ms, {watch.Elapsed.TotalMicroseconds / (18.0 * perHour * samples * world.AliveNpcIndex.Alive.Count):F2} us e {allocated / (18.0 * perHour * samples * world.AliveNpcIndex.Alive.Count):F0} B por NPC-tick fino");
        text.AppendLine("cidade | hora | " + string.Join(" | ", cols));
        foreach (var (key, row) in rows) text.AppendLine($"{key.City} | {key.Hour} | " + string.Join(" | ", cols.Select(c => row.GetValueOrDefault(c).ToString("F1"))));
        foreach (var (name, t) in trips) text.AppendLine($"{name}: {t.Trips} idas a pé vistas no dia, {t.Minutes} min-pessoa andando");
        text.AppendLine("pessoa-hora fora do mapa, por motivo");
        foreach (var (why, hours) in whys) text.AppendLine($"{why}: {hours:F1}");
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_CENSUS_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-street-census.txt"), text.ToString());
    }

    private static string Scenarios()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios");
    }
}
