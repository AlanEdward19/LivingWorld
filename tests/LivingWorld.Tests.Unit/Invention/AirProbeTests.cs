using LivingWorld.Domain.Invention;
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

    [Fact]
    public void A_cloth_without_rods_across_both_ways_folds_in_the_wind()
    {
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(1000)).Failure);
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(1000), Rod(1000, 12, false)).Failure);
        Assert.Equal(FailureMode.Breaks, Fly(Rules, Sheet(3000), Rod(3000, 5, false), Rod(3000, 5, true)).Failure); // vara fina demais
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
        var f = Fly(Rules, Sheet(3160) , Rod(3160, 40, false), Rod(3160, 40, true) with { Joint = JointKind.Hinge }, Sheet(3160) with { Joint = JointKind.Hinge, Parent = 0, OffsetZMm = 60 });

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
