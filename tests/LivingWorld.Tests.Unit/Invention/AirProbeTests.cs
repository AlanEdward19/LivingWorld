using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#178: a sonda de ar conferida com contas de mão em ponto flutuante, e a física decidindo o que voa.</summary>
public class AirProbeTests
{
    internal static readonly InventionRules Rules = InventionRules.Default with { Air = new AirRules() };
    private static readonly AirRules Air = Rules.Air!;

    private static DesignPart Sheet(int side, int material = 6) =>
        new(PartShape.Box, (short)side, (short)side, 1, 0, (short)material, 0, JointKind.Fixed, -1, 0, 0, 0);

    private static DesignPart Rod(int length, int thick, bool across, int material = 1) => across
        ? new(PartShape.Box, (short)thick, (short)length, (short)thick, 0, (short)material, 0, JointKind.Fixed, 0, 0, 0, 1)
        : new(PartShape.Box, (short)length, (short)thick, (short)thick, 0, (short)material, 0, JointKind.Fixed, 0, 0, 0, 1);

    private static DesignPart Bag(int diameter, int material) =>
        new(PartShape.Sphere, (short)diameter, (short)diameter, (short)diameter, 1, (short)material, 0, JointKind.Fixed, -1, 0, 0, 0);

    private static Flight Fly(InventionRules rules, params DesignPart[] parts) => PhysicsEvaluator.Fly(parts, rules, rules.AllMaterials);

    [Fact]
    public void A_braced_cloth_in_the_wind_lifts_what_the_lift_equation_says()
    {
        var f = Fly(Rules, Sheet(1000), Rod(1000, 12, false), Rod(1000, 12, true));

        double newtons = 0.5 * 1.225 * 5 * 5 * 0.8 * 1; // ½ρv²·C·A
        Assert.True(f.Works, f.ToString());
        Assert.InRange(f.WindLiftG, newtons / 9.807 * 1000 - 2, newtons / 9.807 * 1000 + 2);
        Assert.InRange(f.MassG, 250 + 2 * 86 - 2, 250 + 2 * 86 + 2); // pano 250 g/m² e duas varas de 12 mm
        Assert.Equal(f.WindLiftG - f.MassG, f.LineG(Air, Air.WindMmS));
        Assert.Equal(0, f.LineG(Air, 2000)); // vento fraco não a ergue
    }

    /// <summary>#1255 no ar: a peça que se acha que voa é tentada mesmo que demore a fazer; o esforço só escolhe entre as que voam.</summary>
    [Fact]
    public void A_slow_build_still_counts_as_flying_and_loses_only_to_a_quicker_one_that_flies()
    {
        DesignPart[] kite = [Sheet(1000), Rod(1000, 12, false), Rod(1000, 12, true)];
        var slow = Rules with { JointMinutes = [.. Rules.JointMinutes.Select(m => 100 * m)] };
        AirInvention.Judgment Of(InventionRules rules, params DesignPart[] parts) => AirInvention.Judge(parts, 60_000, 10, rules, rules.AllMaterials);

        Assert.True(Of(slow, kite).Works && InventionSystem.Serves(Of(slow, kite).Score));
        Assert.True(Of(Rules, kite).Score > Of(slow, kite).Score);
        Assert.False(InventionSystem.Serves(Of(Rules, Sheet(1000)).Score)); // sem vara dobra: não serve, por mais rápida que seja
    }

