using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96: ofício e habilidade próprios declarados no cenário: o motor os usa, e o que está errado é recusado com o campo.</summary>
public class AuthoredTradesTests
{
    private static JsonObject Scenario() => JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "test-living-village.json")))!.AsObject();

    private static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir!, "LivingWorld.sln"))) dir = Directory.GetParent(dir!)!.FullName;
        return dir!;
    }

    /// <summary>O cenário com um oleiro (ofício 9) que trabalha na forja e pratica a olaria (habilidade 21).</summary>
    internal static JsonObject WithPotter(Action<JsonObject, JsonObject>? edit = null)
    {
        var json = Scenario();
        json["ProfessionIds"]!.AsArray().Add(9);
        json["LocationTypeByProfession"]!["9"] = 2;
        json["WageByProfession"]!["9"] = 100;
        var trade = new JsonObject { ["ProfessionId"] = 9, ["Weight"] = 1.0, ["Name"] = "Oleiro", ["SkillId"] = 21, ["Profile"] = new JsonObject { ["Openness"] = 1.5, ["Muscle"] = -1 } };
        var skill = new JsonObject { ["SkillId"] = 21, ["Weight"] = 1.0, ["Name"] = "Olaria", ["Physical"] = false, ["LearnRate"] = 2 };
        edit?.Invoke(trade, skill);
        json["Dynamics"] = new JsonObject { ["ProfessionBiases"] = new JsonArray(trade), ["SkillBiases"] = new JsonArray(skill) };
        return json;
    }

    private static string? Error(JsonObject json) => ScenarioLoaderV2.LoadWorld(json.ToJsonString()) is { IsSuccess: false } r ? r.Error : null;

    [Fact]
    public void A_declared_trade_practises_its_own_skill()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(WithPotter().ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var rules = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
        var pottery = new SkillType(21);
        Assert.Equal(pottery, rules.SkillByProfession[9]);
        Assert.Equal((2.0, 1.0), (rules.LearnRateOf(pottery), rules.LearnRateOf(new SkillType(0))));
        Assert.Equal((false, true, true), (rules.IsPhysical(pottery), rules.IsPhysical(new SkillType(0)), rules.IsPhysical(new SkillType(7))));
        Assert.Contains(pottery, rules.WorkSkills());
        Assert.Equal((1.5, -1.0), (rules.Vocation.Profiles[9].TraitWeights[4], rules.Vocation.Profiles[9].MuscleWeight));

        var potter = world.Npcs.First(n => n.IsAlive);
        potter.SwitchProfession(new ProfessionType(9));
        double plain = LivingWorld.Simulation.Population.Skills.SkillPracticeSystem.PracticeGain(world, rules with { LearnRateBySkill = null }, potter, pottery);
        double own = LivingWorld.Simulation.Population.Skills.SkillPracticeSystem.PracticeGain(world, rules, potter, pottery);
        Assert.Equal(plain * 2, own, 12);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world))));
    }

    /// <summary>Um mundo sem os blocos não grava nenhum campo novo: o que foi salvo antes deles abre e reconstrói o hash.</summary>
    [Fact]
    public void A_world_without_the_blocks_saves_none_of_the_new_fields()
    {
        var world = ScenarioLoaderV2.LoadWorld(Scenario().ToJsonString()).Value.World;
        string saved = WorldSnapshot.Serialize(world);
        Assert.All(new[] { "Trades", "EmergentTradeRules", "TradeBook", "Denominations", "NameLabels", "LearnRateBySkill", "PartsBySkill", "EmergentNameRules", "NoveltyRules", "LineageRules", "LineageBook", "LineageGenome", "Lineage" },
            field => Assert.DoesNotContain($"\"{field}\"", saved, StringComparison.Ordinal));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
    }

    [Fact]
    public void Names_and_weights_alone_leave_the_world_as_it_was()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario().ToJsonString());
        Assert.Null(loaded.Value.World.Trades);
        Assert.Null(loaded.Value.World.EmergentTradeRules);
        var named = Scenario();
        named["Dynamics"]!["SkillBiases"] = new JsonArray(new JsonObject { ["SkillId"] = 0, ["Weight"] = 1.0, ["Name"] = "Agricultura" });
        Assert.Equal(WorldSnapshot.CanonicalHash(loaded.Value.World), WorldSnapshot.CanonicalHash(ScenarioLoaderV2.LoadWorld(named.ToJsonString()).Value.World));
    }

    [Fact]
    public void What_is_wrong_is_refused_naming_the_field()
    {
        Assert.Contains("Dynamics.ProfessionBiases[].SkillId: habilidade 22", Error(WithPotter((t, _) => t["SkillId"] = 22)));
        Assert.Contains("Dynamics.ProfessionBiases[].SkillId", Error(WithPotter((t, _) => t["SkillId"] = "olaria")));
        Assert.Contains("Dynamics.ProfessionBiases[].Profile.Bravura", Error(WithPotter((t, _) => t["Profile"] = new JsonObject { ["Bravura"] = 1 })));
        Assert.Contains("Dynamics.ProfessionBiases[].Profile.Muscle", Error(WithPotter((t, _) => t["Profile"] = new JsonObject { ["Muscle"] = 9 })));
        Assert.Contains("Dynamics.SkillBiases[].LearnRate", Error(WithPotter((_, s) => s["LearnRate"] = 9)));
        Assert.Contains("Dynamics.SkillBiases[].Physical", Error(WithPotter((_, s) => s["Physical"] = "sim")));
    }

    [Theory]
    [InlineData("{\"MinMonths\": 0}", "EmergentTrades.MinMonths: de 1 a 600")]
    [InlineData("{\"MinPessoas\": 3}", "EmergentTrades.MinPessoas: campo desconhecido")]
    [InlineData("{\"MinMonths\": \"seis\"}", "EmergentTrades.MinMonths: campo desconhecido ou de tipo errado")]
    [InlineData("true", "EmergentTrades: campo desconhecido ou de tipo errado")]
    public void The_block_is_validated_at_the_edge(string block, string expected)
    {
        var json = Scenario();
        json["EmergentTrades"] = JsonNode.Parse(block);
        Assert.StartsWith(expected, Error(json));
    }

    [Fact]
    public void The_block_turns_the_birth_of_trades_on_and_off()
    {
        var json = Scenario();
        json["EmergentTrades"] = new JsonObject { ["MinMonths"] = 12 };
        Assert.Equal(12, ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Value.World.EmergentTradeRules!.MinMonths);
        json["EmergentTrades"] = new JsonObject { ["Enabled"] = false };
        Assert.Null(ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Value.World.EmergentTradeRules);
    }
}
