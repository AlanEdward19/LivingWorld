using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1426: <c>CareerStart</c> acha a pessoa pelo nome e o empregador pelo índice em <c>Workplaces</c>. Um menino com o nome do pai de outra casa ficava com o emprego dele, e um local
/// inserido no meio da lista punha a enfermeira no restaurante. Aqui se confere quem o carregador escolhe de fato, em todo mundo publicado.</summary>
public sealed class CareerStart1426Tests
{
    private static readonly string Scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");

    public static TheoryData<string> Worlds => [.. Directory.GetFiles(Path.Combine(Scenarios, "periods"), "*.json").Where(f => Read(f)["CareerStart"] is JsonArray).Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal)];

    private static JsonNode Read(string file) => JsonNode.Parse(File.ReadAllText(file))!;

    private static JsonNode Period(string id) => Read(Path.Combine(Scenarios, "periods", id + ".json"));

    private static List<string> Wrong(JsonNode period)
    {
        var (json, ids) = PeriodPacks.Split(period.ToJsonString()).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(Scenarios, "packs", id, "pack.json"))).Value!).ToList();
        if (packs.Count > 0) json = WorldPackMerger.Apply(json, packs).Value!.Json;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var catalog = world.ObjectCatalog!.Careers!;
        var wrong = new List<string>();
        foreach (var entry in period["CareerStart"]!.AsArray())
        {
            string member = (string)entry!["Member"]!, career = (string)entry["Career"]!;
            int level = (int?)entry["Level"] ?? 0;
            var def = catalog.Find(career)!;
            var place = world.Workplaces.Skip((int)entry["Employer"]!).First();
            bool Fits(Npc n) => CareerWork.WorkingAge(world, catalog, n) && n.Household is { } home && world.FindHousehold(home)!.City == place.City && (def.SkillId is { } skill ? n.Skills.Get(new SkillType(skill)) : 0) >= def.Levels[level].MinSkill;
            var named = world.Npcs.Where(n => n.Name == member).ToList();
            var hired = named[0]; // o carregador fica com o primeiro do nome
            string who = $"{member}, {career}, empregador {entry["Employer"]}";
            if (world.Careers!.JobOf(hired.Id.Value) is not { } job || job.Career != career || job.Employer != place.Id.Value) wrong.Add($"{who}: não começou nesse emprego");
            if (place.LocationType.Id != def.EmployerType) wrong.Add($"{who}: o local é do tipo {place.LocationType.Id}, e o cargo pede {def.EmployerType}");
            if (!Fits(hired)) wrong.Add($"{who}: {hired.AgeYears(world.CurrentDate)} anos; falta idade de trabalho, casa na cidade do emprego ou habilidade");
            if (named.Count(Fits) > 1) wrong.Add($"{who}: {named.Count(Fits)} pessoas com esse nome servem para o cargo");
        }

        return wrong;
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Who_starts_employed_is_the_one_the_world_meant(string period) => Assert.Empty(Wrong(Period(period)));

    /// <summary>Os casos quebrados de propósito: o menino com o nome do adulto, o homônimo que também serviria, o índice de outro cargo e a troca entre os dois quartéis, que são do mesmo tipo.</summary>
    [Fact]
    public void A_wrong_name_or_a_shifted_index_is_caught()
    {
        const string world = "campina-do-poente";
        JsonNode Person(JsonNode period, string name, int age) =>
            period["AuthoredHouseholds"]!.AsArray().SelectMany(h => h!["Members"]!.AsArray()).Single(m => (string)m!["Name"]! == name && (int)m["AgeYears"]! == age)!;
        JsonNode Start(JsonNode period, string name) => period["CareerStart"]!.AsArray().Single(s => (string)s!["Member"]! == name)!;

        var boy = Period(world);
        Person(boy, "Caíque", 12)["Name"] = "Lauro";
        Assert.Contains(Wrong(boy), w => w.StartsWith("Lauro, corporacao", StringComparison.Ordinal) && w.Contains("12 anos", StringComparison.Ordinal));

        var twin = Period(world);
        Person(twin, "Nilce", 45)["Name"] = "Leandro";
        Assert.Contains(Wrong(twin), w => w.StartsWith("Leandro, beleza", StringComparison.Ordinal) && w.Contains("2 pessoas", StringComparison.Ordinal));

        var shifted = Period(world);
        var (cook, clerk) = (Start(shifted, "Norma"), Start(shifted, "Osmar"));
        (cook["Employer"], clerk["Employer"]) = ((int)clerk["Employer"]!, (int)cook["Employer"]!);
        Assert.Contains(Wrong(shifted), w => w.StartsWith("Norma, cozinha", StringComparison.Ordinal) && w.Contains("o local é do tipo", StringComparison.Ordinal));

        var stations = Period(world);
        var (here, there) = (Start(stations, "Alcides"), Start(stations, "Heitor")); // o bombeiro de Miudópolis e o de Megalópolis
        (here["Employer"], there["Employer"]) = ((int)there["Employer"]!, (int)here["Employer"]!);
        var wrong = Wrong(stations);
        Assert.Contains(wrong, w => w.StartsWith("Alcides, ", StringComparison.Ordinal) && w.Contains("casa na cidade", StringComparison.Ordinal));
        Assert.Contains(wrong, w => w.StartsWith("Heitor, ", StringComparison.Ordinal) && w.Contains("casa na cidade", StringComparison.Ordinal));
    }
}
