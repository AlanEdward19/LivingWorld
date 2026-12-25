using System.Text.Json.Nodes;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>Aceite da #173 na vila padrão, 20 seeds × 100 anos (corrida compartilhada do século): mais irmãos criados em casas
/// diferentes do que antes da regra.</summary>
[Trait("Category", "Century")] // 20 seeds × 100 anos: fora do gate de lote, roda no --full diário
public class KinCenturyTests
{
    private static string Baseline()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "baselines", "siblings-apart.json");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void More_siblings_grow_up_apart_than_before_and_the_share_stays_in_the_recorded_band()
    {
        var baseline = JsonNode.Parse(File.ReadAllText(Baseline()))!;
        double before = baseline["Before"]!["Share"]!.GetValue<double>(), low = baseline["Band"]!["Low"]!.GetValue<double>(), high = baseline["Band"]!["High"]!.GetValue<double>();
        Assert.True(low > before, "a faixa precisa ficar acima da fração de antes da regra");
        var all = DefaultVillageCentury.Runs.Select(r => r.Kin!).ToList();
        Assert.InRange(all.Sum(k => k.SiblingPairsApart) / (double)all.Sum(k => k.SiblingPairs), low, high);
    }
}

/// <summary>#173: o mundo pequeno (<c>scenarios/default.json</c>, 20 pessoas) partia no primeiro ano em "cidades" de três a sete moradores, que
/// logo voltavam à mãe ou ficavam vazias.</summary>
public class KinFoundingScenarioTests
{
    private static int[] DaughtersOfTheFirstYear(ulong seed, bool rule, int? people = null)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "scenarios", "default.json")))!.AsObject();
        json["Seed"] = seed;
        if (people is { } count) json["InitialPopulation"] = count;
        if (!rule) json["Kin"] = new JsonObject { ["Enabled"] = false };
        var (world, clock) = ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Value;
        Assert.Equal(rule, world.FamilyRules.Kin is not null);
        var sizes = new Dictionary<CityId, int>();
        for (long day = 0; day < world.Calendar.HoursPerYear / world.Calendar.HoursPerDay; day++) // no dia em que nasce, antes de alguém morrer ou mudar
        {
            clock.Run(world, world.Calendar.HoursPerDay);
            foreach (var city in world.Cities)
                if (city.FoundedFromCityId is not null) sizes.TryAdd(city.Id, world.Npcs.Count(n => n.IsAlive && n.City == city.Id));
        }
        return [.. sizes.Values];
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_small_world_no_longer_splits_into_towns_of_a_few_people()
    {
        ulong[] seeds = [1, 3, 4, 5];
        int min = KinRules.Default.FoundingPeople;
        Assert.Contains(seeds, seed => DaughtersOfTheFirstYear(seed, rule: false).Any(size => size < min));
        Assert.All(seeds, seed => Assert.DoesNotContain(DaughtersOfTheFirstYear(seed, rule: true), size => size < min));
    }

    /// <summary>Com 100 pessoas é igual: hoje as casas cabem perto da rua e ninguém mora no aglomerado de fora, que é só de oficinas. Sem a regra ele vira uma
    /// "cidade" de ninguém no segundo mês. Que a vila nasce quando há famílias morando longe está em <c>KinRulesTests</c>.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Workshops_out_of_town_do_not_become_a_town_nobody_lives_in()
    {
        ulong[] seeds = [3, 8, 16, 18];
        Assert.All(seeds, seed => Assert.Contains(DaughtersOfTheFirstYear(seed, rule: false, people: 100), size => size < KinRules.Default.FoundingPeople));
        Assert.All(seeds, seed => Assert.DoesNotContain(DaughtersOfTheFirstYear(seed, rule: true, people: 100), size => size < KinRules.Default.FoundingPeople));
    }
}
