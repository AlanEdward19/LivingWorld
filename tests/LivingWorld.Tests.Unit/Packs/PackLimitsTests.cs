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
}
