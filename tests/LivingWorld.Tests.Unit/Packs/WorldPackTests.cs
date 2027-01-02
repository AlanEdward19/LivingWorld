using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Tests.Shared.Snapshot;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Packs;

using Done = LivingWorld.Domain.Shared.Unit;

/// <summary>#106: o formato do pacote, as regras de mescla e as recusas.</summary>
public class WorldPackTests
{
    private const string Stool = """{"id":"banquinho","category":"seat","shape":[{"shape":"box","size":[0.4,0.4,0.4],"color":"8a6a43"}]}""";

    // ---- arquivo ----

    [Theory]
    [InlineData("""{"id":"a","version":1,"name":"A","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'a': format: inteiro obrigatório")]
    [InlineData("""{"format":2,"id":"a","version":1,"name":"A","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'a': format: versão 2 desconhecida")]
    [InlineData("""{"format":1,"id":"A b","version":1,"name":"A","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'pasta': id: ")]
    [InlineData("""{"format":1,"id":"a","version":0,"name":"A","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'a': version: ")]
    [InlineData("""{"format":1,"id":"a","version":1,"blocks":{"Theft":{"Enabled":false}}}""", "pacote 'a': name: ")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A"}""", "pacote 'a': blocks: ")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","menu":"x","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'a': menu:")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","script":"x","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'a': script: campo desconhecido")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","blocks":{"Seed":7}}""", "pacote 'a': blocks.Seed: bloco não suportado (é a escolha de quem cria o mundo")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","blocks":{"Theft":null}}""", "pacote 'a': blocks.Theft: vazio")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","replaces":["Disease.Enabled"],"blocks":{"Theft":{"Enabled":false}}}""", "replaces: 'Disease.Enabled' não está em blocks")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","replaces":["Resources/1"],"blocks":{"Resources":[]}}""", "Resources só aceita acréscimo")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","requires":["a"],"blocks":{"Theft":{"Enabled":false}}}""", "requires: o pacote não pode exigir a si mesmo")]
    [InlineData("""{"format":1,"id":"a","id":"b","version":1,"name":"A","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,"id":"\ud800","version":1,"name":"A","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A\ud800","blocks":{"Theft":{"Enabled":false}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","\udc00":1,"blocks":{"Theft":{"Enabled":false}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","replaces":["\ud800"],"blocks":{"Theft":{"Enabled":false}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","blocks":{"\ud800":{"Enabled":false}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("""{"format":1,"id":"a","version":1,"name":"A","blocks":{"Theft":{"\ud800":"\ud800"}}}""", "pacote 'pasta': JSON inválido")]
    [InlineData("[]", "pacote 'pasta': o arquivo precisa ser um objeto JSON")]
    public void A_broken_file_is_refused_naming_the_pack_and_the_field(string json, string expected)
    {
        var parsed = WorldPack.Parse(json, label: "pasta");

        Assert.False(parsed.IsSuccess);
        Assert.Contains(expected, parsed.Error);
    }

    /// <summary>#1373: a tradução do pacote é só tela: é lida e conferida, e o mundo montado com ou sem ela é o mesmo.</summary>
    [Fact]
    public void Translations_are_read_checked_and_never_reach_the_world()
    {
        const string body = """{"format":1,"id":"a","version":1,"name":"Lume","blocks":{"Theft":{"Enabled":false}},"replaces":["Theft.Enabled"]""";
        var plain = WorldPack.Parse(body + "}").Value!;
        var translated = WorldPack.Parse(body + ""","texts":{"en_US":[["Lume","Glow"],["Lume de %s","%s's glow"]]}}""").Value!;

        Assert.Equal("Glow", translated.Translated["en_US"]["Lume"]);
        Assert.Empty(plain.Translated);
        Assert.Equal(PackFixtures.Merged(PackFixtures.Village, plain).ToJsonString(), PackFixtures.Merged(PackFixtures.Village, translated).ToJsonString());
        foreach (var wrong in new[] { "[]", """{"en_US":{}}""", """{"en_US":[["Lume"]]}""", """{"en_US":[["Lume",""]]}""", """{"en_US":[["Lume","A"],["Lume","B"]]}""", """{"../x":[]}""" })
            Assert.Contains("texts: ", WorldPack.Parse(body + ",\"texts\":" + wrong + "}").Error);
    }

    [Fact]
    public void Size_items_and_packs_per_world_have_a_ceiling()
    {
        var heavy = PackFixtures.Json("pesado", $$"""{"Theft":{"Enabled":false,"_nota":"{{new string('x', WorldPack.MaxBytes)}}"} }""");
        Assert.Contains("limite de 1024 KiB", WorldPack.Parse(heavy).Error);

        var many = string.Join(",", Enumerable.Range(1000, WorldPack.MaxItems + 1));
        Assert.Contains($"{WorldPack.MaxItems + 1} itens (limite: {WorldPack.MaxItems})", WorldPack.Parse(PackFixtures.Json("cheio", $$"""{"ProfessionIds":[{{many}}]}""")).Error);

        var crowd = Enumerable.Range(0, WorldPack.MaxPacksPerWorld + 1).Select(i => PackFixtures.Pack($"p{i}", $$"""{"ProfessionIds":[{{500 + i}}]}""")).ToArray();
        Assert.Contains("no máximo 16 por mundo", PackFixtures.Refusal(PackFixtures.Village, crowd));
        PackFixtures.Merged(PackFixtures.Village, crowd[..WorldPack.MaxPacksPerWorld]);
    }

    /// <summary>A conferência campo a campo refaz a mescla a cada tentativa: sem teto, um arquivo de menos de 1 MiB prendia o servidor por horas. O limite de tempo é
    /// folgado (cada caso leva até 2 s aqui; sem teto, o de 45 mil campos não termina).</summary>
    [Theory]
    [InlineData(45_000, "blocks: mais de 2000 campos diferentes")]
    [InlineData(1_900, "blocks.Theft.x0.y: campo desconhecido (o motor não lê), e há mais de 16 assim")]
    [Trait("Speed", "Slow")]
    public async Task A_pack_made_to_be_slow_to_check_is_refused_in_bounded_time(int fields, string expected)
    {
        var unknown = string.Join(",", Enumerable.Range(0, fields).Select(i => $"\"x{i}\":{{\"y\":1}}"));
        var parsed = WorldPack.Parse(PackFixtures.Json("lento", $$"""{"Theft":{"Enabled":false,{{unknown}}} }""", "\"Theft.Enabled\""));
        Assert.True(parsed.IsSuccess || fields > WorldPack.MaxItems, parsed.Error);
        // 45 mil campos soltos já passam do limite de itens; dentro de um item de lista, só a conta de campos os vê
        var pack = parsed.IsSuccess ? parsed.Value! : PackFixtures.Pack("lento", $$"""{"Objects":[{"id":"novo","category":"seat","shape":[{"shape":"box","size":[0.4,0.4,0.4],"color":"112233"}],{{unknown}}}]}""");

        var refusal = await Task.Run(() => PackFixtures.Refusal(PackFixtures.Village, pack)).WaitAsync(TimeSpan.FromSeconds(90));

        Assert.Contains(expected, refusal);
    }

    [Fact]
    public void A_long_list_of_replaces_is_refused_before_it_is_compared()
    {
        var tokens = string.Join(",", Enumerable.Range(0, WorldPack.MaxItems + 1).Select(i => $"\"Theft.x{i}\""));
        Assert.Contains("replaces: lista de textos", WorldPack.Parse(PackFixtures.Json("a", """{"Theft":{"Enabled":false}}""", tokens)).Error);
        Assert.Contains("requires: lista de ids", WorldPack.Parse(PackFixtures.Json("a", """{"Theft":{"Enabled":false}}""", requires: tokens)).Error);
    }

    [Fact]
    public void The_texts_of_a_pack_have_limits()
    {
        string Theft(string replaces = "", string requires = "") => PackFixtures.Json("a", """{"Theft":{"Enabled":false}}""", replaces, requires: requires);
        Assert.Contains("replaces: textos de até 200", WorldPack.Parse(Theft($"\"Theft.{new string('x', 200)}\"")).Error);
        Assert.Contains("64 mil somados", WorldPack.Parse(Theft(string.Join(",", Enumerable.Range(0, 400).Select(i => $"\"Theft.{i:000}{new string('x', 180)}\"")))).Error);
        Assert.Contains("requires: lista de ids", WorldPack.Parse(Theft(requires: string.Join(",", Enumerable.Range(0, 16).Select(i => $"\"p{i}\"")))).Error);
        Assert.True(WorldPack.Parse(Theft(requires: string.Join(",", Enumerable.Range(0, 15).Select(i => $"\"p{i}\"")))).IsSuccess);
        foreach (var line in new[] { "\\n", "\\r", "\\u2028", "\\t" })
            Assert.Contains("name: texto de 1 a 60 caracteres, numa linha só", WorldPack.Parse(Theft().Replace("\"name\":\"", $"\"name\":\"um{line}dois ")).Error);
    }

    /// <summary>O motivo pode citar um texto do arquivo (até 1 MB). O que chega à tela é uma linha curta.</summary>
    [Fact]
    public void A_refusal_is_one_short_line_whatever_the_file_says()
    {
        var error = WorldPack.Error("a", "linha\num\u2028dois " + new string('x', 1_000_000));
        Assert.StartsWith("pacote 'a': linha um dois xxx", error);
        Assert.EndsWith("…", error);
        Assert.Equal("pacote 'a': ".Length + WorldPack.MaxErrorText, error.Length);
        Assert.False(char.IsHighSurrogate(WorldPack.Error("a", string.Concat(Enumerable.Repeat("😀", 400)))[^2]));
        Assert.False(char.IsHighSurrogate(WorldPack.Error("a", "x" + string.Concat(Enumerable.Repeat("😀", 400)))[^2]));

        var long_id = PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("a", $$"""{"Presentation":{"effects":[{"id":"{{new string('Z', 500_000)}}","kind":"aura","colors":["ffcc00"]}]} }"""));
        Assert.InRange(long_id.Length, 1, WorldPack.MaxErrorText + 20);
    }

    /// <summary>Qualquer exceção de um validador é dado ruim: recusa, nunca erro do servidor.</summary>
    [Fact]
    public void Whatever_a_validator_throws_becomes_a_refusal()
    {
        foreach (var thrown in new Exception[] { new KeyNotFoundException("chave 5"), new DivideByZeroException("por zero"), new IndexOutOfRangeException("fora") })
        {
            var registry = PackBlockRegistry.Default.With(new Throwing(thrown));
            Assert.Equal($"pacote 'a': blocks.StandIn: {thrown.Message}",
                WorldPackMerger.Apply(PackFixtures.Village, [PackFixtures.Pack("a", """{"StandIn":{"x":1}}""", registry: registry)], registry).Error);
        }
    }

    private sealed class Throwing(Exception thrown) : IPackBlock
    {
        public Throwing() : this(new InvalidOperationException()) { }

        public string Id => "StandIn";

        public Result<Done> Validate(JsonObject scenario) => throw thrown;
    }

    [Fact]
    public void A_field_name_has_a_length_limit()
        => Assert.Contains("nome de campo com mais de 100", WorldPack.Parse(PackFixtures.Json("a", $$"""{"Theft":{"{{new string('n', 101)}}":1} }""")).Error);

    // ---- mescla ----

    [Fact]
    public void Without_packs_the_scenario_text_is_returned_untouched()
    {
        Assert.Same(PackFixtures.Sandbox, WorldPackMerger.Apply(PackFixtures.Sandbox, []).Value!.Json);
        Assert.DoesNotContain("\"Packs\"", WorldSnapshot.Serialize(PackFixtures.World(PackFixtures.Village).World));
        Assert.DoesNotContain("\"Presentation\"", WorldSnapshot.Serialize(PackFixtures.World(PackFixtures.Village).World));
    }

    [Fact]
    public void A_pack_that_only_draws_leaves_the_simulated_world_equal()
    {
        // a expansão dos catálogos embutidos que a mescla faz antes não muda o mundo, nem a carga nem dois dias dele
        var drawing = PackFixtures.Pack("brilho", """{"Presentation":{"effects":[{"id":"brilho","kind":"aura","colors":["ffcc00"]}]}}""");
        foreach (var scenario in new[] { PackFixtures.Village, PackFixtures.Sandbox })
        {
            var (plain, plainClock) = PackFixtures.World(scenario);
            var (packed, packedClock) = PackFixtures.World(scenario, drawing);
            plainClock.Run(plain, 48);
            packedClock.Run(packed, 48);
            Assert.Equal(WorldSnapshot.CanonicalHash(plain), WorldSnapshot.CanonicalHash(packed));
        }
    }

    [Fact]
    public void An_id_that_exists_is_refused_unless_the_replacement_is_declared()
    {
        const string blocks = """{"Objects":[{"id":"table","category":"seat","shape":[{"shape":"box","size":[0.4,0.4,0.4],"color":"112233"}]}]}""";

        var scenario = PackFixtures.Edit(PackFixtures.Village, r => r["CatalogExtends"] = new JsonArray("default-objects"));
        // "table" vem do catálogo embutido que o cenário estende, não do texto dele
        Assert.Contains("pacote 'troca': blocks.Objects[0].id: 'table' já existe (do cenário); declare \"Objects/table\"", PackFixtures.Refusal(scenario, PackFixtures.Pack("troca", blocks)));

        var before = PackFixtures.Merged(scenario, PackFixtures.Pack("neutro", $$"""{"Objects":[{{Stool}}]}"""));
        var after = PackFixtures.Merged(scenario, PackFixtures.Pack("troca", blocks, "\"Objects/table\""));
        Assert.Equal("112233", (string)Item(after, "table")["shape"]![0]!["color"]!);
        Assert.False(Item(after, "table").ContainsKey("usePoints")); // o item inteiro, não campo a campo

        // e só o que foi declarado: o resto é igual, item por item
        Item(before, "table").ReplaceWith(Item(after, "table").DeepClone());
        before["Objects"]!.AsArray().Remove(Item(before, "banquinho"));
        Assert.True(JsonNode.DeepEquals(before, after));

        static JsonObject Item(JsonObject root, string id) => root["Objects"]!.AsArray().Single(o => (string)o!["id"]! == id)!.AsObject();
    }

    [Fact]
    public void Two_packs_with_the_same_id_collide_and_the_message_names_both()
    {
        var first = PackFixtures.Pack("um", $$"""{"Objects":[{{Stool}}]}""");
        var second = PackFixtures.Pack("dois", $$"""{"Objects":[{{Stool}}]}""");

        Assert.Contains("pacote 'dois': blocks.Objects[0].id: 'banquinho' já existe (do pacote 'um')", PackFixtures.Refusal(PackFixtures.Sandbox, first, second));
    }

    [Fact]
    public void A_field_that_has_a_value_needs_the_replacement_and_only_it_changes()
    {
        const string blocks = """{"Climate":{"StdDevMilli":50}}""";
        var scenario = PackFixtures.Edit(PackFixtures.Village, r => r["Climate"] = JsonNode.Parse("""{"Enabled":true,"StdDevMilli":200,"MinMilli":300}"""));

        Assert.Contains("blocks.Climate.StdDevMilli: já tem valor (do cenário); declare \"Climate.StdDevMilli\"", PackFixtures.Refusal(scenario, PackFixtures.Pack("seco", blocks)));
        var merged = PackFixtures.Merged(scenario, PackFixtures.Pack("seco", blocks, "\"Climate.StdDevMilli\""));
        Assert.Equal("""{"Enabled":true,"StdDevMilli":50,"MinMilli":300}""", merged["Climate"]!.ToJsonString());
    }

    [Fact]
    public void A_recipe_that_exists_is_one_item_and_a_new_output_in_it_needs_the_replacement()
    {
        const string blocks = """{"Recipes":{"3":{"Outputs":{"91":1}}}}""";

        Assert.Contains("blocks.Recipes.3: já tem valor", PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("extra", blocks)));
    }

    [Fact]
    public void Furnishings_only_grow()
    {
        var merged = PackFixtures.Merged(PackFixtures.Sandbox, PackFixtures.Pack("movel", $$"""{"Objects":[{{Stool}}],"Furnishings":{"-1":["banquinho","chair"],"default":["banquinho"]} }"""));
        var before = PackFixtures.Merged(PackFixtures.Sandbox, PackFixtures.Pack("neutro", """{"Theft":{"Enabled":true}}"""));

        string[] Of(JsonObject root, string key) => [.. root["Furnishings"]![key]!.AsArray().Select(n => (string)n!)];
        Assert.Equal([.. Of(before, "-1"), "banquinho", "chair"], Of(merged, "-1"));
        Assert.Equal([.. Of(before, "default"), "banquinho"], Of(merged, "default"));
    }

    [Fact]
    public void A_repeated_resource_is_refused_and_never_replaceable()
    {
        var scenario = PackFixtures.Edit(PackFixtures.Village, r => r["Resources"] = JsonNode.Parse("""[{"Id":7,"Preparation":"Raw","Edible":true}]"""));
        var pack = PackFixtures.Pack("graos", """{"Resources":[{"Id":7,"Preparation":"Prepared","Edible":true}]}""");

        Assert.EndsWith("pacote 'graos': blocks.Resources[0].Id: '7' já existe (do cenário)", PackFixtures.Refusal(scenario, pack));
    }

    [Theory]
    [InlineData("\"Objects/mesa-que-nao-existe\"")]
    [InlineData("\"Objects.naoexiste\"")]
    public void A_replacement_that_matches_nothing_is_refused(string replaces)
    {
        var pack = PackFixtures.Pack("engano", $$"""{"Objects":[{{Stool}}]}""", replaces);

        Assert.Contains("não troca nada", PackFixtures.Refusal(PackFixtures.Sandbox, pack));
    }

    [Fact]
    public void Requires_must_be_chosen_and_come_before()
    {
        var based = PackFixtures.Pack("base", """{"ProfessionIds":[91]}""");
        var over = PackFixtures.Pack("topo", """{"WageByProfession":{"91":70}}""", requires: "\"base\"");

        Assert.Contains("pacote 'topo': requires: precisa do pacote 'base' antes dele", PackFixtures.Refusal(PackFixtures.Village, over));
        Assert.Contains("pacote 'topo': requires", PackFixtures.Refusal(PackFixtures.Village, over, based));
        Assert.Contains("pacote 'base': escolhido duas vezes", PackFixtures.Refusal(PackFixtures.Village, based, based));
        PackFixtures.Merged(PackFixtures.Village, based, over);
    }

    [Fact]
    public void Packs_apply_in_the_order_of_the_request()
    {
        var a = PackFixtures.Pack("a", """{"UrgencyThreshold":60}""", "\"UrgencyThreshold\"");
        var b = PackFixtures.Pack("b", """{"UrgencyThreshold":50}""", "\"UrgencyThreshold\"");

        Assert.Equal(50, (int)PackFixtures.Merged(PackFixtures.Village, a, b)["UrgencyThreshold"]!);
        Assert.Equal(60, (int)PackFixtures.Merged(PackFixtures.Village, b, a)["UrgencyThreshold"]!);
    }

    // ---- recusa com o campo ----

    [Theory]
    [InlineData("""{"Objects":[{"id":"x","category":"seat","shape":[{"shape":"box","size":[1,1,1],"color":"azul"}]}]}""", "blocks.Objects[0].shape[0].color: use 6 dígitos")]
    [InlineData("""{"Objects":[{"id":"x","category":"seat","preco":3,"shape":[{"shape":"box","size":[1,1,1],"color":"112233"}]}]}""", "blocks.Objects[0].preco: campo desconhecido")]
    [InlineData("""{"Objects":[{"category":"seat"}]}""", "blocks.Objects[0].id: obrigatório")]
    [InlineData("""{"Disease":{"Enabled":true,"Diseases":[{"Id":7,"ContagionPerContactDay":2,"Lethality":0,"DurationDays":3,"ImmunityDays":1}]}}""", "blocks.Disease.Diseases[7].ContagionPerContactDay: fora de [0,1]")]
    [InlineData("""{"Extraordinary":{"Enabled":true,"Descriptors":[{"Id":"x","Source":"y","Effects":["npc.mana:+5"],"Mode":"Active","Reliability":"Guaranteed"}]}}""", "npc.mana:+5")]
    [InlineData("""{"Presentation":{"effects":[{"id":"x","kind":"explosao","colors":["112233"]}]}}""", "blocks.Presentation.effects[0].kind: use aura|")]
    [InlineData("""{"Presentation":{"Titulo":"Outro menu"}}""", "blocks.Presentation.Titulo: campo desconhecido")]
    [InlineData("""{"Dynamics":{"ProfessionBiases":[{"ProfessionId":77,"Weight":1}]}}""", "ProfessionId 77 não existe")]
    [InlineData("""{"Credit":{"Enabled":true,"Juro":0.5}}""", "blocks.Credit.Juro: campo desconhecido")]
    [InlineData("""{"Credit":{"Enabled":true,"AnnualCharge":0.5}}""", "MaxAnnualCharge: o teto é menor")]
    [InlineData("""{"Climate":{"Weather":{"Planet":{"DayHour":30}}}}""", "blocks.Climate.Weather.Planet.DayHour: campo desconhecido")]
    [InlineData("""{"UrgencyThreshold":"alto"}""", "blocks.UrgencyThreshold: precisa ser um número")]
    public void An_invalid_field_is_refused_naming_the_pack_and_the_path_inside_it(string blocks, string expected)
    {
        var error = PackFixtures.Refusal(PackFixtures.Sandbox, PackFixtures.Pack("ruim", blocks));

        Assert.StartsWith("pacote 'ruim': ", error);
        Assert.Contains(expected, error);
    }

    /// <summary>#1504: no mundo grande o pacote é conferido primeiro só contra o que ele cita. A recusa é a mesma do mundo pequeno, em que não há atalho.</summary>
    [Theory]
    [InlineData("""{"Extraordinary":{"Enabled":true,"Descriptors":[{"Id":"x","Source":"y","Effects":["npc.hunger:+5"],"Mode":"Active","Reliability":"Guaranteed","Forca":3}]}}""", "Descriptors[0].Forca: campo desconhecido")]
    [InlineData("""{"Extraordinary":{"Enabled":true,"Descriptors":[{"Id":"x","Source":"y","Effects":["npc.hunger:+5"],"Mode":"Active","Reliability":"Guaranteed"},{"Id":"x","Source":"y","Effects":["npc.hunger:+5"],"Mode":"Active","Reliability":"Guaranteed"}]}}""", "'x'")]
    public void The_large_world_refuses_with_the_same_words(string blocks, string expected)
    {
        var pack = PackFixtures.Pack("ruim", blocks);
        string large = PackFixtures.Refusal(PackFixtures.Read("periods", "campina-do-poente.json"), Hero("noite-de-goteira"), pack);

        Assert.Contains(expected, large);
        Assert.Equal(PackFixtures.Refusal(PackFixtures.Sandbox, pack), large);
    }

    /// <summary>Um poder com o nome de outro que o pacote de antes já trouxe é recusado, mesmo que nada mais o cite.</summary>
    [Fact]
    public void A_power_of_the_large_world_is_not_written_twice()
    {
        var hero = Hero("noite-de-goteira");
        string known = hero.Blocks["Extraordinary"]!["Descriptors"]![0]!["Id"]!.ToString();
        var copy = new JsonObject { ["Extraordinary"] = new JsonObject { ["Enabled"] = true, ["Descriptors"] = new JsonArray(new JsonObject { ["Id"] = known, ["Source"] = "y", ["Effects"] = new JsonArray("npc.hunger:+5"), ["Mode"] = "Active", ["Reliability"] = "Guaranteed" }) } };

        Assert.Contains($"'{known}'", PackFixtures.Refusal(PackFixtures.Read("periods", "campina-do-poente.json"), hero, PackFixtures.Pack("ruim", copy.ToJsonString())));
    }

    private static WorldPack Hero(string id) => WorldPack.Parse(PackFixtures.Read("packs", id, "pack.json")).Value!;

    [Fact]
    public void A_scenario_that_is_already_broken_does_not_blame_the_pack()
    {
        var scenario = PackFixtures.Edit(PackFixtures.Village, r => r.Remove("GestationDays"));
        var error = PackFixtures.Refusal(scenario, PackFixtures.Pack("inocente", """{"ProfessionIds":[91]}"""));

        Assert.DoesNotContain("inocente", error);
        Assert.Contains("GestationDays", error);
    }

    // ---- registro ----

    /// <summary>O que uma frente nova faz: uma classe, sem tocar em arquivo de ninguém (o bloco Multiverse entrou assim, #695).</summary>
    private sealed class StandInBlock : IPackBlock
    {
        public string Id => "StandIn";

        public Result<Done> Validate(JsonObject scenario) =>
            scenario["StandIn"]!["systems"]!.AsArray().All(s => s!["stars"] is not null) ? Result<Done>.Ok(Done.Value) : Result<Done>.Fail("StandIn.systems[0].stars: obrigatório");
    }

    [Fact]
    public void A_new_block_only_needs_its_class_to_be_accepted_merged_and_validated()
    {
        const string blocks = """{"StandIn":{"systems":[{"id":"lar","stars":1}]}}""";
        var registry = PackBlockRegistry.Default.With(new StandInBlock());
        Assert.Contains(PackBlockRegistry.Discover(typeof(WorldPackTests).Assembly), b => b is StandInBlock); // é assim que o registro padrão acha as do motor

        var merged = WorldPackMerger.Apply(PackFixtures.Village, [PackFixtures.Pack("ceu", blocks, registry: registry)], registry);
        Assert.True(merged.IsSuccess, merged.Error);
        Assert.Contains("\"systems\":[{\"id\":\"lar\"", merged.Value!.Json);

        var broken = WorldPackMerger.Apply(PackFixtures.Village, [PackFixtures.Pack("ceu", """{"StandIn":{"systems":[{"id":"lar"}]}}""", registry: registry)], registry);
        Assert.Equal("pacote 'ceu': blocks.StandIn.systems[0].stars: obrigatório", broken.Error);
        Assert.Contains("blocks.StandIn: bloco não suportado", WorldPack.Parse(PackFixtures.Json("ceu", blocks)).Error);
    }

    // ---- mundo salvo e pacote do repositório ----

    [Fact]
    public void The_saved_world_carries_the_result_and_does_not_need_the_pack()
    {
        var pack = PackFixtures.Pack("brilho", """{"Presentation":{"effects":[{"id":"brilho","kind":"aura","colors":["FFCC00"],"sound":{"id":"som"}}],"forms":[{"id":"forma","auraId":"brilho"}]},"ProfessionIds":[91]}""");
        var world = PackFixtures.World(PackFixtures.Village, pack).World;

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal([new AppliedPack("brilho", 1, "Teste brilho")], restored.Packs!);
        Assert.Equal("ffcc00", restored.Presentation!.Effect("brilho")!.Colors.Single());
        Assert.Equal("brilho", restored.Presentation.Form("forma")!.AuraId);
        Assert.Contains(restored.PopulationCatalog.ProfessionIds, id => id == 91);
        Assert.Equal(WorldSnapshot.Serialize(world), WorldSnapshot.Serialize(restored));
    }

    /// <summary>Regra da #687: um mundo gravado antes de <c>Packs</c> e <c>Presentation</c> existirem abre igual. Os dois são rótulo e aparência, fora do hash.</summary>
    [Fact]
    public void A_world_saved_before_packs_existed_opens_with_the_same_hash()
    {
        var pack = PackFixtures.Pack("brilho", """{"Presentation":{"effects":[{"id":"brilho","kind":"aura","colors":["ffcc00"]}]}}""");
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(PackFixtures.World(PackFixtures.Village, pack).World))!.AsObject();
        string hash = WorldSnapshot.CanonicalHash(PackFixtures.World(PackFixtures.Village, pack).World);
        Assert.True(saved.Remove("Packs") & saved.Remove("Presentation"));

        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());

        Assert.Null(reopened.Packs);
        Assert.Null(reopened.Presentation);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        var again = JsonNode.Parse(WorldSnapshot.Serialize(reopened))!.AsObject();
        Assert.True(saved.Remove("StringTable") & again.Remove("StringTable")); // só perdeu um texto que os campos tirados usavam
        Assert.True(JsonNode.DeepEquals(saved, again));
    }

    /// <summary>#812: um mundo de verdade gravado pela versão anterior aos pacotes (main 921bbd5d, sandbox-casal, 48 horas), não o código de hoje contra ele mesmo.</summary>
    [Fact]
    public void A_world_file_written_before_packs_existed_opens_with_the_hash_it_was_saved_with()
    {
        using var file = File.OpenRead(Path.Combine(SandboxFixtures.RepoRoot(), "tests", "fixtures", "packs", "mundo-antes-dos-pacotes.json.gz"));
        using var text = new StreamReader(new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress));

        string json = text.ReadToEnd();
        var world = WorldSnapshot.Deserialize(json);

        Assert.Equal("73abe750aee84c4eaeddb15173363fb3e7e6b50b56cf9318ee4b1dfc794c15a7", OldSaves.HashBeforeConversion(world));
        Assert.Null(world.Packs);
        Assert.Null(world.Presentation);
    }

    // ---- o que não é culpa do pacote (#812) ----

    [Fact]
    public void What_a_loader_throws_is_reported_with_the_exception_and_running_out_of_memory_is_not_swallowed()
    {
        var thrown = new KeyNotFoundException("chave 5");
        var registry = PackBlockRegistry.Default.With(new Throwing(thrown));
        var pack = PackFixtures.Pack("a", """{"StandIn":{"x":1}}""", registry: registry);
        var reported = new List<(string Doing, Exception Error)>();
        Assert.False(WorldPackMerger.Apply(PackFixtures.Village, [pack], registry, report: (doing, error) => reported.Add((doing, error))).IsSuccess);
        Assert.Equal([("bloco StandIn do pacote a", thrown)], reported);

        registry = PackBlockRegistry.Default.With(new Throwing(new OutOfMemoryException()));
        Assert.Throws<OutOfMemoryException>(() => WorldPackMerger.Apply(PackFixtures.Village, [pack], registry));
    }

    [Fact]
    public void A_block_whose_reader_throws_says_that_its_fields_were_not_checked()
    {
        var registry = PackBlockRegistry.Default.With(new UnreadableBlock());
        var pack = PackFixtures.Pack("a", """{"StandIn":{"x":1}}""", registry: registry);
        var reported = new List<string>();

        Assert.True(WorldPackMerger.Apply(PackFixtures.Village, [pack], registry, report: (doing, _) => reported.Add(doing)).IsSuccess);

        Assert.Equal(["campos do bloco StandIn do pacote a ficaram sem conferir"], reported); // uma vez, não a cada campo
    }

    /// <summary>#812: faltar memória uma vez não condena o pacote: a resposta guardada seria a própria exceção, para todo pedido seguinte.</summary>
    [Fact]
    public void Running_out_of_memory_once_is_not_the_answer_forever()
    {
        var pack = PackFixtures.Pack("memoria", """{"Theft":{"Enabled":true}}""");
        int calls = 0;
        string? Check(PackProbe.Budget budget) => calls++ == 0 ? throw new OutOfMemoryException() : "a resposta de verdade";
        var kept = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<WorldPackMerger.Answer>>(); // só dele: a de todos se esvazia quando os testes ao lado a enchem
        string? Ask() => WorldPackMerger.Unread(pack, Check, [], new PackProbe.Budget(100), CancellationToken.None, kept);

        Assert.Throws<OutOfMemoryException>(Ask);
        Assert.Equal("a resposta de verdade", Ask());
        Assert.Equal("a resposta de verdade", Ask());
        Assert.Equal(2, calls); // e a boa, sim, fica guardada
    }

    /// <summary>#1435: a última vaga da guarda é da própria pergunta: repeti-la não esvazia a guarda nem refaz a conta.</summary>
    [Fact]
    public void Asking_again_does_not_empty_a_full_shelf()
    {
        var kept = new System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<WorldPackMerger.Answer>>(StringComparer.Ordinal);
        for (int i = 0; i < 255; i++) kept[$"outra {i}"] = new(() => new WorldPackMerger.Answer(null, 0, 0));
        var pack = PackFixtures.Pack("cheia", """{"Theft":{"Enabled":true}}""");
        int calls = 0;
        string? Ask() => WorldPackMerger.Unread(pack, _ => { calls++; return "a resposta"; }, [], new PackProbe.Budget(100), CancellationToken.None, kept);

        Assert.Equal("a resposta", Ask());
        Assert.Equal("a resposta", Ask());
        Assert.Equal((1, 256), (calls, kept.Count));
    }

    private sealed class UnreadableBlock : IPackBlock
    {
        public string Id => "StandIn";

        public Result<Done> Validate(JsonObject scenario) => Result<Done>.Ok(default);

        public object? Read(JsonObject scenario) => throw new InvalidOperationException("defeito nosso");
    }

    [Fact]
    public void A_refusal_never_gives_back_a_huge_or_broken_label()
    {
        string error = WorldPack.Error("a\n\u2028b" + new string('x', 1_000_000), "não encontrado");
        Assert.True(error.Length < 200, $"{error.Length}");
        Assert.StartsWith("pacote 'a  bxxx", error);

        // e o erro do cenário de base também não
        string scenario = PackFixtures.Edit(PackFixtures.Village, r => r["Theft"] = new string('y', 100_000) + "\n");
        string refused = PackFixtures.Refusal(scenario, PackFixtures.Pack("a", """{"Presentation":{"effects":[{"id":"b","kind":"aura","colors":["ffcc00"]}]}}"""));
        Assert.True(refused.Length <= 301 && !refused.Contains('\n'), $"{refused.Length}");
    }

    [Fact]
    public void Every_pack_in_the_repository_loads_on_every_period()
    {
        var root = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var folders = Directory.GetDirectories(Path.Combine(root, "packs"));
        Assert.NotEmpty(folders);
        WorldPack Named(string id) => WorldPack.Parse(File.ReadAllText(Path.Combine(root, "packs", id, "pack.json"))).Value!;
        IEnumerable<WorldPack> WithNeeds(WorldPack pack) => pack.Requires.SelectMany(id => WithNeeds(Named(id))).Append(pack).DistinctBy(p => p.Id); // #1369: um pacote que se soma a outro entra depois dele
        foreach (var folder in folders)
        {
            var pack = WorldPack.Parse(File.ReadAllText(Path.Combine(folder, "pack.json")));
            Assert.True(pack.IsSuccess, pack.Error);
            Assert.Equal(Path.GetFileName(folder), pack.Value!.Id);
            foreach (var file in Directory.GetFiles(Path.Combine(root, "periods"), "*.json").Append(Path.Combine(root, "default.json")))
            {
                var period = PeriodPacks.Split(File.ReadAllText(file)); // o período que já liga um pacote (#822): aqui entra só o que se testa
                Assert.True(period.IsSuccess, $"{Path.GetFileName(file)}: {period.Error}");
                PackFixtures.World(period.Value.Json, [.. WithNeeds(pack.Value)]);
            }
        }
    }
}
