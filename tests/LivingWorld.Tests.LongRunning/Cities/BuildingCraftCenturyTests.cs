using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#218: em duzentos anos a vila muda com o que inventa. Nenhuma casa tem uma técnica antes de alguém inventá-la numa obra, a parte das casas
/// com ela cresce com os anos, casa velha e nova convivem, e cada reforma é obra feita por gente e paga.</summary>
[Trait("Category", "Century")] // duas vilas × 200 anos: roda no --full diário
public class BuildingCraftCenturyTests
{
    private sealed class Crafts : IWorldEventSink
    {
        public List<WorldEvent> Improved { get; } = [];
        public Dictionary<long, WorldEvent> Done { get; } = [];

        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.BuildingImproved) Improved.Add(evt);
            else if (evt.Kind == WorldEventKind.BuildWorkDone) Done[evt.EventId] = evt;
        }
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    public void A_village_changes_its_houses_with_what_it_invents_and_the_old_ones_live_with_the_new(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        var seen = new Crafts();
        clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, seen);
        var parts = world.StreetRules.Crafts!.Parts;
        // por parte da casa, a cada dez anos: as casas habitadas que já têm um nível além do primeiro, e todas as habitadas
        var shares = parts.ToDictionary(p => p.Key, _ => new List<(int With, int All)>());
        for (int y = 1; y <= 200; y++)
        {
            clock.Run(world, world.Calendar.HoursPerYear);
            Assert.True(world.AliveNpcIndex.Alive.Count > 0, $"a vila acabou no ano {y}");
            if (y % 10 != 0) continue;
            var lived = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).Select(h => world.FindBuilding(h.Dwelling!.Value)!).Distinct().ToList();
            foreach (var part in parts) shares[part.Key].Add((lived.Count(b => (b.Fabric?.LevelOf(part.Key) ?? 0) > 0), lived.Count));
        }
        string all = string.Join("; ", shares.Select(s => $"{s.Key}: {string.Join(' ', s.Value.Select(v => $"{v.With}/{v.All}"))}"));
        Console.WriteLine($"semente {seed}: {all}; {seen.Improved.Count} obras de parte");

        // nenhuma técnica antes da obra que a inventou
        foreach (var kind in seen.Improved.GroupBy(e => (Part: e.Payload.Split('|')[2], Level: e.Payload.Split('|')[3])))
            Assert.True(kind.First().Payload.Split('|')[5] == "tentativa", $"{kind.Key} apareceu antes de ser inventada: {kind.First().Payload}");

        // a casa velha e a nova convivem, e a parte das casas com a técnica cresce
        var adopted = shares.Where(s => s.Value[^1].With > 0).ToList();
        Assert.True(adopted.Count > 0, "duzentos anos sem técnica nova: " + all);
        Assert.True(adopted.Exists(s => s.Value.Exists(v => v.With > 0 && v.With < v.All)), "nunca conviveram: " + all);
        Assert.True(adopted.Exists(s => s.Value[^1].With / (double)s.Value[^1].All > 2 * s.Value.First(v => v.With > 0).With / (double)s.Value.First(v => v.With > 0).All
            || s.Value[^1].With == s.Value[^1].All), "não se espalhou: " + all);

        // reforma é obra: tem quem a fez e, no conjunto, moeda paga a diaristas
        var renewals = seen.Improved.Where(e => e.Payload.Split('|')[5] == "reforma").ToList();
        Assert.True(renewals.Count > 0, "nenhuma casa velha foi refeita: " + all);
        long paid = 0;
        foreach (var renewal in renewals)
        {
            Assert.True(renewal.CauseEventId is { } id && seen.Done.TryGetValue(id, out var work), "reforma sem obra: " + renewal.Payload);
            var f = seen.Done[renewal.CauseEventId!.Value].Payload.Split('|');
            Assert.True(long.Parse(f[6]) + long.Parse(f[7]) > 0, "obra que ninguém fez: " + string.Join('|', f));
            paid += long.Parse(f[8]);
        }
        Assert.True(paid > 0, "nenhum diarista foi pago");
    }
}
