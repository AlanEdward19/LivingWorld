using System.Diagnostics;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Packs;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106: um pacote pequeno não prende o servidor, e a conferência de campos tem um teto por pedido.</summary>
public class PackLimitsTests
{
    private const string Over = "são grandes demais para conferir";

    /// <summary>Cada campo numérico dos blocos em que um número vira laço ou lista, com valores absurdos: ou o cenário é recusado, ou o mundo nasce e roda um dia em pouco tempo.
    /// A varredura de todos os blocos (mais de 1400 campos) achou os casos daqui; os outros são recusados ou só entram em conta.</summary>
    [Theory]
    [InlineData("CityLayout", 100)]
    [InlineData("Careers", 100)]
    [InlineData("Home", 100)]
    [InlineData("Cosmos", 100)]
    [InlineData("Invention", 70)] // #176: bloco menor, 18 campos da carga e os dos materiais
    [Trait("Speed", "Slow")]
    public async Task An_absurd_number_is_refused_or_harmless(string block, int moreThan)
    {
        Assert.All(ExtremeFields.Bases(), b => Assert.Null(ExtremeFields.Run(b)));
        var bad = new System.Collections.Concurrent.ConcurrentBag<string>();
        var cases = ExtremeFields.All().Where(f => (string)f.Keys[0] == block).SelectMany(f => new[] { "2147483647", "1000000", "-2147483648", "1e300" }.Select(v => (f, v))).ToList();
        Assert.True(cases.Count > moreThan, $"{cases.Count} casos");
        await Parallel.ForEachAsync(cases, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (c, _) =>
        {
            var run = Task.Factory.StartNew(() => ExtremeFields.Run(ExtremeFields.With(c.f, JsonNode.Parse(c.v)!)), TaskCreationOptions.LongRunning);
            if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))) != run) bad.Add($"{c.f} = {c.v}: não terminou");
            else if (run.Exception?.InnerException is { } e) bad.Add($"{c.f} = {c.v}: {e.GetType().Name} {e.Message}");
        });
        Assert.Empty(bad);
    }

    [Theory]
    [InlineData("""{"CityLayout":{"SquareRadiusCells":1000000}}""", "CityLayout.SquareRadiusCells: número em [0,32]")]
    [InlineData("""{"CityLayout":{"MaxStreetCells":1000000}}""", "CityLayout.MaxStreetCells: número em [0,512]")]
    [InlineData("""{"CityLayout":{"StreetWidthCells":1000000}}""", "CityLayout.StreetWidthCells: número em [1,9]")]
    [InlineData("""{"CityLayout":{"Streets":{"ClearAreas":[[4,4,8,8],[4,4,0,8]]}}}""", "CityLayout.Streets.ClearAreas[1]: use [x, y, largura, fundo]")]
    [InlineData("""{"CityLayout":{"Streets":{"ClearAreas":[[4,4,8]]}}}""", "CityLayout.Streets.ClearAreas[0]: use [x, y, largura, fundo]")]
    [InlineData("""{"CityLayout":{"Streets":{"HistoryRounds":1000000}}}""", "CityLayout.Streets.HistoryRounds: número em [0,12]")]
    [InlineData("""{"CityLayout":{"Streets":{"TrailPm":-1}}}""", "CityLayout.Streets.TrailPm: número em [1,10000]")]
    [InlineData("""{"CityLayout":{"SquareRadiusCells":"x"}}""", "CityLayout: valor inválido em $.SquareRadiusCells")]
    [InlineData("""{"CityLayout":{"Sizes":{"HouseBaseLengthMeters":50}}}""", "CityLayout.Sizes.HouseMaxLengthMeters: não pode ser menor")]
    [InlineData("""{"Dynamics":{"ProfessionBiases":[{"ProfessionId":1,"Weight":2},{"ProfessionId":1,"Weight":3}]}}""", "Dynamics.ProfessionBiases[].ProfessionId: 1 aparece duas vezes")]
    public void A_few_bytes_out_of_range_are_refused_with_the_field(string blocks, string expected)
    {
        string block = JsonNode.Parse(blocks)!.AsObject().First().Key;
        var clock = Stopwatch.StartNew();
        Assert.StartsWith($"pacote 'ruim': blocks.{expected}", PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("ruim", blocks, $"\"{block}\"")));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }

    /// <summary>O teto é do pedido inteiro: o que os pacotes de antes puseram no cenário também é lido de novo a cada conferência, e o gasto deles também conta.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void One_ceiling_covers_every_pack_of_the_request_and_what_is_already_in_the_scenario()
    {
        // cada um traz ~400 KB e campos novos; sozinho passa
        static WorldPack Big(int i)
        {
            var blocks = JsonNode.Parse("""{"Extraordinary":{"Enabled":true,"Descriptors":[{"Source":"x","Effects":["npc.health:+1"],"Mode":"Active","Reliability":"Guaranteed"}]}}""")!;
            blocks["Extraordinary"]![$"_nota{i}"] = new string('n', 400_000);
            blocks["Extraordinary"]!["Descriptors"]![0]!["Id"] = $"dom-{i}";
            return PackFixtures.Pack($"grande-{i}", blocks.ToJsonString());
        }

        Assert.True(WorldPackMerger.Apply(PackFixtures.Village, [Big(1)]).IsSuccess);

        var all = Enumerable.Range(1, WorldPack.MaxPacksPerWorld).Select(Big).ToArray();
        string first = PackFixtures.Refusal(PackFixtures.Village, all);
        Assert.Contains(Over, first);
        Assert.Equal(first, PackFixtures.Refusal(PackFixtures.Village, all)); // a resposta guardada é a mesma
        Assert.True(WorldPackMerger.Apply(PackFixtures.Village, [Big(1)]).IsSuccess); // e a de um pedido não gasta o do outro
    }

    [Fact]
    public async Task Whoever_leaves_the_screen_stops_the_check_and_the_next_one_gets_its_answer()
    {
        var root = JsonNode.Parse(PackFixtures.Village)!.AsObject();
        var objects = new JsonArray([.. Enumerable.Range(0, 400).Select(i => new JsonObject { ["id"] = $"nada-{i}", [$"campo{i}"] = 1 })]);
        var pack = PackFixtures.Pack("desiste", new JsonObject { ["Objects"] = objects }.ToJsonString());
        using var gone = new CancellationTokenSource();
        gone.Cancel();
        Assert.Throws<OperationCanceledException>(() => WorldPackMerger.Apply(root.ToJsonString(), [pack], cancel: gone.Token));

        // dois pedidos iguais ao mesmo tempo, e um desiste: o outro tem a resposta de sempre
        string expected = WorldPackMerger.Apply(root.ToJsonString(), [pack]).Error!;
        root["Seed"] = 2;
        for (int i = 0; i < 5; i++)
        {
            using var leaving = new CancellationTokenSource(TimeSpan.FromMilliseconds(i));
            var other = Task.Run(() => { try { return WorldPackMerger.Apply(root.ToJsonString(), [pack], cancel: leaving.Token).Error; } catch (OperationCanceledException) { return null; } });
            Assert.Equal(expected, await Task.Run(() => WorldPackMerger.Apply(root.ToJsonString(), [pack]).Error));
            string? answer = await other;
            Assert.True(answer is null || answer == expected, answer);
        }
    }

    /// <summary>O campo que o cenário já escreve naquele bloco não é provado de novo; o que ninguém lê continua recusado.</summary>
    [Fact]
    public void A_field_the_scenario_already_writes_is_taken_as_read_and_a_new_one_is_still_proved()
    {
        Assert.True(WorldPackMerger.Apply(PackFixtures.Village, [PackFixtures.Pack("rua", """{"CityLayout":{"MaxStreetCells":50}}""", "\"CityLayout.MaxStreetCells\"")]).IsSuccess);
        Assert.Contains("blocks.CityLayout.LarguraDaRua: campo desconhecido", PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("rua", """{"CityLayout":{"LarguraDaRua":5}}""")));
    }

    /// <summary>A vila num mapa autorado célula a célula, como o de um mundo do menu.</summary>
    private static string Authored(int side) => PackFixtures.Edit(PackFixtures.Village, r =>
    {
        LivingWorld.Tests.Unit.Cities.SmallMaps.Shrink(r, side, center: side / 2);
        r["Cells"] = new JsonArray([.. Enumerable.Range(0, side * side).Select(i => new JsonObject { ["X"] = i % side, ["Y"] = i / side, ["Terrain"] = 1, ["Biome"] = 1, ["Altitude"] = 0 })]);
    });

    /// <summary>Um pacote grande de verdade: 40 poderes com tudo o que um poder declara, e 40 efeitos e 20 formas para os mostrar.</summary>
    private static WorldPack Heroes(string id)
    {
        var powers = Enumerable.Range(0, 40).Select(i => $$"""
            {"Id":"{{id}}-dom-{{i}}","Source":"linhagem {{id}}","Effects":["area:radius:3","npc.health:+8"],"Mode":"Active","Costs":["carrier.sleep:12","carrier.hunger:6"],"Reliability":"Guaranteed",
             "Manifestations":["luz na pele"],"Genetics":{"Mode":"Dominant","AlleleFrequency":0.03,"Penetrance":0.8,"OnsetAgeMeanYears":14,"OnsetAgeStdDevYears":2} }
            """);
        var effects = Enumerable.Range(0, 40).Select(i => $$"""
            {"id":"{{id}}-luz-{{i}}","kind":"{{(i == 0 ? "aura" : "burst")}}","colors":["fff1c9","ffb648"],"width":0.6,"scale":3,"intensity":2,"noise":0.2,"light":8,"durationMs":900,
             "sound":{"id":"{{id}}-sino-{{i}}","wave":"sine","baseHz":520,"sweep":-0.6,"noise":0.1,"gain":0.6},"camera":{"shake":0.15,"fov":4,"hitStopMs":60} }
            """);
        var forms = Enumerable.Range(0, 20).Select(i => $$"""
            {"id":"{{id}}-forma-{{i}}","name":"Forma","scale":1.2,"tint":"ffb648","hair":"fff1c9","eyes":"ffffff","glow":1,"auraId":"{{id}}-luz-0",
             "parts":[{"shape":"cape","anchor":"back","size":[0.5,1,0.1],"at":[0,0,0],"rot":[0,0,0],"color":"aa2222","glow":0.5,"mirror":false}]}
            """);
        return PackFixtures.Pack(id, $$"""
            {"Extraordinary":{"Enabled":true,"Descriptors":[{{string.Join(',', powers)}}]},"Presentation":{"effects":[{{string.Join(',', effects)}}],"forms":[{{string.Join(',', forms)}}] } }
            """);
    }

    /// <summary>#812: o mapa não entra na conta de quem não o lê. Dois pacotes grandes cabem num mapa autorado de 36 × 36, e num de 200 × 200.</summary>
    [Theory]
    [InlineData(36)]
    [InlineData(200)]
    [Trait("Speed", "Slow")]
    public void Two_big_packs_fit_in_an_authored_map(int side)
    {
        var (sun, sea) = (Heroes($"sol-{side}"), Heroes($"mar-{side}")); // ids por caso: a resposta guardada de um não serve ao outro
        Assert.True(sun.Blocks.ToJsonString().Length > 25_000);

        var merged = WorldPackMerger.Apply(Authored(side), [sun, sea]);

        Assert.True(merged.IsSuccess, merged.Error);
        Assert.Equal(side * side, JsonNode.Parse(merged.Value!.Json)!["Cells"]!.AsArray().Count);
    }

    /// <summary>E o teto continua: um pacote feito para gastar é recusado com ou sem mapa autorado, e um mapa enorme conta uma vez por pacote.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void An_abusive_pack_is_still_refused_in_an_authored_map()
    {
        var blocks = Heroes("pesado").Blocks.DeepClone().AsObject();
        blocks["Extraordinary"]!["_nota"] = new string('n', 950_000); // cada tentativa relê tudo isto
        var abusive = PackFixtures.Pack("pesado", blocks.ToJsonString());
        Assert.Contains(Over, PackFixtures.Refusal(PackFixtures.Village, abusive));
        Assert.Contains(Over, PackFixtures.Refusal(Authored(36), abusive));

        var small = Enumerable.Range(0, WorldPack.MaxPacksPerWorld).Select(i => PackFixtures.Pack($"p{i}", $$"""{"Objects":[{"id":"nada-{{i}}","category":"seat","shape":[{"shape":"box","size":[0.4,0.4,0.4],"color":"8a6a43"}]}]}""")).ToArray();
        string huge = PackFixtures.Edit(Authored(36), r => r["Cells"]![0]!["_nota"] = new string('n', 3_000_000));
        Assert.Contains(Over, PackFixtures.Refusal(huge, small));
    }

    /// <summary>Quem não declara <see cref="IPackBlock.ReadsMap"/> lê o mesmo com e sem o mapa. Um bloco novo que passe a olhar as células e esqueça de dizer cai aqui.</summary>
    [Fact]
    public void Only_the_blocks_that_say_so_read_the_authored_map()
    {
        var sandbox = JsonNode.Parse(PackFixtures.Sandbox)!.AsObject();
        Assert.True(LivingWorld.Simulation.Objects.HomeLifeLoader.Extend(sandbox).IsSuccess);
        foreach (var with in new[] { JsonNode.Parse(Authored(36))!.AsObject(), sandbox })
        {
            Assert.NotNull(with["Cells"]);
            var without = with.DeepClone().AsObject();
            without.Remove("Cells");
            foreach (var block in PackBlockRegistry.Default.Blocks.Where(b => with.ContainsKey(b.Id)))
            {
                string? read = PackProbe.Portrait(block.Read(with));
                Assert.Equal(block.Validate(with).IsSuccess, block.Validate(without).IsSuccess);
                if (block.ReadsMap) Assert.NotEqual(read, PackProbe.Portrait(block.Read(without)));
                else Assert.True(read == PackProbe.Portrait(block.Read(without)), $"{block.Id} lê Cells: declare ReadsMap");
            }
        }
    }

    /// <summary>#1371: quem diz que só lê a si mesmo lê o mesmo sozinho e no cenário inteiro, em todo período com os pacotes dele. Um loader que passe a olhar outro bloco cai aqui.</summary>
    [Fact]
    public void A_block_that_reads_only_itself_reads_the_same_alone()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(Path.Combine(Cities.SandboxFixtures.RepoRoot(), "scenarios", "periods"), "*.json").Order(StringComparer.Ordinal))
        {
            var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            var packs = (root[PeriodPacks.Key]?.AsArray() ?? []).Select(p => WorldPack.Parse(PackFixtures.Read("packs", (string)p!, "pack.json")).Value!).ToList();
            root.Remove(PeriodPacks.Key);
            var whole = JsonNode.Parse(WorldPackMerger.Sum(root.ToJsonString(), packs)!)!.AsObject();
            foreach (var block in PackBlockRegistry.Default.Blocks.Where(b => b.ReadsItself && whole.ContainsKey(b.Id)))
            {
                seen.Add(block.Id);
                var alone = new JsonObject { [block.Id] = whole[block.Id]!.DeepClone() };
                Assert.True(PackProbe.Portrait(block.Read(whole)) == PackProbe.Portrait(block.Read(alone)), $"{Path.GetFileName(file)}: {block.Id} lê outro bloco");
            }
        }

        Assert.Equal(["Extraordinary", "Presentation"], seen.Order(StringComparer.Ordinal));
    }
}