    [Fact]
    public void A_cloth_without_rods_across_both_ways_folds_in_the_wind()
    {
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(1000)).Failure);
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(1000), Rod(1000, 12, false)).Failure);
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(3000), Rod(3000, 5, false), Rod(3000, 5, true)).Failure); // vara fina demais
    }

    [Fact]
    public void The_frame_has_to_hold_the_gust_and_a_lopsided_sheet_rolls_over()
    {
        var rods = new[] { Rod(1000, 8, false), Rod(1000, 8, true) };
        var calm = Rules with { Air = Air with { GustPm = 1000 } };
        var f = Fly(calm, Sheet(1000), rods[0], rods[1]);
        Assert.True(f.Works && f.FrameHoldsG > f.WindLiftG && f.FrameHoldsG < f.WindLiftG * 2.25, f.ToString()); // aguenta o vento, não a rajada
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(1000), rods[0], rods[1]).Failure);

        var weight = new DesignPart(PartShape.Box, 60, 60, 60, 0, 1, 0, JointKind.Fixed, 0, 0, 400, 1); // um calço de lado
        Assert.Equal(FailureMode.Capsizes, Fly(Rules, Sheet(1000), Rod(1000, 14, false), Rod(1000, 14, true), weight).Failure);
        Assert.True(Fly(Rules, Sheet(1000), Rod(1000, 14, false), Rod(1000, 14, true), weight with { OffsetYMm = 0 }).Works);
    }

    [Fact]
    public void Hot_air_lifts_by_the_difference_of_density_and_the_small_or_heavy_bag_stays_down()
    {
        var paper = Fly(Rules, Bag(4000, 7));

        double lift = 1225 * Math.PI / 6 * Math.Pow(3.998, 3) * 80 / 368;
        Assert.True(paper.Works, paper.ToString());
        Assert.InRange(paper.GasLiftG, lift * 0.995, lift * 1.005);
        Assert.InRange(paper.MassG, 100 * Math.PI * 16 * 0.99, 100 * Math.PI * 16 * 1.01);
        Assert.Equal(FailureMode.TooHeavy, Fly(Rules, Bag(1000, 7)).Failure);
        Assert.Equal(FailureMode.TooHeavy, Fly(Rules, Bag(3000, 7)).Failure); // ergue o papel, mas não a lenha de dez minutos
        Assert.Equal(FailureMode.TooHeavy, Fly(Rules, Bag(4000, 6)).Failure); // o linho pesa 2,5 vezes mais
        Assert.True(paper.FreeG(Air, 3600) < paper.FreeG(Air, 600)); // mais tempo no ar, mais lenha
        Assert.True(paper.FreeG(Air, 0) < 65_000);
    }

    [Fact]
    public void No_flat_wing_moved_by_a_person_lifts_that_person()
    {
        // 10 m² de lâmina que bate: a potência de quem rema não sustenta nem o peso dela mais o da pessoa
        var f = Fly(Rules, Sheet(3160), Rod(3160, 40, false), Rod(3160, 40, true) with { Joint = JointKind.Hinge }, Sheet(3160) with { Joint = JointKind.Hinge, Parent = 0, OffsetZMm = 60 });

        Assert.True(f.OwnLiftG > 0, f.ToString());
        double weight = Math.Cbrt(Math.Pow(75 * 0.6, 2) * 16 * 1.225 * 0.8 * 2 * 9.9856 / 2);
        Assert.InRange(f.OwnLiftG, weight / 9.807 * 1000 * 0.99, weight / 9.807 * 1000 * 1.01);
        Assert.True(f.OwnLiftG < 65_000);
    }

    [Fact]
    public void Lighter_and_stronger_sheets_carry_more_in_the_same_shape()
    {
        var film = Rules with { Air = Air with { Materials = [Air.Materials[0] with { DensityKgM3 = 20, TensileMPa = 100, ImpermeabilityPm = 1000 }] } };

        Assert.True(Fly(film, Bag(9000, 6)).FreeG(film.Air!, 600) >= 65_000);
        Assert.True(Fly(Rules, Bag(9000, 6)).FreeG(Air, 600) < 65_000);
    }

    /// <summary>O oco nunca é maior que a peça: a cápsula tinha por dentro um cilindro do comprimento inteiro, a massa saía negativa e "voava".</summary>
    [Theory]
    [InlineData(1000, 940, 3)]
    [InlineData(800, 630, 3)]
    [InlineData(600, 900, 4)]
    [InlineData(1800, 300, 3)]
    public void A_hollow_with_round_ends_weighs_its_skin(int length, int width, int wall)
    {
        var f = Fly(Rules, new DesignPart(PartShape.Capsule, (short)length, (short)width, (short)width, (short)wall, 3, 0, JointKind.Fixed, -1, 0, 0, 0));

        double skin = Math.PI * width * Math.Max(length, width) * wall / 1e9 * 950 * 1000; // área da cápsula × parede × couro
        Assert.InRange(f.MassG, skin * 0.97, skin * 1.01);
    }

    private const int HouseWorkMinutes = 1000 * 60;

    /// <summary>A mesma busca das pessoas, sem forma escrita: parte de uma lâmina e de um oco pequenos e guarda o que mais ergue
    /// dentro do trabalho que uma casa aguenta (<see cref="HouseWorkMinutes"/>). Sem esse teto, um balão de linho de 12 m ergue gente também com
    /// os materiais da vila: a física deixa, o que falta são as dezenas de milhares de horas de fiar.</summary>
    private static long BestPayload(InventionRules rules, ulong seed)
    {
        var air = rules.Air!;
        var rng = new WorldRng(seed);
        List<IReadOnlyList<DesignPart>> starts = [[Sheet(1000)], [Bag(1000, 6)]];
        long best = 0;
        foreach (var start in starts)
        {
            var at = start;
            long height = long.MinValue;
            var failure = FailureMode.None;
            for (int i = 0; i < 6000; i++)
            {
                var next = DesignSearch.Variant(at, [], rules.AllMaterials, failure, rng, air: true);
                var f = PhysicsEvaluator.Fly(next, rules, rules.AllMaterials);
                if (f.BuildMinutes > HouseWorkMinutes) continue;
                long payload = f.Works ? Math.Max(f.LineG(air, air.WindMmS), f.FreeG(air, 0)) : 0;
                long value = f.Works ? 1_000_000_000 + payload : Math.Max(f.WindLiftG, f.GasLiftG) - f.MassG;
                if (value < height) continue;
                (at, height, failure) = (next, value, f.Failure);
                best = Math.Max(best, payload);
            }
        }
        return best;
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void The_same_search_with_lighter_and_stronger_materials_finds_designs_that_carry_more()
    {
        var modern = Rules with
        {
            Materials = [.. Rules.Materials.Select(m => m.CoatingOnly ? m : m with { DensityKgM3 = Math.Max(1, m.DensityKgM3 / 4), TensileMPa = m.TensileMPa * 8 })],
            Air = Air with { Materials = [.. Air.Materials.Select(m => m with { DensityKgM3 = Math.Max(1, m.DensityKgM3 / 5), TensileMPa = m.TensileMPa * 8 })] },
        };
        var pairs = Enumerable.Range(1, 20).Select(i => (Village: BestPayload(Rules, (ulong)i), Modern: BestPayload(modern, (ulong)i))).ToList();

        int more = pairs.Count(p => p.Modern > p.Village);
        Assert.True(more >= 18 && pairs.Any(p => p.Village > 0), $"{more}/20 {string.Join(" ", pairs)}");
    }

    [Fact]
    public void The_sheet_costs_its_weight_and_not_the_hollow()
    {
        var recipe = PhysicsEvaluator.Recipe([Bag(3000, 7)], Rules);

        Assert.InRange(Assert.Single(recipe).Grams, 2700, 2900);
    }

    [Theory]
    [InlineData("DensityGM3")]
    [InlineData("Materials[0].Id")]
    public void Invalid_data_names_the_field(string field)
    {
        var bad = field == "DensityGM3" ? Air with { DensityGM3 = 0 } : Air with { Materials = [Air.Materials[0] with { Id = 1 }] };

        Assert.Contains($"Air.{field}", (Rules with { Air = bad }).Validate());
    }
}
