using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Naming;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Emergence;

/// <summary>#61, o cenário pareado: o mesmo mundo por 10 anos com e sem emergência, com e sem nomes, e com alguém escrevendo os rótulos como a LLM faria.</summary>
public class EmergentNamesTests
{
    private const int Years = 10;

    [Fact]
    public void Two_processes_agree_labels_change_nothing_and_each_switch_changes_the_world()
    {
        string[] arms = ["on", "on", "labels", "unnamed", "off", "creedless"];
        var runs = new string[arms.Length][];
        Parallel.For(0, arms.Length, new ParallelOptions { MaxDegreeOfParallelism = ParallelSeeds.Degree },
            i => runs[i] = WorkersProcess.RunDigest($"names-probe 1 {Years} {arms[i]}").Split(';'));
        var (on, again, labels, unnamed, off, creedless) = (runs[0], runs[1], runs[2], runs[3], runs[4], runs[5]);

        Assert.Equal(on, again); // hash, ids do que nasceu e a ordem dos nomes
        Assert.NotEqual("", on[1]);
        Assert.Contains("design:", on[1], StringComparison.Ordinal);
        Assert.NotEqual("0", on[3]);
        Assert.Equal("0", on[4]);

        Assert.NotEqual("0", labels[4]);
        Assert.Equal(on[..4], labels[..4]); // rótulo em tudo, mundo igual

        Assert.DoesNotContain("design:", unnamed[1], StringComparison.Ordinal); // o ofício tem nome próprio (#96), com ou sem o bloco
        Assert.NotEqual("", unnamed[2]); // sem nome nenhum, tudo nasce
        Assert.NotEqual(on[0], unnamed[0]);
        Assert.Equal("", off[1]);
        Assert.NotEqual(unnamed[0], off[0]);

        Assert.NotEqual("", on[5]); // ao menos uma ideologia nasceu sozinha em dez anos, a mesma nos dois processos
        Assert.Contains("ideology:", on[1], StringComparison.Ordinal);
        Assert.Equal(on[5], labels[5]);
        Assert.Equal("", creedless[5]);
        Assert.NotEqual(on[0], creedless[0]);
    }

    /// <summary>#1339: ninguém mais sorteia técnica; a cidade a aprende na primeira obra (cavar, calçar, erguer, passar o rio), e o mapa de região do teste de cima não tem rua.
    /// Numa vila do menu, inteira, cada uma que nasce ganha nome no povo que a fez na hora em que nasceu, e o mesmo mundo dá os mesmos nomes. Medido: poço no segundo ano e
    /// calçamento no terceiro.</summary>
    [Fact]
    public void Every_technique_a_whole_village_learns_is_named_in_the_hour_it_is_born()
    {
        string[] runs = new string[2];
        Parallel.For(0, runs.Length, i =>
        {
            var (world, clock) = MenuWorlds.Load("vila-pequena", 1);
            world.UseEmergentNames(new EmergentNameRules(), new NoveltyRules());
            clock.Run(world, 5 * world.Calendar.HoursPerYear);
            Assert.True(world.Technologies.Count >= 2, $"nasceram {world.Technologies.Count}");
            foreach (var born in world.Technologies.Where(t => t.VariationOfKey is null))
                Assert.Equal(born.DiscoveredAtTick, world.Denominations!.Find(Denominating.OfTechnology(born.Category, born.Vector.Key), born.Culture.Id)?.Tick);
            runs[i] = string.Join(' ', world.Denominations!.Items.Select(d => $"{d.Entity}@{d.Culture}={d.Token}")) + WorldSnapshot.CanonicalHash(world);
        });
        Assert.Equal(runs[0], runs[1]);
    }
}
