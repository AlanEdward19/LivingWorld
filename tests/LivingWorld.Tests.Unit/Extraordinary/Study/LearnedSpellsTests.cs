using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Extraordinary.Culture;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: o feitiço se aprende; saber muitos não muda o corpo de quem sabe.</summary>
public class LearnedSpellsTests
{
    [Fact]
    public void Knowing_many_spells_costs_no_extra_food_water_or_children()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "scenarios"))) root = root.Parent;
        var pack = JsonNode.Parse(File.ReadAllText(Path.Combine(root!.FullName, "scenarios", "packs", "varinha-e-vassoura", "pack.json")))!;
        var block = pack["blocks"]!["Extraordinary"]!.AsObject();
        var spells = block["Descriptors"]!.AsArray();
        var rules = PowerInheritanceRules.Resolve(PowerGeneticsLoader.Load(block, spells).Value);
        var learned = spells.Where(d => d!["Genetics"] is null).Select(d => rules.For(d!["Id"]!.GetValue<string>())).ToList();
        Assert.True(learned.Count > 10);
        Assert.All(learned, g => Assert.Equal((1.0, 1.0, 1.0, 1.0), (g.HungerMultiplier, g.ThirstMultiplier, g.FertilityMultiplier, g.HazardMultiplier)));
    }
}
