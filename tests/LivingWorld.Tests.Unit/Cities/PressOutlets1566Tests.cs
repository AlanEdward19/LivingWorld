using System.Text.Json.Nodes;
using LivingWorld.Domain.Press;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1566: todo jornal de um mundo publicado tem onde sair: a cidade existe, e a redação por ofício tem gente contratável. Um nome trocado o deixaria calado, sem erro.</summary>
public sealed class PressOutlets1566Tests
{
    private static readonly string Scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");

    public static TheoryData<string, int> Worlds => new() { { "campina-do-poente", 3 }, { "noite-do-berco", 2 }, { "vale-da-serra", 1 }, { "ladeira-das-andorinhas", 1 } };

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_paper_of_a_world_has_a_city_and_someone_to_write_it(string id, int papers)
    {
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(Scenarios, "periods", id + ".json"))).Value;
        var packs = ids.Select(p => WorldPack.Parse(File.ReadAllText(Path.Combine(Scenarios, "packs", p, "pack.json"))).Value!).ToList();
        if (packs.Count > 0) json = WorldPackMerger.Apply(json, packs).Value!.Json;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        Assert.Equal(papers, world.PressRules!.Outlets.Count);
        foreach (PressOutlet outlet in world.PressRules.Outlets)
        {
            if (outlet.City is { } city) Assert.Contains(world.Cities, c => c.Name == city);
            if (outlet.Career is { } career) Assert.NotNull(world.ObjectCatalog!.Careers!.Find(career));
            if (outlet.Channels.Contains(PressOutlet.Phone)) Assert.NotNull(world.ObjectCatalog!.Phone);
        }
    }
}
