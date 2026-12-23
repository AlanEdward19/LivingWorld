using System.Text.Json.Nodes;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106: <c>Presentation.effects</c> e <c>forms</c> no cenário comum, sem pacote.</summary>
public class PresentationLoaderTests
{
    private static JsonObject Root(string effects = "[]", string forms = "[]") =>
        JsonNode.Parse($$"""{"Presentation":{"Name":"Menu","effects":{{effects}},"forms":{{forms}} } }""")!.AsObject();

    [Fact]
    public void A_scenario_without_a_pack_declares_effects_and_forms()
    {
        var scenario = PackFixtures.Edit(PackFixtures.Sandbox, r =>
            r["Presentation"]!["effects"] = JsonNode.Parse("""[{"id":"raio","kind":"beam","colors":["a0c4ff"]}]""")); // junto do nome e do texto do menu

        var world = PackFixtures.World(scenario).World;

        Assert.Equal("beam", world.Presentation!.Effect("raio")!.Kind);
        Assert.Null(world.Packs);
        Assert.Null(PackFixtures.World(PackFixtures.Sandbox).World.Presentation);
    }

    [Fact]
    public void What_is_not_written_gets_a_default()
    {
        var loaded = PresentationLoader.Load(Root("""[{"id":"x","kind":"burst","colors":["FFFFFF"],"sound":{"id":"s"},"camera":{}}]""", """[{"id":"f"}]""")).Value!;

        var effect = Assert.Single(loaded.Effects);
        Assert.Equal((1.0, 1.0, 1.0, 0.0, 0.0, 0), (effect.Width, effect.Scale, effect.Intensity, effect.Noise, effect.Light, effect.DurationMs));
        Assert.Equal(["ffffff"], effect.Colors);
        Assert.Equal(new EffectSound("s", "sine", 220, 0, 0, 0.5), effect.Sound);
        Assert.Equal(new EffectCamera(0, 0, 0), effect.Camera);
        var form = Assert.Single(loaded.Forms);
        Assert.Equal(1.0, form.Scale);
        Assert.Null(form.AuraId);
        Assert.Empty(form.Parts);
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Every_kind_of_the_contract_is_accepted(string kind) =>
        Assert.True(PresentationLoader.Load(Root($$"""[{"id":"x","kind":"{{kind}}","colors":["ffffff"]}]""")).IsSuccess);

    public static TheoryData<string> KindNames() =>
        ["aura", "beam", "projectile", "burst", "trail", "tether", "transform", "shield", "eyes", "ground", "sky", "portal"];

    [Theory]
    [InlineData("""{"id":"X y","kind":"aura","colors":["ffffff"]}""", "effects[0].id")]
    [InlineData("""{"id":"x","kind":"fogo","colors":["ffffff"]}""", "effects[0].kind")]
    [InlineData("""{"id":"x","kind":"aura","colors":[]}""", "effects[0].colors")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff","#ff0000"]}""", "effects[0].colors[1]")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"width":0}""", "effects[0].width: número de 0.01 a 200")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"noise":1.5}""", "effects[0].noise")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"durationMs":1.5}""", "effects[0].durationMs")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"brilho":1}""", "effects[0].brilho: campo desconhecido")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"sound":"bum"}""", "effects[0].sound: precisa ser um objeto")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"sound":{"id":"s","wave":"mp3"}}""", "effects[0].sound.wave")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"sound":{"id":"s","baseHz":5}}""", "effects[0].sound.baseHz")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"camera":{"shake":2}}""", "effects[0].camera.shake")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"]},{"id":"x","kind":"aura","colors":["ffffff"]}""", "effects[1].id: 'x' duplicado")]
    [InlineData("3", "effects[0]: precisa ser um objeto")]
    public void A_broken_effect_is_refused_with_the_path(string effects, string expected) =>
        Assert.Contains($"Presentation.{expected}", PresentationLoader.Load(Root($"[{effects}]")).Error);

    [Theory]
    [InlineData("""{"id":"f","auraId":"nada"}""", "forms[0].auraId: 'nada' não é um efeito de tipo aura")]
    [InlineData("""{"id":"f","auraId":"feixe"}""", "forms[0].auraId: 'feixe' não é um efeito de tipo aura")]
    [InlineData("""{"id":"f","scale":0}""", "forms[0].scale")]
    [InlineData("""{"id":"f","tint":"azul"}""", "forms[0].tint")]
    [InlineData("""{"id":"f","outfit":{"style":99}}""", "forms[0].outfit.style")]
    [InlineData("""{"id":"f","parts":[{"shape":"cone","size":[1],"color":"ffffff"}]}""", "forms[0].parts[0].shape")]
    [InlineData("""{"id":"f","parts":[{"shape":"sphere","size":[1],"color":"ffffff","anchor":"asa"}]}""", "forms[0].parts[0].anchor")]
    [InlineData("""{"id":"f","parts":[{"shape":"sphere","size":[1],"color":"ffffff","mesh":"x.glb"}]}""", "forms[0].parts[0].mesh: campo desconhecido")]
    public void A_broken_form_is_refused_with_the_path(string forms, string expected) =>
        Assert.Contains($"Presentation.{expected}", PresentationLoader.Load(Root("""[{"id":"feixe","kind":"beam","colors":["ffffff"]}]""", $"[{forms}]")).Error);

    [Fact]
    public void An_invalid_block_stops_the_scenario()
    {
        var scenario = PackFixtures.Edit(PackFixtures.Village, r => r["Presentation"] = JsonNode.Parse("""{"effects":[{"id":"x"}]}"""));

        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(scenario);

        Assert.Contains("Presentation.effects[0].kind", loaded.Error);
    }
}
