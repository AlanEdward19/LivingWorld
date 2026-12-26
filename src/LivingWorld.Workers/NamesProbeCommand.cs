using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>#61, o cenário pareado da emergência: <c>names-probe &lt;seed&gt; &lt;anos&gt; [on|off|unnamed|labels|creedless]</c>. Um mundo em que se inventa muito (gatilho
/// baixo, mapa de região) com ofícios, técnicas, designs, limiar de novidade, cultura com ideologias e nomes ligados. <c>off</c>: sem nada disso. <c>unnamed</c>: tudo menos os
/// nomes. <c>labels</c>: tudo, e todo mês alguém escreve o rótulo de cada nome dado, como a LLM faria. <c>creedless</c>: tudo menos as
/// ideologias.</summary>
public static class NamesProbeCommand
{
    private static readonly InventionRules Eager = InventionRules.Default with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30 };

    public static WorldState Simulate(ulong seed, int years, string arm)
    {
        bool on = arm != "off";
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: Eager,
            emergenceRules: on ? EmergenceRules.Mobility with { PressureTravelTicks = 2 } : null);
        world.ActiveCities().First().DepositStock(new(4), 5000);
        if (on)
        {
            world.UseTrades(null, new EmergentTradeRules { MinMonths = 24 });
            world.UseCultures(CultureRules.Medieval with { Ideologies = arm == "creedless" ? null : new IdeologyRules { FoundingPerYear = 1 } });
            world.UseEmergentNames(arm == "unnamed" ? null : new EmergentNameRules(), new NoveltyRules());
        }
        for (int month = 0; month < years * 12; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            if (arm != "labels") continue;
            foreach (var given in world.Denominations?.Items ?? [])
                world.WriteLabel(given.LabelKey, new NameLabel($"Nome {given.Token}", "probe"));
        }
        return world;
    }

    /// <summary>Hash canônico, os ids do que nasceu na ordem em que ganhou nome, quantos designs e quantos deles são variação, quantos rótulos, e cada
    /// ideologia com o que prega e quantos já a seguiram.</summary>
    public static string Digest(ulong seed, int years, string arm)
    {
        var world = Simulate(seed, years, arm);
        var born = world.Invention?.Designs.Select(d => d.Id) ?? [];
        return string.Join(';', WorldSnapshot.CanonicalHash(world), string.Join(' ', (world.Denominations?.Items ?? []).Select(d => $"{d.Entity}@{d.Culture}")),
            string.Join(' ', born), world.Invention?.Variations?.Count ?? 0, world.NameLabels?.Count ?? 0,
            string.Join(' ', (world.Cultures?.Ideologies ?? []).Select(i => $"{i.Id}@{i.Founder}:{string.Join(',', i.Axes.Zip(i.Values, (a, v) => $"{a}={v}"))}x{i.Ever}")));
    }
}
