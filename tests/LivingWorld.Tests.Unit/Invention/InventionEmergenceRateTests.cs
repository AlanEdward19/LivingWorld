using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Workers;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#291: taxa de invenção e de emergência por semente. A ff42e7b4 (AD-197o2) pôs a vila de código em 1,5 m por célula e
/// levou para o mapa de região só os testes rápidos das perguntas em horas; a corrida de invenção e o `emergence-hash` ficaram na
/// vila, onde vadear uma célula leva segundos (frustração 0) e a viagem mais longa leva um minuto (pressão 0): de 6 sementes, 5
/// pararam de inventar a embarcação e nenhuma fez emergir tecnologia. Alvo (AD-141): toda semente inventa; antes da ff42e7b4, as
/// 6 sementes davam 30 a 54 designs em 6 anos ansiosos e 1 a 3 tecnologias em 4 anos.</summary>
[Trait("Category", "Scenario")]
public class InventionEmergenceRateTests(ITestOutputHelper output)
{
    private static readonly ulong[] Seeds = [1, 2, 3, 4, 5, 6];
    private const long EmergenceTicks = 34560; // 4 anos

    [Fact]
    public void Every_seed_invents_a_craft_on_the_regional_map_within_six_eager_years()
    {
        var runs = Seeds.Select(s => InventionWorldTests.Run(s, InventionWorldTests.Eager)).ToList();
        string seen = string.Join(" / ", runs.Select(r => $"semente {r.Seed}: {r.CraftInventions} embarcações, {r.Designs.Count} designs"));
        output.WriteLine(seen);

        Assert.True(runs.All(r => r.CraftInventions > 0 && r.Designs.Any(d => d.Origin == DesignOrigin.Invented)), seen);
    }

    [Fact]
    public void Every_seed_lets_a_mobility_technology_emerge_on_the_regional_map_within_four_years()
    {
        var techs = Seeds.Select(s => (Seed: s, Count: int.Parse(EmergenceProbeCommand.Run(s, EmergenceTicks).Split(';')[1]))).ToList();
        string seen = string.Join(" / ", techs.Select(t => $"semente {t.Seed}: {t.Count}"));
        output.WriteLine(seen);

        Assert.True(techs.All(t => t.Count > 0), seen);
    }

    /// <summary>Controle negativo: a mesma medida na vila de 1,5 m (a escala de antes da correção) não acha a pressão em nenhuma
    /// semente. Sem isto as duas asserções acima poderiam passar por um motivo que não é a escala.</summary>
    [Fact]
    public void On_the_village_scale_the_same_measure_finds_no_water_frustration_and_no_long_trip()
    {
        var village = ScenarioRunner.Create(1).World.Map.Cost;
        var crafts = Seeds.Take(2).Select(s => InventionWorldTests.Run(s, InventionWorldTests.Eager, village).CraftInventions).ToList();
        var techs = Seeds.Take(2).Select(s =>
        {
            var (world, clock) = EmergenceProbeCommand.Create(s, village);
            clock.Run(world, EmergenceTicks);
            return world.Technologies.Count;
        }).ToList();
        output.WriteLine($"embarcações {string.Join(",", crafts)}; tecnologias {string.Join(",", techs)}");

        Assert.True(crafts.All(c => c == 0) && techs.All(t => t == 0), $"embarcações {string.Join(",", crafts)}; tecnologias {string.Join(",", techs)}");
    }
}
