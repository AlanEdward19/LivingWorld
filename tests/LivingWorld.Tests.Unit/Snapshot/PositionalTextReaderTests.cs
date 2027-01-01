using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>#1303: o bloco lido direto para o texto é a mesma árvore, e abrir um mundo já não monta centenas de megabytes para jogar fora.</summary>
public class PositionalTextReaderTests
{
    private static string Text(byte[] body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WorldJsonCapture.WriterOptions)) PositionalTreeCodec.WriteText(body, writer);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string TreeText(byte[] body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WorldJsonCapture.WriterOptions)) PositionalTreeCodec.Decode(body)!.WriteTo(writer);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    [Theory]
    [InlineData("""[{"a":1},{"a":18446744073709551615}]""")]
    [InlineData("""[{"a":1,"b":null},{"a":0.5,"b":2},{"a":3,"b":true}]""")]
    [InlineData("""[{"p":{"x":1,"y":{"z":"s"}}},{"p":{"x":2,"y":{"z":"t"}}}]""")]
    [InlineData("""[{"p":{"x":1}},{"p":{"y":1}},{"p":{"x":1,"y":2}}]""")]
    [InlineData("""[{},{}]""")]
    [InlineData("""[{"a\"b":"c\"d\n<é>"},{"a\"b":"é😀"}]""")]
    [InlineData("""{"t":[{"r":[{"k":5},{"k":6}],"e":[]},{"r":[{"k":7}],"e":[1,2]}],"u":[{"k":1}]}""")]
    [InlineData("""[[0,9223372036854775807,-5],[3],[],[1,-9223372036854775808,7,8]]""")]
    [InlineData("""[[[1,2],[3,4]],[[5],[6,7]]]""")]
    [InlineData("""[{"r":[[1,2],[3]],"s":"x","t":[{"a":1.5},{"a":2}]},{"r":[[4],[5,6]],"s":"y","t":[{"a":3},{"a":-1e300}]}]""")]
    public void Text_is_the_tree_in_every_form_of_the_codec(string json)
    {
        var tree = JsonNode.Parse(json)!;
        foreach (byte[] body in new[] { PositionalTreeCodec.Encode(tree), SnapshotWriteReference.Encode(tree, columns: false) })
        {
            Assert.Equal(TreeText(body), Text(body));
            Assert.True(JsonNode.DeepEquals(tree, JsonNode.Parse(Text(body))));
        }
    }

    [Fact]
    public void World_and_diff_read_the_same_and_allocate_a_fraction_of_the_tree()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 3, initialPopulation: 200);
        clock.Run(world, 24 * 20);
        byte[] full = PositionalSnapshot.EncodeFull(world, out var chain);
        clock.Run(world, 24 * 5);
        byte[] delta = PositionalSnapshot.EncodeDelta(world, chain);
        foreach (byte[] block in new[] { full, delta }) Assert.Equal(TreeText(PositionalSnapshot.Body(block)), Text(PositionalSnapshot.Body(block)));
        string hash = WorldSnapshot.CanonicalHash(world);

        long tree = Allocated(() => WorldSnapshot.FromNode(PositionalSnapshot.ReadTree(delta, 1, _ => full)));
        long text = Allocated(() => Assert.Equal(hash, WorldSnapshot.CanonicalHash(PositionalSnapshot.Decode(delta, 1, 1, _ => full, out _))));
        Assert.True(text * 2 < tree, $"direto {text / 1e6:F1} MB, pela árvore {tree / 1e6:F1} MB");
    }

    private static long Allocated(Action open)
    {
        open(); // a primeira vez aluga os blocos que as outras reaproveitam
        long before = GC.GetAllocatedBytesForCurrentThread();
        open();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>A base de onde a próxima gravação continua é a do que está no disco, e não a da árvore já mexida pelo diff.</summary>
    [Fact]
    public void Chain_continues_from_the_block_on_disk()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 4, initialPopulation: 30);
        clock.Run(world, 24 * 10);
        long at = world.CurrentDate.TotalHours;
        byte[] full = PositionalSnapshot.EncodeFull(world, out var chain);
        clock.Run(world, 24 * 5);
        byte[] delta = PositionalSnapshot.EncodeDelta(world, chain);
        var back = PositionalSnapshot.Decode(delta, world.CurrentDate.TotalHours, at, _ => full, out var reopened);
        clock.Run(world, 24);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(back, 24);
        byte[] next = PositionalSnapshot.EncodeDelta(back, reopened);
        Assert.Equal(WorldSnapshot.CanonicalHash(back), WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeDelta(next, full)));
    }
}
