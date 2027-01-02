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
        var loaded = PresentationLoader.Load(Root("""[{"id":"x","kind":"burst","colors":["FFFFFF"],"sound":{},"camera":{}}]""", """[{"id":"f"}]""")).Value!;

        var effect = Assert.Single(loaded.Effects);
        Assert.Equal((0.5, 1.0, 1.0, 0.4, 1.0, 900), (effect.Width, effect.Scale, effect.Intensity, effect.Noise, effect.Light, effect.DurationMs));
        Assert.Equal(["ffffff"], effect.Colors);
        Assert.Equal(new EffectSound("x", "sine", 160, 0, 0.3, 0.6), effect.Sound);
        Assert.Equal(new EffectCamera(0, 0, 0), effect.Camera);
        var form = Assert.Single(loaded.Forms);
        Assert.Equal(("f", 1.0), (form.Name, form.Scale));
        Assert.Null(form.AuraId);
        Assert.Empty(form.Parts);
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Every_kind_of_the_contract_is_accepted(string kind) =>
        Assert.True(PresentationLoader.Load(Root($$"""[{"id":"x","kind":"{{kind}}","colors":["ffffff"]}]""")).IsSuccess);

    public static TheoryData<string> KindNames() =>
        ["aura", "beam", "projectile", "burst", "trail", "tether", "transform", "shield", "eyes", "ground", "sky", "portal", "breath"];

    [Theory]
    [InlineData("""{"id":"X y","kind":"aura","colors":["ffffff"]}""", "effects[0].id")]
    [InlineData("""{"id":"x","kind":"fogo","colors":["ffffff"]}""", "effects[0].kind")]
    [InlineData("""{"id":"x","kind":"aura","colors":[]}""", "effects[0].colors")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff","#ff00"]}""", "effects[0].colors[1]")]
    [InlineData("""{"id":"x","kind":"aura","colors":["ffffff"],"width":0}""", "effects[0].width: número de 0.02 a 12")]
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
    [InlineData("""{"id":"f","hair":{"lift":2}}""", "forms[0].hair.lift")]
    [InlineData("""{"id":"f","glow":9}""", "forms[0].glow: número de 0 a 4")]
    [InlineData("""{"id":"f","outfit":{"cor":"ffffff"}}""", "forms[0].outfit.cor: campo desconhecido")]
    [InlineData("""{"id":"f","parts":[{"shape":"pirâmide"}]}""", "forms[0].parts[0].shape")]
    [InlineData("""{"id":"f","parts":[{"shape":"sphere","size":[1]}]}""", "forms[0].parts[0].size: [x, y, z]")]
    [InlineData("""{"id":"f","parts":[{"shape":"sphere","anchor":"asa"}]}""", "forms[0].parts[0].anchor")]
    [InlineData("""{"id":"f","parts":[{"shape":"sphere","mirror":"sim"}]}""", "forms[0].parts[0].mirror")]
    [InlineData("""{"id":"f","parts":[{"shape":"sphere","mesh":"x.glb"}]}""", "forms[0].parts[0].mesh: campo desconhecido")]
    public void A_broken_form_is_refused_with_the_path(string forms, string expected) =>
        Assert.Contains($"Presentation.{expected}", PresentationLoader.Load(Root("""[{"id":"feixe","kind":"beam","colors":["ffffff"]}]""", $"[{forms}]")).Error);

    [Fact]
    public void A_form_takes_the_short_and_the_full_writing()
    {
        // a escrita do interpretador do cliente (#692): "#" na cor, cabelo e brilho por objeto ou só pela cor, peças com giro e espelho
        var forms = PresentationLoader.Load(Root("""[{"id":"brasa","kind":"aura","colors":["#ffc83d"]}]""", """
            [{"id":"cheia","name":"Forma solar","scale":1.08,"tint":"#FFE2B0","hair":{"color":"#ffd54a","style":"spikes","lift":0.8,"glow":0.9},"eyes":"#35e0c8",
              "glow":{"color":"#ffb52e","strength":0.35},"outfit":{"color":"#d8571c"},"auraId":"brasa",
              "parts":[{"shape":"blade","anchor":"head","at":[0.09,0.15,0.02],"rot":[-12,0,-28],"size":[0.05,0.24,0.05],"color":"#e8dcc8","mirror":true}]},
             {"id":"curta","hair":"2a1430","glow":2,"outfit":"2a2438"}]
            """)).Value!.Forms;

        Assert.Equal("ffe2b0", forms[0].Tint);
        Assert.Equal(new FormHair("ffd54a", "spikes", 0.8, 0.9), forms[0].Hair);
        Assert.Equal(new FormGlow("ffb52e", 0.35), forms[0].Glow);
        var blade = Assert.Single(forms[0].Parts);
        Assert.Equal(("blade", "head", true), (blade.Shape, blade.Anchor, blade.Mirror));
        Assert.Equal([-12, 0, -28], blade.Rot);
        Assert.Equal((new FormHair("2a1430", null, 0, 0), new FormGlow(null, 2), new FormOutfit("2a2438", 0)), (forms[1].Hair, forms[1].Glow, forms[1].Outfit));
    }

    [Fact]
    public void An_invalid_block_stops_the_scenario()
    {
        var scenario = PackFixtures.Edit(PackFixtures.Village, r => r["Presentation"] = JsonNode.Parse("""{"effects":[{"id":"x"}]}"""));

        var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(scenario);

        Assert.Contains("Presentation.effects[0].kind", loaded.Error);
    }

    private static JsonObject Runs(string runs) => JsonNode.Parse($$"""{"Presentation":{"runs":[{{runs}}]} }""")!.AsObject();

    [Fact]
    public void A_run_look_is_read_with_defaults_and_its_own_steps()
    {
        var looks = PresentationLoader.Load(Runs("""{"id":"a","form":"arc","colors":["#FFB03A"]},{"id":"b","form":"veil","colors":["5fe6cf","2a6fd6"],"steps":[7,11,17,343]}""")).Value!.Runs!;

        Assert.Equal(("a", "arc", "ffb03a"), (looks[0].Id, looks[0].Form, looks[0].Colors[0]));
        Assert.Equal(PresentationLoader.RunSteps, looks[0].Steps);
        Assert.Equal([7, 11, 17, 343], looks[1].Steps);
    }

    [Theory]
    [InlineData("""{"id":"a","form":"nuvem","colors":["ffffff"]}""", "runs[0].form")]
    [InlineData("""{"id":"a","form":"arc","colors":[]}""", "runs[0].colors")]
    [InlineData("""{"id":"a","form":"arc","colors":["ffffff"],"width":9}""", "runs[0].width")]
    [InlineData("""{"id":"a","form":"arc","colors":["ffffff"],"steps":[9,8,22,343]}""", "runs[0].steps")]
    [InlineData("""{"id":"a","form":"arc","colors":["ffffff"],"brilho":1}""", "runs[0].brilho")]
    [InlineData("""{"id":"a","form":"arc","colors":["ffffff"]},{"id":"a","form":"veil","colors":["ffffff"]}""", "runs")]
    public void An_invalid_run_look_is_refused_and_says_where(string runs, string expected) =>
        Assert.Contains($"Presentation.{expected}", PresentationLoader.Load(Runs(runs)).Error);

    [Fact]
    public void A_presentation_without_run_looks_is_saved_as_before() =>
        Assert.DoesNotContain("Runs", System.Text.Json.JsonSerializer.Serialize(PresentationLoader.Load(Root("""[{"id":"x","kind":"aura","colors":["ffffff"]}]""")).Value));

    /// <summary>#1370: uma criatura do criador passa inteira, e o erro diz o campo.</summary>
    [Theory]
    [InlineData("", null)]
    [InlineData("\"skin\": \"nada\", ", "creature.skin")]
    [InlineData("\"bones\": [{\"id\": \"rabo\", \"on\": \"asa\"}], ", "creature.bones[0].on")]
    [InlineData("\"parts\": [{\"on\": \"head\", \"shape\": \"eye\", \"color\": 4}], ", "creature.parts[0].color")]
    [InlineData("\"joints\": {}, ", "creature.joints")]
    [InlineData("\"joints\": {\"hip\": [0, 0.5, 0], \"head\": null}, ", "creature.joints.head")]
    [InlineData("\"bones\": [{\"id\": \"garra\", \"on\": \"hand\"}], ", "creature.bones[0].mirror", true)]
    [InlineData("\"bones\": [{\"id\": \"garra\", \"on\": \"hand\", \"mirror\": true}], ", null, true)]
    public void A_creature_is_read_whole_or_refused_by_field(string more, string? wrong, bool hands = false)
    {
        string joints = more.Contains("joints", StringComparison.Ordinal) ? "" : "\"joints\": {\"hip\": [0, 0.5, 0], \"head\": [0, 0.9, 0]" + (hands ? ", \"hand\": [0.4, 0.5, 0]" : "") + "}, ";
        var root = System.Text.Json.Nodes.JsonNode.Parse("{\"Presentation\": {\"forms\": [{\"id\": \"bicho\", \"creature\": {" + more + joints
            + "\"colors\": [\"33aa55\"], \"flesh\": [{\"on\": \"head\", \"from\": [0, 0.9, 0], \"r\": [0.2]}]}}]}}")!.AsObject();
        var read = PresentationLoader.Load(root);
        Assert.Equal(wrong is null, read.IsSuccess);
        if (wrong is null) Assert.Equal("33aa55", read.Value!.Form("bicho")!.Creature!.Colors[0].Color);
        else Assert.Contains(wrong, read.Error, StringComparison.Ordinal);
    }
}
