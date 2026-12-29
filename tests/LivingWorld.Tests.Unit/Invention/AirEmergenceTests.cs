using System.Globalization;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#178: o que nasce para ir pelo ar, no mapa de região e no mundo "ansioso" de <see cref="InventionWorldTests"/>. Nada escrito à mão:
/// a maioria das provas falha, o que voa carrega pouco, e todo design aprovado passa numa conta refeita aqui em ponto flutuante.</summary>
[Trait("Category", "Scenario")]
public class AirEmergenceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Seeds = 20, Years = 10;
    private static readonly InventionRules Rules = InventionWorldTests.Eager with { Air = new AirRules() };

    private sealed record Seen(ulong Seed, IReadOnlyList<Design> Designs, long Ideas, long Attempts, long Failures, long Inventions, long Aboard, string Hash, string Line);

    private static Seen Run(ulong seed, InventionRules rules, int years = Years, bool village = false)
    {
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: rules, costWeights: village ? null : ScenarioRunner.RegionalCostWeights);
        clock.Run(world, years * world.Calendar.HoursPerYear);
        var t = world.InventionTally;
        var ledger = world.Invention!;
        return new Seen(seed, ledger.Designs.Where(d => ledger.FunctionOf(d.Id) == LivingWorld.Simulation.Invention.AirInvention.Function).ToList(), t.AirIdeas, t.AirAttempts, t.AirPrototypeFailures, t.AirInventions,
            t.AirAboardDesigns, WorldSnapshot.CanonicalHash(world), string.Create(CultureInfo.InvariantCulture,
                $"seed={seed} ideias={t.AirIdeas} descartadas={t.AirIdeasDiscarded} provas={t.AirAttempts} falhas={t.AirPrototypeFailures} (quebrou={t.AirBroke} pesado={t.AirTooHeavy} pequeno={t.AirTooSmall}) invencoes={t.AirInventions} gente={t.AirAboardDesigns} linha={t.AirLineTrips} bordo={t.AirAboardTrips} quedas={t.AirFalls} mortes={t.AirDeaths} vivos={world.Npcs.Count(n => n.IsAlive)}"));
    }

    private static readonly Lazy<Seen[]> Runs = new(() =>
    {
        var seen = new Seen[Seeds];
        Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => seen[i] = Run((ulong)i + 1, Rules));
        return seen;
    });

    [Fact]
    public void Most_trials_fail_and_what_flies_carries_little()
    {
        foreach (var r in Runs.Value)
        {
            output.WriteLine(r.Line);
            foreach (var d in r.Designs)
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {d.Origin} carga={Payload(d)}g {PhysicsEvaluator.Fly(d.Parts, Rules, Rules.AllMaterials)} {string.Join(" ", d.Parts.Select(x => $"{x.Shape}/{x.Material}/{x.LengthMm}x{x.WidthMm}x{x.HeightMm}w{x.WallMm}"))}"));
        }
        long attempts = Runs.Value.Sum(r => r.Attempts), failures = Runs.Value.Sum(r => r.Failures);

        Assert.True(Runs.Value.Count(r => r.Inventions > 0) >= 3, "poucas seeds inventaram algo que voa");
        Assert.True(failures * 2 > attempts, $"falharam {failures} de {attempts}");
        Assert.All(Runs.Value.SelectMany(r => r.Designs), d => Assert.True(Payload(d) < 65_000, Design.Encode(d.Parts)));
    }

    private static long Payload(Design d) => PhysicsEvaluator.Fly(d.Parts, Rules, Rules.AllMaterials) is var f ? Math.Max(f.LineG(Rules.Air!, Rules.Air!.WindMmS), f.FreeG(Rules.Air!, 0)) : 0;

    [Fact]
    public void Every_design_that_flies_passes_the_physics_done_again_by_hand()
    {
        var designs = Runs.Value.SelectMany(r => r.Designs).ToList();
        Assert.NotEmpty(designs);
        Assert.All(designs, d => Assert.True(FlightByHand.Lifts(d.Parts, Rules), Design.Encode(d.Parts)));
    }

    [Fact]
    public void Two_seeds_do_not_fly_the_same_things_and_one_seed_repeats_itself()
    {
        var again = Run(2, Rules);
        Assert.Equal(Runs.Value[1].Hash, again.Hash);
        Assert.Equal(Runs.Value[1].Designs.Select(d => d.Id), again.Designs.Select(d => d.Id));
        var sets = Runs.Value.Where(r => r.Designs.Count > 0).Select(r => r.Designs.Select(d => d.Id).ToHashSet()).ToList();
        for (int i = 1; i < sets.Count; i++) Assert.Empty(sets[i].Intersect(sets[i - 1]));
    }

    [Fact]
    public void Where_the_water_costs_seconds_nobody_tries_the_air()
    {
        var village = Run(1, Rules, years: 4, village: true);
        Assert.Equal((0L, 0L), (village.Ideas, village.Attempts));
    }
}

/// <summary>A conta do voo refeita em ponto flutuante, sem usar nada da sonda.</summary>
internal static class FlightByHand
{
    internal static bool Lifts(IReadOnlyList<DesignPart> parts, InventionRules rules)
    {
        var air = rules.Air!;
        double mass = 0, area = 0, gas = 0, skin = 0;
        foreach (var p in parts)
        {
            var m = rules.AllMaterials.First(x => x.Id == p.Material);
            double l = p.LengthMm / 1000.0, w = p.WidthMm / 1000.0, h = p.HeightMm / 1000.0, t = 2 * p.WallMm / 1000.0;
            double Tube(double d, double length) => Math.PI / 4 * d * d * length;
            double Ball(double d) => Math.PI / 6 * d * d * d;
            double outer = p.Shape switch
            {
                PartShape.Box => l * w * h,
                PartShape.Sphere => Ball(l),
                PartShape.Capsule => Tube(w, Math.Max(0, l - w)) + Ball(w),
                _ => Tube(w, l),
            };
            double inner = p.WallMm == 0 ? 0 : p.Shape switch
            {
                PartShape.Box => (l - t) * (w - t) * (h - t / 2), // aberta de um lado
                PartShape.Sphere => Ball(l - t),
                PartShape.Capsule => Tube(w - t, Math.Max(0, l - w)) + Ball(w - t),
                _ => Tube(w - t, Math.Max(0, l - t)),
            };
            mass += (outer - inner) * m.DensityKgM3;
            double surface = p.Shape == PartShape.Box ? 2 * (l * w + l * h + w * h) : p.Shape == PartShape.Sphere ? Math.PI * l * l : Math.PI * l * w + Math.PI / 2 * w * w;
            if (p.Coating > 0) mass += surface * rules.CoatingMm / 1000.0 * rules.AllMaterials.First(x => x.Id == p.Coating).DensityKgM3;
            if (p.WallMm > 0) { gas += inner; skin += surface; }
            else if (p.Shape == PartShape.Box && h * air.PanelThinness <= Math.Min(l, w) + 1e-9) area += l * w;
        }
        double rho = air.DensityGM3 / 1000.0, v = air.WindMmS / 1000.0;
        double wind = 0.5 * rho * v * v * air.LiftPm / 1000.0 * area / 9.80665;
        double hot = gas * rho * air.FireHeatK / (air.AmbientK + air.FireHeatK);
        double fuel = skin * air.LossWm2K * air.FireHeatK * air.MinFireMinutes * 60 / (air.FuelKJPerKg * 1000.0 * air.FuelEfficiencyPm / 1000.0);
        return wind > mass * 0.98 || hot > (mass + fuel) * 0.98;
    }
}
