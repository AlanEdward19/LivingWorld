using System.Text.Json.Nodes;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>#1440: o criador de poderes só oferece o que o motor executa, e a conta do que o poder faz e custa sai das regras do jogo.</summary>
public class PowerMaker1440Tests
{
    private const double Reach = 1.5;
    private static readonly PowerMaker Maker = PowerMaker.Embedded;

    public static TheoryData<string> Cards => [.. Maker.Cards.Select(c => c.Id)];

    private static JsonObject Power(MakerCard card, IReadOnlyDictionary<string, double>? values = null, string? matter = null, string name = "Teste")
    {
        var block = new JsonObject
        {
            ["Id"] = name,
            ["Source"] = Maker.Sources[0],
            ["Mode"] = card.Mode,
            ["Reliability"] = "Guaranteed",
            ["Effects"] = new JsonArray([.. Maker.Tokens(card, values, matter, "rastro-teste").Select(t => (JsonNode)t)]),
        };
        foreach (var (key, value) in card.With ?? []) block[key] = value?.DeepClone();
        if (card.Cast is null) return block;
        var cast = (JsonObject)card.Cast.DeepClone();
        foreach (var control in card.Controls.Where(c => c.Field.Length > 0))
            cast[control.Field] = (int)Math.Round((values?.GetValueOrDefault(control.Id, control.Start) ?? control.Start) * control.Scale);
        block["Cast"] = cast;
        return block;
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void Every_card_makes_a_power_the_engine_accepts_at_both_ends_of_every_slider(string id)
    {
        var card = Maker.Cards.Single(c => c.Id == id);
        var ends = new[] { card.Controls.ToDictionary(c => c.Id, c => c.Min), card.Controls.ToDictionary(c => c.Id, c => c.Start), card.Controls.ToDictionary(c => c.Id, c => c.Max) };
        foreach (var values in ends)
            foreach (string? matter in card.Matter is null ? [null] : Maker.Matters.Select(m => (string?)m.Id))
            {
                var verdict = Maker.Weigh(Power(card, values, matter), Reach);

                Assert.Null(verdict.Error);
                var part = Assert.Single(verdict.Parts);
                Assert.Equal(id, part.Card);
                Assert.Equal(card.Controls.Count, part.Values.Count);
                Assert.All(card.Controls, c => Assert.Equal(values[c.Id], part.Values[c.Id], 3));
                Assert.All(part.Says.Values, text => Assert.NotEqual("", text));
                Assert.DoesNotContain(verdict.Does, text => text.Contains(':') || text.Contains("combat.") || text.Contains("movement."));
            }
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void Every_look_of_a_card_can_be_drawn(string id)
    {
        foreach (var shape in Maker.Cards.Single(c => c.Id == id).Shapes ?? [])
            if (shape.Run is { } run) Assert.Contains(run, PresentationLoader.RunForms);
            else Assert.Contains(shape.Kind, PresentationLoader.Kinds);
        Assert.All(Maker.Cards.Single(c => c.Id == id).From ?? [], from => Assert.Contains(from, PresentationLoader.Sockets));
        Assert.All(Maker.Matters, m => Assert.Equal(3, m.Colors!.Count));
    }

    [Fact]
    public void Every_price_weakness_risk_and_inheritance_is_accepted()
    {
        var card = Maker.Cards[0];
        foreach (var pay in Maker.Pays.Where(p => p.Token.Length > 0))
            Accepts(b => { b["Costs"] = new JsonArray($"{pay.Token}:5"); if (pay.Id == "energia") b["Energy"] = Maker.Energy.DeepClone(); });
        foreach (var weak in Maker.Weaknesses) Accepts(b => b["IntrinsicVulnerabilities"] = new JsonArray($"{weak.Id}:{Maker.WeakFactor}"));
        foreach (var risk in Maker.Risks)
            Accepts(b => { b["Reliability"] = risk.Reliability; if (risk.Failures!.Count > 0) b["FailureModes"] = new JsonArray([.. risk.Failures.Select(f => (JsonNode)f)]); });
        foreach (var heir in Maker.Heirs.Where(h => h.Genetics is not null)) Accepts(b => b["Genetics"] = heir.Genetics!.DeepClone());

        void Accepts(Action<JsonObject> change)
        {
            var block = Power(card);
            change(block);
            Assert.Null(Maker.Weigh(block, Reach).Error);
        }
    }

    [Fact]
    public void The_price_follows_the_strength_and_the_words_follow_the_rules()
    {
        var card = Maker.Cards.Single(c => c.Id == "atirar");
        var weak = Maker.Weigh(Power(card, new Dictionary<string, double> { ["forca"] = 5 }), Reach);
        var strong = Maker.Weigh(Power(card, new Dictionary<string, double> { ["forca"] = 50 }), Reach);

        Assert.True(strong.Price["energia"] > weak.Price["energia"] * 5);
        Assert.Equal("mata uma pessoa comum em 2 acertos e derruba uma casa pequena em 2", strong.Parts[0].Says["forca"]);
        Assert.Equal(26, strong.Mps);
        Assert.Equal(30, strong.RangeM);
    }

    [Fact]
    public void How_many_times_it_can_be_used_comes_from_the_scarcest_cost()
    {
        var block = Power(Maker.Cards[0]);
        block["Costs"] = new JsonArray("energy.spend:10", "carrier.health:30");
        block["Energy"] = Maker.Energy.DeepClone();
        Assert.Equal(3, Maker.Weigh(block, Reach).Uses);
        block.Remove("Costs");
        Assert.Null(Maker.Weigh(block, Reach).Uses);
    }

    [Fact]
    public void A_refusal_names_the_field_that_caused_it()
    {
        var block = Power(Maker.Cards[0]);
        block["Effects"] = new JsonArray("combat.projectile:frio:20:0:5");
        Assert.Equal("Effects", Maker.Weigh(block, Reach).ErrorAt);
    }

    private const string Shatter = """{"Matters":[{"Id":"vidro","Name":"Vidro","Of":"de vidro","Type":"corte","Colors":["cfe8ff","8fb7d9","ffffff"],"Noise":0.1,"Light":1.5,"Intensity":1.6,"Sound":{"baseHz":900}}],"Cards":[{"Id":"estilhacar","Name":"Estilhaçar","Description":"Lança cacos que cortam.","Icon":"projectile","Effects":["combat.projectile:{materia}:31:{alcance}:9"],"Mode":"Active","Matter":"vidro","Call":"Caco","Price":4,"Cast":{"DurationMs":500},"Camera":{"shake":0.1},"Shapes":[{"Id":"caco","Name":"Caco","Kind":"projectile","Width":0.2,"Scale":1.2}],"Controls":[{"Id":"alcance","Name":"Alcance","Min":2,"Max":20,"Step":1,"Start":8,"Unit":"m","Measure":"distancia"}]}],"Sources":["um espelho partido"]}""";

    /// <summary>Um pacote soma cartão e matéria, e o criador os usa como os do jogo.</summary>
    [Fact]
    public void A_pack_adds_cards_and_matters_that_work_like_the_shipped_ones()
    {
        var added = PowerMakerPack.Add(Maker, JsonNode.Parse(Shatter)).Value.Maker;
        var tokens = added.Tokens(added.Cards.Single(c => c.Id == "estilhacar"));
        Assert.Equal(["combat.projectile:corte:31:8:9"], tokens);
        var block = Power(Maker.Cards[0]);
        block["Effects"] = new JsonArray([.. tokens.Select(t => (JsonNode)t)]);
        Assert.Null(added.Weigh(block, Reach).Error);
        Assert.Single(added.Weigh(block, Reach).Parts);
        Assert.Contains("um espelho partido", added.Sources);
        Assert.Equal((Maker.Cards.Count + 1, Maker.Matters.Count + 1), (added.Cards.Count, added.Matters.Count));
    }

    /// <summary>O que o motor não executa é recusado, com o lugar do defeito.</summary>
    [Theory]
    [InlineData("combat.projectile:", "combat.nada:", "Cards/estilhacar")]
    [InlineData("{alcance}", "{altura}", "Controls/alcance")]
    [InlineData("\"Matter\":\"vidro\"", "\"Matter\":\"ar\"", "'ar'")]
    [InlineData("\"estilhacar\"", "\"atirar\"", "'atirar'")]
    [InlineData("\"Price\"", "\"Preco\"", "Preco")]
    [InlineData("\"Min\":2", "\"Min\":9", "Controls/alcance")]
    [InlineData("\"Kind\":\"projectile\"", "\"Kind\":\"nada\"", "Shapes/caco")]
    public void A_card_the_engine_would_not_run_stays_out(string from, string to, string expected)
    {
        var read = PowerMakerPack.Add(Maker, JsonNode.Parse(Shatter.Replace(from, to)));
        Assert.False(read.IsSuccess);
        Assert.StartsWith("PowerMaker: ", read.Error);
        Assert.Contains(expected, read.Error);
    }

    private static JsonObject Looking(string name, string id, string color, string extra = "") => (JsonObject)JsonNode.Parse(
        "{\"Id\":\"" + name + "\",\"Source\":\"x\",\"Mode\":\"Active\",\"Reliability\":\"Guaranteed\",\"Effects\":[\"combat.projectile:frio:20:30:5\"],\"Cast\":{\"EffectId\":\"" + id
        + "\"},\"Look\":{\"effects\":[{\"id\":\"" + id + "\",\"kind\":\"projectile\",\"colors\":[\"" + color + "\"]" + extra + "}]}}")!;

    [Fact]
    public void A_power_carries_its_own_look_to_the_world()
    {
        var scenario = new JsonObject
        {
            ["Presentation"] = JsonNode.Parse("""{"effects":[{"id":"do-mundo","kind":"aura","colors":["ffffff"]}]}"""),
            ["Extraordinary"] = new JsonObject
            {
                ["Enabled"] = true,
                ["Descriptors"] = new JsonArray(Looking("A", "gelo-um", "9fe3ff", ",\"socket\":\"eyes\""), Looking("B", "gelo-um", "000000"), Looking("C", "do-mundo", "000000")),
            },
        };
        Assert.True(ExtraordinaryScenarioLoader.Load(scenario.ToJsonString()).IsSuccess);

        var looks = PresentationLoader.Load(scenario).Value!;

        Assert.Equal(["do-mundo", "gelo-um"], looks.Effects.Select(e => e.Id)); // o do mundo vence, depois o do primeiro poder
        Assert.Equal("aura", looks.Effect("do-mundo")!.Kind);
        Assert.Equal(["9fe3ff"], looks.Effect("gelo-um")!.Colors);
        Assert.Equal("eyes", looks.Effect("gelo-um")!.Socket);
        Assert.Equal("gelo-um", PresentationLoader.Load(PowerParcel.Of(Looking("A", "gelo-um", "9fe3ff"))).Value!.Effects[0].Id); // e vai junto a outro mundo
    }

    [Theory]
    [InlineData("""{"effects":[{"id":"a","kind":"nada","colors":["ffffff"]}]}""", "Extraordinary.Descriptors[0].Look.effects[0].kind")]
    [InlineData("""{"effects":[{"id":"a","kind":"aura","colors":["ffffff"],"socket":"pé"}]}""", "Look.effects[0].socket")]
    [InlineData("""{"formas":[]}""", "Look.formas")]
    [InlineData("3", "Look: precisa ser um objeto")]
    public void A_broken_look_is_refused_with_the_path(string look, string expected)
    {
        var block = Looking("A", "a", "ffffff");
        block["Look"] = JsonNode.Parse(look);
        Assert.Contains(expected, PresentationLoader.Load(PowerParcel.Of(block)).Error);
    }
}
