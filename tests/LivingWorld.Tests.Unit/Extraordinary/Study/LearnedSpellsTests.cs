using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Extraordinary.Inheritance;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: o feitiço se aprende; saber muitos não muda o corpo de quem sabe.</summary>
public partial class PowerStudyTests
{
    [Fact]
    public void Knowing_many_spells_costs_no_extra_food_water_or_children_but_a_power_of_the_body_still_does()
    {
        var s = new Scene();
        var w = s.World;
        var all = w.CarrierOf(s.Folk.Id)!;
        var spells = all.PowerIds.Where(id => w.Extraordinary.Study!.Spell(id) is not null).ToList();
        Assert.True(spells.Count > 5);
        w.UpsertExtraordinaryCarrier(all with { PowerIds = spells });
        Assert.Equal((1.0, 1.0, 1.0), Body());
        PowerGeneticsMechanic.RefreshMetabolism(w, s.Folk, s.Ctx.CurrentTick);
        Assert.Equal(w.NeedsRules.ThirstDecayPerHour, s.Folk.ThirstNeed.DecayRatePerHour);

        w.UpsertExtraordinaryCarrier(all with { PowerIds = [.. spells, "mal-da-lua"] });
        var body = new PowerGenetics();
        Assert.Equal((body.HungerMultiplier, body.ThirstMultiplier, body.FertilityMultiplier), Body());

        (double, double, double) Body() =>
            (PowerGeneticsMechanic.HungerMultiplier(w, s.Folk), PowerGeneticsMechanic.ThirstMultiplier(w, s.Folk), PowerGeneticsMechanic.FertilityMultiplier(w, s.Folk));
    }
}
