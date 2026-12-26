using System.Text.Json.Nodes;
using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Integration.Multiverse.Incursions;

/// <summary>#691: a reta final. O mundo parado é montado dias antes do prazo e fica montado: menos trabalho na véspera, e a história de sempre.</summary>
public class LeadDaysTests
{
    private const long DayMs = MultiverseHost.DayMs;

    /// <summary>O mundo inteiro, menos o próprio dado que as duas corridas têm de diferente.</summary>
    private static string Whole(WorldState world)
    {
        var node = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        var debt = node["Multiverse"]!["Rules"]!["Incursions"]!["Debt"]!.AsObject();
        Assert.True(debt.Remove("LeadDays"));
        return node.ToJsonString();
    }

    private static void Same(string expected, string got, string what)
    {
        int at = 0;
        while (at < expected.Length && at < got.Length && expected[at] == got[at]) at++;
        Assert.True(expected == got, $"{what}: difere em {at}: …{expected[Math.Max(0, at - 120)..Math.Min(expected.Length, at + 80)]}… e …{got[Math.Max(0, at - 120)..Math.Min(got.Length, at + 80)]}…");
    }

    /// <summary>A fatia montada na hora e a montada antes dão os mesmos dois universos no dia do prazo e dias depois, com gente passando pela fenda, em qualquer ritmo, e fechando no meio de
    /// uma fatia da reta final.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public void Both_universes_are_the_same_with_the_old_slice_and_with_the_new_one(bool walked)
    {
        (List<string> Worlds, List<int> Slices) Tell(int lead, bool paced = false, bool restart = false)
        {
            string directory = Directory.CreateTempSubdirectory("lw-reta-").FullName;
            var rules = IncursionHostTests.With(IncursionHostTests.Short with
            {
                Stages = [.. IncursionHostTests.Short.Stages.Select(s => s with { CrossPerDay = walked ? 1 : 0 })],
                Debt = new() { LeadDays = lead },
            });
            var host = new MultiverseHost(directory, rules, population: 24);
            try
            {
                host.Live(3);
                var home = host.Library.CurrentId;
                var line = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
                host.Enter(line);
                host.Enter(home);
                host.Live(12);
                var started = host.Service.StartIncursion(new StartIncursionRequest(line, Force: 0.3));
                Assert.True(started.Ok, started.Error);
                Assert.True(host.Service.MendIncursion(started.Value!.Id, 0.05).Ok);
                long deadline = started.Value.DeadlineMs;
                var slices = new List<int>();
                long before = host.View(line).SimulatedToMs;
                while (host.World.CurrentDate.TotalMilliseconds < deadline)
                {
                    if (restart && deadline - host.World.CurrentDate.TotalMilliseconds == 3 * DayMs)
                    {
                        host.LiveWaiting(0, hours: 5, paced: paced);
                        host.Library.Save(host.World);
                        host.Dispose(); // sem se despedir: a fatia desta virada pode estar no meio
                        host = new MultiverseHost(directory, rules, population: 24);
                        while (host.World.CurrentDate.TotalHours % MultiverseHost.Day != 0) host.LiveWaiting(0, hours: 1, paced: paced);
                    }
                    else host.LiveWaiting(1, paced: paced);
                    host.Library.Settling!();
                    slices.Add((int)((host.View(line).SimulatedToMs - before) / DayMs));
                    before = host.View(line).SimulatedToMs;
                }
                var end = Assert.Single(host.Service.Incursions());
                Assert.Equal(deadline, end.EndedMs);
                Assert.Null(host.View(line).Ended);
                Assert.Equal(host.View(line).NowMs, host.View(line).SimulatedToMs);
                var worlds = new List<string> { Whole(host.World), Whole(RestoredWorld.Of(host.Library.ReadBlocks(line)!).World) };
                host.LiveWaiting(3, paced: paced);
                worlds.Add(Whole(host.World));
                host.Enter(line);
                worlds.Add(Whole(host.World));
                return (worlds, slices);
            }
            finally
            {
                host.Dispose();
                Directory.Delete(directory, recursive: true);
            }
        }

        var (old, eve) = Tell(lead: 1);
        var (now, spread) = Tell(lead: 4);
        Assert.Equal(eve, spread); // cada dia vive o mesmo
        string[] names = ["o aberto no prazo", "o outro no prazo", "o aberto três dias depois", "o outro três dias depois"];
        for (int i = 0; i < names.Length; i++) Same(old[i], now[i], names[i]);
        foreach (var (worlds, how) in new[] { (Tell(lead: 4, paced: true).Worlds, "devagar"), (Tell(lead: 4, restart: true).Worlds, "reaberto"), (Tell(lead: 1, restart: true).Worlds, "antiga, reaberta") })
            for (int i = 0; i < names.Length; i++) Same(old[i], worlds[i], $"{how}, {names[i]}");
    }

    /// <summary>O fim pedido monta o outro mundo já, sem viver nada nele; ele fica montado até o fim, e sai da memória quando ninguém mais precisa dele.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Other_world_is_mounted_days_before_and_let_go_after_the_end()
    {
        var rules = IncursionHostTests.With(IncursionHostTests.Short with { Debt = new() { LeadDays = 3 } });
        using var host = new MultiverseHost(rules: rules, population: 16);
        host.Live(3);
        var line = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        host.Live(3);
        var id = host.Service.StartIncursion(new StartIncursionRequest(line)).Value!.Id;
        host.LiveWaiting(0, hours: 14);
        var asked = host.Service.EndIncursion(id, "cicatriz");
        Assert.True(asked.Ok, asked.Error);
        Assert.Equal((host.World.CurrentDate.TotalMilliseconds + 3 * DayMs + 10L * WorldMillis.PerHour, 4L), (asked.Value!.DeadlineMs, asked.Value.DaysLeft)); // a tela lê o prazo daqui: três dias e o resto de hoje
        long lived = host.View(line).SimulatedToMs;
        host.Service.Remove(Guid.NewGuid()); // um pedido qualquer espera o que corre ao lado
        Assert.Equal((line, lived), (Assert.Single(host.Service.Mounted).Id, host.View(line).SimulatedToMs));
        host.LiveWaiting(2);
        host.Service.Remove(Guid.NewGuid());
        Assert.Equal(line, Assert.Single(host.Service.Mounted).Id);
        host.LiveWaiting(3);
        host.Service.Remove(Guid.NewGuid());
        Assert.NotNull(Assert.Single(host.Service.Incursions()).EndedMs);
        Assert.Empty(host.Service.Mounted);
    }
}
