using System.Text.Json.Nodes;
using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Packs.Presentation;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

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
    [InlineData("31:{alcance}", "{alcance}{alcance}:9", "um deslizante só em cada campo")]
    [InlineData("\"Estilhaçar\"", "\"atirar\"", ".Name")]
    [InlineData("31:{alcance}:9", "{alcance}:{alcance}:{alcance}", ".Effects")]
    public void A_card_the_engine_would_not_run_stays_out(string from, string to, string expected)
    {
        var read = PowerMakerPack.Add(Maker, JsonNode.Parse(Shatter.Replace(from, to)));
        Assert.False(read.IsSuccess);
        Assert.StartsWith("PowerMaker: ", read.Error);
        Assert.Contains(expected, read.Error);
    }

    /// <summary>Um pacote não enche a tela: cada lista tem um teto, e o que passa dele é recusado pelo nome.</summary>
    [Theory]
    [InlineData("Cards", PowerMakerPack.MostCards)]
    [InlineData("Matters", PowerMakerPack.MostMatters)]
    [InlineData("Sources", PowerMakerPack.MostSources)]
    public void A_pack_past_the_ceiling_is_refused(string list, int most)
    {
        string? Error(int count)
        {
            var block = JsonNode.Parse(Shatter)!.AsObject();
            var one = block[list]![0]!;
            block[list] = new JsonArray([.. Enumerable.Range(0, count).Select(i => list == "Sources" ? $"fonte {i}" : Numbered(one, i))]);
            return PowerMakerPack.Add(Maker, block).Error;
        }

        Assert.Equal($"PowerMaker: {list}: no máximo {most}", Error(most + 1));
        Assert.DoesNotContain("no máximo", Error(most) ?? "");

        static JsonNode Numbered(JsonNode one, int i)
        {
            var copy = one.DeepClone();
            copy["Id"] = $"{one["Id"]}-{i}";
            return copy;
        }
    }

    [Theory]
    [InlineData("Effects", PowerMakerPack.MostEffects)]
    [InlineData("Controls", PowerMakerPack.MostControls)]
    public void A_card_past_the_ceiling_is_refused(string list, int most)
    {
        var block = JsonNode.Parse(Shatter)!;
        var card = block["Cards"]![0]!;
        var one = card[list]![0]!;
        card[list] = new JsonArray([.. Enumerable.Range(0, most + 1).Select(i =>
        {
            var copy = one.DeepClone();
            if (copy is JsonObject control && i > 0) control["Id"] = $"{one["Id"]}-{i}";
            return copy;
        })]);
        Assert.Contains($".{list}: no máximo {most}", PowerMakerPack.Add(Maker, block).Error);
    }

    public static TheoryData<string, string> Pairs()
    {
        var pairs = new TheoryData<string, string>();
        foreach (var first in Maker.Cards)
            foreach (var more in Maker.Cards) pairs.Add(first.Id, more.Id);
        return pairs;
    }

    /// <summary>Tudo o que "Somar outro efeito" oferece sai mesmo no motor, num uso só; e o que não oferece diz por quê.</summary>
    [Theory]
    [MemberData(nameof(Pairs))]
    public void Every_pair_offered_is_used_in_the_engine(string first, string second)
    {
        MakerCard one = Maker.Cards.Single(c => c.Id == first), two = Maker.Cards.Single(c => c.Id == second);
        var low = new Dictionary<string, double> { ["predio"] = 1 }; // a vila do teste só tem prédio baixo
        var block = Power(one, low);
        block.Remove("Cast");
        if (Maker.Weigh(block, Reach).Blocked.TryGetValue(second, out string? why))
        {
            Assert.EndsWith(".", why);
            return;
        }
        foreach (string token in Maker.Tokens(two, low)) block["Effects"]!.AsArray().Add(token);
        var verdict = Maker.Weigh(block, Reach);
        Assert.Null(verdict.Error);
        Assert.Equal([first, second], verdict.Parts.Select(p => p.Card));
        Assert.DoesNotContain("não sai", verdict.Summary);

        bool dark = first == "sumir" || second == "sumir", high = first == "planar" || second == "planar"; // #1504: pedem a noite e um telhado
        var a = PowerArena.Of(3, block.ToJsonString(), "Teste", climate: dark ? ClimateRules.Default with { Weather = WeatherRules.Default } : null);
        if (one.Mode == "Passive") return; // dado a alguém, já vale
        if (dark) a.World.UseWeather(new() { Day = 0, DaylightMinutes = 0 });
        bool place = LivingWorld.Simulation.Extraordinary.Realtime.PowerAim.Of(a.World.Extraordinary.Descriptors.Single(d => d.Id == "Teste"), Reach).Kind == "cell";
        if (place) Place(a.World, a.Hero, PowerMobilityTests.Crossing(a, unlit: dark).Before);
        if (high) LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerStealth1504Tests.OnARoof(a);
        var here = a.Hero.CurrentLocation;
        a.Hero.SetHealth(50);
        var used = a.Service.UsePower(a.World, "alan", "Teste", place ? null : a.Other.Id.Value, place ? here.X - (high ? 2 : 3) : null, place ? here.Y : null, high ? null : 3); // do alto, a explosão de 10 m pede mirar mais perto
        Assert.True(used.IsSuccess && used.Value!.Applied, $"{first} + {second}: {used.Error ?? used.Value!.Reason}");
    }

    /// <summary>O que é impossível junto não se oferece, em nenhuma das duas ordens.</summary>
    [Theory]
    [InlineData("prender", "saltar")]
    [InlineData("prender", "balancar")]
    [InlineData("voar", "saltar")]
    [InlineData("curar", "curar-em-volta")]
    [InlineData("atirar", "forte")]
    [InlineData("voar", "atirar")]
    [InlineData("voar", "explodir")]
    [InlineData("voar", "curar")]
    public void What_never_comes_out_together_is_not_offered(string first, string second)
    {
        foreach (var (has, more) in new[] { (first, second), (second, first) })
            Assert.Contains(more, Maker.Weigh(Power(Maker.Cards.Single(c => c.Id == has)), Reach).Blocked.Keys);
    }

    /// <summary>O que combina continua à mão: recusar tudo também deixaria o teste dos pares verde.</summary>
    [Theory]
    [InlineData("atirar", "curar-em-volta")]
    [InlineData("atirar", "raio")]
    [InlineData("prender", "curar")]
    [InlineData("saltar", "explodir")]
    [InlineData("explodir", "curar-em-volta")]
    public void What_goes_together_is_offered(string first, string second)
    {
        foreach (var (has, more) in new[] { (first, second), (second, first) })
            Assert.DoesNotContain(more, Maker.Weigh(Power(Maker.Cards.Single(c => c.Id == has)), Reach).Blocked.Keys);
    }

    /// <summary>Os poderes de feitiço também se copiam e se somam: o que pede uma pessoa não se junta ao que pede um lugar, nem ao que vale em volta.</summary>
    [Theory]
    [InlineData("spell.torment:12:12", "saltar", true)]
    [InlineData("spell.disarm:15:12", "saltar", true)]
    [InlineData("spell.compel:12:20", "curar-em-volta", true)]
    [InlineData("spell.ward:20:60", "voar", true)]
    [InlineData("spell.torment:12:12", "atirar", false)]
    [InlineData("spell.mend:10:120", "curar-em-volta", false)]
    public void A_spell_joins_only_what_comes_out_with_it(string spell, string card, bool blocked)
    {
        var block = Power(Maker.Cards.Single(c => c.Id == "curar"));
        block["Effects"] = new JsonArray(spell);
        Assert.Equal(blocked, Maker.Weigh(block, Reach).Blocked.ContainsKey(card));
    }

    /// <summary>Com uma área junto, o que age no lugar ou em quem usa sai uma vez, e não uma por pessoa alcançada.</summary>
    [Theory]
    [InlineData("spell.mend:10:120")]
    [InlineData("spell.guard:14:180")]
    [InlineData("spell.light:30")]
    public void A_spell_on_a_place_or_on_oneself_happens_once_per_use(string spell) =>
        Assert.True(LivingWorld.Simulation.Extraordinary.Engine.ExtraordinaryMechanicRegistry.Default.Resolve(spell)!.OncePerUse);

    /// <summary>O mesmo no mundo: com quatro pessoas na área, o prédio é consertado uma vez só.</summary>
    [Fact]
    public void Mending_with_an_area_around_mends_the_building_once()
    {
        int Mended(string effects)
        {
            var a = PowerArena.Of(3, PowerArena.Power("x", effects), "x");
            var home = a.World.Buildings.First(b => b.UnderWork is null && LivingWorld.Simulation.Players.PlayerGround.DoorOf(b) is not null);
            home.TakeDamage(600);
            var step = LivingWorld.Simulation.Players.PlayerGround.DoorOf(home)!.Value.Doorstep;
            foreach (var one in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id).Take(2).Append(a.Hero).Append(a.Other).ToList()) Place(a.World, one, step);
            int before = home.DamagePm;
            a.Other.SetHealth(90);
            var used = a.Service.UsePower(a.World, "alan", "x", a.Other.Id.Value, null, null);
            Assert.True(used.IsSuccess && used.Value!.Applied, used.Error);
            a.Fast(1000);
            return before - home.DamagePm;
        }

        Assert.Equal(120, Mended("\"spell.mend:10:120\""));
        Assert.Equal(120, Mended("\"spell.mend:10:120\", \"area:radius:4\", \"npc.health:+1\""));
    }

    [Fact]
    public void A_burst_that_also_heals_around_goes_off_once()
    {
        const string Bang = "\"combat.burst:calor:6:40:20\"";
        int Left(string effects)
        {
            var a = PowerArena.Of(3, PowerArena.Power("x", effects), "x");
            var others = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18).Take(3).ToList();
            foreach (var one in others) Place(a.World, one, new CellCoord(a.Hero.CurrentLocation.X + 1, a.Hero.CurrentLocation.Y));
            a.Other.SetHealth(90);
            Assert.True(a.Service.UsePower(a.World, "alan", "x", a.Other.Id.Value, null, null).Value!.Applied);
            a.Fast(1000);
            return a.Other.Health;
        }

        int alone = Left(Bang);
        Assert.True(alone < 90);
        Assert.Equal(alone + 1, Left($"{Bang}, \"area:radius:4\", \"npc.health:+1\""));
    }

    /// <summary>O preço de quem faz algo que a conta não conhece não é calculado: a tela mantém o que veio.</summary>
    [Fact]
    public void A_power_with_an_effect_no_card_knows_has_no_price()
    {
        var block = Power(Maker.Cards[0]);
        Assert.NotEmpty(Maker.Weigh(block, Reach).Price);
        block["Effects"]!.AsArray().Add("npc.hunger:-10");
        Assert.Null(Maker.Weigh(block, Reach).Error);
        Assert.Empty(Maker.Weigh(block, Reach).Price);
    }

    /// <summary>O raio em volta é contado em células no motor e em metros na tela.</summary>
    [Fact]
    public void The_size_around_is_shown_in_metres()
    {
        var card = Maker.Cards.Single(c => c.Id == "curar-em-volta");
        Assert.Equal(1 / WorldScale.CellMeters, card.Controls.Single(c => c.Id == "raio").Scale, 6);
        Assert.Equal("area:radius:4", Maker.Tokens(card, new Dictionary<string, double> { ["raio"] = 4 * WorldScale.CellMeters })[0]);
    }

    [Fact]
    public void A_power_only_does_so_many_things()
    {
        var card = Maker.Cards.Single(c => c.Id == "forte");
        var block = Power(card);
        while (block["Effects"]!.AsArray().Count < PowerMaker.MostParts) block["Effects"]!.AsArray().Add(Maker.Tokens(card)[0]);
        var verdict = Maker.Weigh(block, Reach);
        Assert.Equal(Maker.Cards.Count, verdict.Blocked.Count);
        Assert.Contains($"{PowerMaker.MostParts}", verdict.Blocked["forte"]);
    }

    private static JsonObject Looking(string name, string id, string color, string extra = "") => (JsonObject)JsonNode.Parse(
        "{\"Id\":\"" + name + "\",\"Source\":\"x\",\"Mode\":\"Active\",\"Reliability\":\"Guaranteed\",\"Effects\":[\"combat.projectile:frio:20:30:5\"],\"Cast\":{\"EffectId\":\"" + id
        + "\"},\"Look\":{\"effects\":[{\"id\":\"" + id + "\",\"kind\":\"projectile\",\"colors\":[\"" + color + "\"]" + extra + "}]}}")!;

    [Fact]
    public void A_power_carries_its_own_look_to_the_world()
    {
        var scenario = new JsonObject
        {
            ["Presentation"] = JsonNode.Parse("""{"effects":[{"id":"do-mundo","kind":"aura","colors":["ffffff"]}],"places":[{"type":5,"kind":"castle"}]}"""),
            ["Extraordinary"] = new JsonObject
            {
                ["Enabled"] = true,
                ["Descriptors"] = new JsonArray(Looking("A", "gelo-um", "9fe3ff", ",\"socket\":\"eyes\""), Looking("B", "gelo-um", "000000"), Looking("C", "do-mundo", "000000")),
            },
        };
        Assert.True(ExtraordinaryScenarioLoader.Load(scenario.ToJsonString()).IsSuccess);

        var looks = PresentationLoader.Load(scenario).Value!;

        Assert.Equal(["do-mundo", "gelo-um"], looks.Effects.Select(e => e.Id)); // o do mundo vence, depois o do primeiro poder
        Assert.Equal("castle", Assert.Single(looks.Places!).Kind); // o feitio dos prédios do mundo não se perde na soma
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
