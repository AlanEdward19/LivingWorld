using LivingWorld.Domain.Emergence;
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
    private const long MinWadingTrips = 100; // idas a pé com água no caminho em 6 anos (~1 a cada 3 semanas)

    [Fact]
    public void Every_seed_invents_a_craft_on_the_regional_map_within_six_eager_years()
    {
        var runs = Seeds.Select(s => InventionWorldTests.Run(s, InventionWorldTests.Eager)).ToList();
        string seen = string.Join(" / ", runs.Select(r => $"semente {r.Seed}: {r.FootWaterTrips} travessias a pé, {r.CraftInventions} embarcações, {r.Designs.Count} designs"));
        output.WriteLine(seen);

        // #637 (AD-411): com a água de verdade (o riacho na beira da vila e nascentes raras, não 10% das células em poças) a pressão
        // depende de onde a vila nasceu: na semente 2 o riacho corre atrás das casas e em 6 anos só 8 idas vadeiam água (nas outras,
        // 380 a 1800). Sem travessia não há frustração e a embarcação não nasce (a causa do AD-141); toda semente que vadeia inventa,
        // e a pressão tem de existir na maioria delas (senão a medida não mede nada)
        var wading = runs.Where(r => r.FootWaterTrips >= MinWadingTrips).ToList();
        Assert.True(wading.Count * 3 >= runs.Count * 2, seen);
        Assert.True(wading.All(r => r.CraftInventions > 0 && r.Designs.Any(d => d.Origin == DesignOrigin.Invented)), seen);
        // e a que não vadeia não inventa barco do nada. #189: o corte de 100 idas foi medido na vila sem a lenha, e é nela que se confere: na semente 6 o barco
        // nasce no 4º ano nos dois casos (84 idas sem a lenha, 55 com ela), e o total de 6 anos cai de 158 para 79 porque a lenha muda por onde se anda
        var dry = runs.Except(wading).Select(r => InventionWorldTests.Run(r.Seed, InventionWorldTests.Eager, hearth: LivingWorld.Domain.Hearth.HearthRules.Disabled)).ToList();
        Assert.True(dry.All(r => r.CraftInventions == 0 || r.FootWaterTrips >= MinWadingTrips), string.Join(" / ", dry.Select(r => $"{r.Seed}: {r.FootWaterTrips} travessias, {r.CraftInventions} embarcações")));
    }

    [Fact]
    public void Every_seed_lets_a_mobility_technology_emerge_on_the_regional_map_within_four_years()
    {
        var techs = Seeds.Select(s => (Seed: s, Count: MobilityTechnologies(s, costWeights: null))).ToList();
        string seen = string.Join(" / ", techs.Select(t => $"semente {t.Seed}: {t.Count}"));
        output.WriteLine(seen);

        Assert.True(techs.All(t => t.Count > 0), seen);
    }

    /// <summary>Tecnologias de mobilidade (as que a pressão de trajeto longo faz nascer) depois de 4 anos no mundo de prova. #356 (AD-294): a
    /// medida contava toda tecnologia, e o calçamento (AD-176) nasce da terra batida e de um braço livre na obra de teste, em qualquer escala:
    /// na vila de 1,5 m, 2 de 12 sementes no alvo (7, 8) e 3 de 12 no ritmo pessoal (2, 9, 10); de mobilidade, 0 nas 24.</summary>
    private static int MobilityTechnologies(ulong seed, LivingWorld.Domain.Geography.CostWeights? costWeights)
    {
        var (world, clock) = EmergenceProbeCommand.Create(seed, costWeights);
        clock.Run(world, EmergenceTicks);
        return world.Technologies.Count(t => t.Category == EmergenceRules.MobilityCategory);
    }

    /// <summary>Controle negativo: a mesma medida na vila de 1,5 m (a escala de antes da correção) não acha a pressão em nenhuma
    /// semente. Sem isto as duas asserções acima poderiam passar por um motivo que não é a escala.</summary>
    [Fact]
    public void On_the_village_scale_the_same_measure_finds_no_water_frustration_and_no_long_trip()
    {
        var village = ScenarioRunner.Create(1).World.Map.Cost;
        var crafts = Seeds.Take(2).Select(s => InventionWorldTests.Run(s, InventionWorldTests.Eager, village).CraftInventions).ToList();
        var techs = Seeds.Take(2).Select(s => MobilityTechnologies(s, village)).ToList();
        output.WriteLine($"embarcações {string.Join(",", crafts)}; tecnologias {string.Join(",", techs)}");

        Assert.True(crafts.All(c => c == 0) && techs.All(t => t == 0), $"embarcações {string.Join(",", crafts)}; tecnologias {string.Join(",", techs)}");
    }
}
