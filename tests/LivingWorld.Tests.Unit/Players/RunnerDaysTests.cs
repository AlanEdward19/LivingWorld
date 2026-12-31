using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1383: velocistas criados pelo jogador e soltos vivem alguns dias em mundos novos, no relógio de quem joga: saem de casa, correm até o trabalho, comem e voltam. A conta
/// da corrida de quem viaja já se chamou em círculo (o frio pedia onde ele estava, e onde ele estava pedia a corrida) e derrubava o servidor.</summary>
public class RunnerDaysTests
{
    private const int StepMs = 30_000;

    [Theory]
    [InlineData("sandbox-casal")]
    [InlineData("bairro")]
    [InlineData("medieval")]
    public void Runners_left_alone_go_out_and_come_back_for_days(string period)
    {
        var root = JsonNode.Parse(PackFixtures.Read("periods", period + ".json"))!.AsObject();
        root["Extraordinary"] = JsonNode.Parse($$"""{ "Enabled": true, "Descriptors": [{{Power("corredor", "\"movement.sprint:24\"", mode: "Passive")}}] }""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        Assert.NotNull(world.Players.Fast);
        var sink = new PlayerAbsenceTests.AllEvents();
        var clock = new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, sink);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var adults = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 18 and < 50).OrderBy(n => n.Employer is null).ThenBy(n => n.Id.Value).ToList();
        var runners = adults.Take(4).ToList();
        foreach (var npc in runners) Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, npc.Id, "corredor").IsSuccess);

        int fast = 0, back = 0, worked = 0;
        var ate = new HashSet<long>();
        var stocked = new HashSet<long>(); // quem teve comida em casa: sem ninguém assim, o critério da fome não provaria nada
        var fed = new Dictionary<long, double>(); // a saciedade no passo anterior: só comer a faz subir
        var starving = new Dictionary<long, long>(); // desde quando (ms) está com fome extrema tendo comida em casa
        var starved = new SortedSet<string>(StringComparer.Ordinal);
        var (away, atWork) = (new HashSet<long>(), new HashSet<long>());
        for (long end = world.CurrentDate.TotalMilliseconds + 3 * 24 * 3_600_000L; world.CurrentDate.TotalMilliseconds < end;)
        {
            clock.Tick(world, StepMs);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in adults) // velocista ou gente comum: ninguém com comida em casa passa mais de 2 h com fome abaixo de 10 (100 = saciado)
            {
                bool food = !world.EconomyRules.Enabled // sem economia não há despensa: a comida está sempre ao alcance
                    || npc.Household is { } id && world.FindHousehold(id) is { } house && world.EconomyRules.FoodIn(house.Stock) > 0;
                double sated = npc.HungerNeed.ValueAtMs(now);
                if (npc.IsAlive && food) stocked.Add(npc.Id.Value);
                if (npc.IsAlive && fed.TryGetValue(npc.Id.Value, out double before) && sated > before + 1) ate.Add(npc.Id.Value);
                fed[npc.Id.Value] = sated;
                if (!npc.IsAlive || !food || npc.HungerNeed.ValueAtMs(now) >= 10) starving.Remove(npc.Id.Value);
                else if (starving.TryAdd(npc.Id.Value, now) || now - starving[npc.Id.Value] <= 2 * 3_600_000L) continue;
                else starved.Add($"{(runners.Contains(npc) ? "velocista" : "comum")} {npc.Name} ({npc.Id.Value})");
            }
            foreach (var npc in runners.Where(n => n.IsAlive))
            {
                PlayerGround.PoseOf(world, npc); // o que a tela lê a cada quadro
                HighSpeed.HoldOf(world, npc);
                if (npc.CurrentAction == ActionType.Travel && HighSpeed.MpsOf(world, npc) > world.Players.RunMaxMps) fast++;
                bool home = npc.Interior?.Building is { } inside && HomeLife.HomeOf(world, npc)?.Id == inside;
                if (npc.CurrentAction != ActionType.Work && world.Careers?.JobOf(npc.Id.Value) is not { ReturnMs: > 0 }) atWork.Remove(npc.Id.Value);
                else if (!home && atWork.Add(npc.Id.Value)) worked++;
                if (!home) away.Add(npc.Id.Value);
                else if (away.Remove(npc.Id.Value)) back++;
            }
        }

        Assert.True(fast > 0, "ninguém correu numa viagem");
        Assert.True(worked > 0, "ninguém chegou ao trabalho");
        Assert.True(stocked.Count > 0, "ninguém teve comida em casa: o critério da fome não olhou ninguém");
        Assert.True(runners.All(n => !n.IsAlive || ate.Contains(n.Id.Value)), "velocista vivo que não comeu em três dias: " + string.Join(", ", runners.Where(n => n.IsAlive && !ate.Contains(n.Id.Value)).Select(n => n.Name)));
        Assert.True(starved.Count == 0, "com fome e comida em casa: " + string.Join(", ", starved));
        Assert.True(back >= 3, $"voltaram para casa {back} vezes");
    }
}
