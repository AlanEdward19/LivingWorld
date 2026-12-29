using LivingWorld.Domain.Emergence;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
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
        var runs = ParallelSeeds.Map(Seeds, s => InventionWorldTests.Run(s, InventionWorldTests.Eager));
        string seen = string.Join(" / ", runs.Select(r => $"semente {r.Seed}: {r.FootWaterTrips} travessias a pé, {r.Pressed!.Count} pessoas no limiar, {r.CraftInventions} embarcações, {r.Designs.Count} designs"));
        output.WriteLine(seen);

        // #637 (AD-411): com a água de verdade (o riacho na beira da vila e nascentes raras, não 10% das células em poças) a pressão
        // depende de onde a vila nasceu e de por onde se anda. #1255: a pressão é a de quem pode inventar e perde no vau os minutos do limiar, e não quantas
        // idas a vila soma: a semente 6 inventa com menos de 100 idas, porque há gente que chega ao limiar com elas. A pressão tem de existir
        // na maioria das sementes (senão a medida não mede nada). Que toda vila com pressão invente vale nestas seis sementes e não é lei: nas
        // sementes 7 a 30, medidas pela revisão da #1341, duas das vilas com pressão não inventaram em seis anos (a 11, com uma tentativa que
        // falhou; a 26, com duas ideias descartadas)
        var pressed = runs.Where(r => r.Pressed!.Count > 0).ToList();
        Assert.True(pressed.Count * 3 >= runs.Length * 2, seen);
        Assert.True(pressed.All(r => r.CraftInventions > 0 && r.CraftInventors!.Count > 0), seen);
        Assert.True(runs.Except(pressed).All(r => r.CraftInventions == 0), seen); // e onde ninguém chegou ao limiar não se inventa barco do nada

        // o limiar é lido da mesma conta que o motor usa; estas três a prendem à água de verdade e a quem inventou
        Assert.True(runs.All(r => r.CraftInventors!.All(r.Pressed!.Contains)), $"inventou sem ter chegado ao limiar: {seen}");
        Assert.True(runs.All(r => r.Pressed!.Count <= r.FootWaterTrips), $"gente no limiar sem ter vadeado: {seen}");
        Assert.True(runs.All(r => r.FootWaterTrips < 100 || r.Pressed!.Count > 0), $"vila que vadeia muito e ninguém sente: {seen}");
    }

    [Fact]
    public void Every_seed_lets_a_mobility_technology_emerge_on_the_regional_map_within_four_years()
    {
        var techs = ParallelSeeds.Map(Seeds, s => (Seed: s, Count: MobilityTechnologies(s, costWeights: null)));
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
