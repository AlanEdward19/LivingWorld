using System.Text.Json;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Extraordinary.Systems;

/// <summary>#765: o que os poderes custam na hora em que ninguém os usa. Conta bytes e regravações, nunca relógio: mundo ligado sem portador e
/// portador em que nada mudou não alocam; e pular o portador parado dá o mesmo estado que refazê-lo do zero.</summary>
public sealed class PowerIdleCostTests
{
    private static readonly string[] Held = ["aura", "ciclo", "diurno", "etapas", "noturno", "sono"];

    private static PowerDescriptor Power(string id, string mode = "Triggered", string effect = "npc.health:1", string? when = null) =>
        new(id, "teste", [effect], mode, [], "Guaranteed", [], [], [], [], ManifestationCondition: when);

    /// <summary>Um poder de cada condição e efeito contínuo, mais um passivo e um de fauna que ninguém tem.</summary>
    private static ExtraordinaryScenarioData Powers() => new(true,
    [
        Power("noturno", when: "world:is-night") with { Appearance = new(1.2, "cinza", "sombra"), SenescenceRateMultiplier = 0.5 },
        Power("diurno", when: "world:hour-range: 6 - 18") with { Appearance = new(1.5, "azul", "luz") },
        Power("aura") with { SenescenceRateMultiplier = 0.9 },
        Power("ciclo", when: "world:tick-cycle:48:6:10") with { NeedSubstitution = new("hunger", new ResourceType(9), 2) },
        Power("etapas") with { Stages = [new PowerEvolutionStage(10, null, ["npc.health:5"])] },
        Power("sono", when: "carrier:action:sleep"),
        Power("passivo", mode: "Passive"),
        Power("fera", effect: "fauna.dominate:3"),
    ]);

    private static ISimulationSystem[] Systems() =>
    [
        new ExtraordinaryStateSystem(), new ExtraordinaryPowerStageSystem(), new ExtraordinaryPassiveTickSystem(),
        new DimensionPortalSystem(), new FaunaDominateSystem(), new FloraGrowthSystem(), new PowerRealtimeSystem(),
    ];

    /// <summary>Mundo com <paramref name="carriers"/> portadores: o primeiro tem todos os poderes de <see cref="Held"/>, os outros um cada.</summary>
    private static WorldState World(int carriers)
    {
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, 42, ScenarioRunner.DefaultMap(42), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, extraordinary: Powers());
        for (int i = 0; i < Math.Max(5, carriers); i++)
        {
            var npc = PowerInheritanceNatalityTests.BornAdult(new NpcId(i + 1), i % 2 == 0 ? Sex.Female : Sex.Male, 0);
            world.AddNpc(npc);
            if (i < carriers)
                world.UpsertExtraordinaryCarrier(ExtraordinaryStateSystem.Resolve(world, npc, i == 0 ? Held : [Held[i % Held.Length]]));
        }
        return world;
    }

    /// <summary>Bytes de 200 passadas dos sistemas de poder na mesma hora, em regime. O código ainda não otimizado pelo JIT aloca umas poucas caixas, e a
    /// promoção corre em segundo plano: mede em blocos até um sair limpo. Custo de verdade está em todo bloco, então nenhum sai e o último é devolvido.</summary>
    private static long BytesOfIdleHours(WorldState world)
    {
        var systems = Systems();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        return BytesOf(() =>
        {
            foreach (var system in systems) system.Tick(world, ctx);
        });
    }

    private static long BytesOf(Action hour)
    {
        long bytes = 0;
        for (int block = 0; block < 50; block++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) hour();
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (bytes == 0) break;
        }
        return bytes;
    }

    [Fact]
    public void Powers_on_with_no_carrier_allocate_nothing_in_the_hour()
    {
        Assert.Equal(0, BytesOfIdleHours(World(carriers: 0)));
    }

    [Fact]
    public void Carriers_in_whom_nothing_changed_allocate_nothing_in_the_hour()
    {
        Assert.Equal(0, BytesOfIdleHours(World(carriers: 40)));
    }

    /// <summary>Quem faz a flora andar pergunta por estes dois toda hora: um poder de flora que não age agora não monta consulta para ninguém.</summary>
    [Fact]
    public void A_resting_flora_power_allocates_nothing_when_the_flora_asks_for_it()
    {
        var world = World(carriers: 40);
        world.Extraordinary.EnsureDescriptor(Power("verde", effect: "flora.growth-rate:3", when: "world:tick-cycle:48:47:1"));
        world.UpsertExtraordinaryCarrier(ExtraordinaryStateSystem.Resolve(world, world.Npcs[1], ["aura", "verde"]));
        bool asked = false, acts = false;

        long bytes = BytesOf(() =>
        {
            asked = FloraMechanic.PowersCanTouchFlora(world);
            acts = FloraMechanic.ActiveSources(world) is not null;
        });

        Assert.Equal((0L, true, false), (bytes, asked, acts));
    }

    [Fact]
    public void A_carrier_in_whom_nothing_changed_is_not_rewritten()
    {
        var world = World(carriers: 12);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        foreach (var system in Systems()) system.Tick(world, ctx);
        var settled = world.ExtraordinaryCarriers.ToList();

        foreach (var system in Systems()) system.Tick(world, ctx);

        Assert.Equal(12, settled.Where((state, i) => ReferenceEquals(state, world.ExtraordinaryCarriers[i])).Count());
    }

    [Fact]
    public void Skipping_the_settled_carrier_leaves_the_same_state_as_resolving_it_again_every_hour()
    {
        var world = World(carriers: 12);
        var clock = new WorldClock(Systems());
        var wrong = new List<string>();
        var seen = new HashSet<string>();
        for (int hour = 0; hour < 96; hour++)
        {
            clock.Run(world, 1);
            foreach (var (state, npc) in world.LivingCarriers())
            {
                string kept = JsonSerializer.Serialize(state);
                seen.Add(kept);
                if (kept != JsonSerializer.Serialize(ExtraordinaryStateSystem.Resolve(world, npc, state.PowerIds)))
                    wrong.Add($"hora {hour}, npc {npc.Id.Value}");
            }
        }

        Assert.True(seen.Count > 12, "nenhum portador mudou de estado: o teste não exercitou as condições");
        Assert.Empty(wrong);
    }

    [Fact]
    public void Ids_out_of_order_are_still_rewritten_in_order()
    {
        var world = World(carriers: 1);
        var state = world.ExtraordinaryCarriers[0];
        world.UpsertExtraordinaryCarrier(state with { PowerIds = state.PowerIds.Reverse().ToList() });

        new ExtraordinaryStateSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));

        Assert.Equal(Held, world.ExtraordinaryCarriers[0].PowerIds);
    }

    [Theory]
    [InlineData("world:hour-range:0-23", true)]
    [InlineData("world:hour-range: 0 - 23 ", true)]
    [InlineData("world:hour-range:0", false)]
    [InlineData("world:hour-range:0-12-23", false)]
    [InlineData("world:hour-range:0-24", false)]
    [InlineData("world:tick-cycle:24:0:24", true)]
    [InlineData("world:tick-cycle: 24 : 0 : 24 ", true)]
    [InlineData("world:tick-cycle:24:0", false)]
    [InlineData("world:tick-cycle:24:0:24:1", false)]
    [InlineData("world:tick-cycle:0:0:1", false)]
    [InlineData("carrier:action:nada", false)]
    public void Condition_text_is_read_in_place_with_the_same_rules(string condition, bool met)
    {
        var world = World(carriers: 0);

        Assert.Equal(met, ExtraordinaryManifestationCondition.IsMet(condition, world, world.Npcs[0]));
    }
}
