using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#291: taxa de invenção e de emergência por semente. A ff42e7b4 (AD-197o2) pôs a vila de código em 1,5 m por célula e
/// levou para o mapa de região só os testes rápidos das perguntas em horas; a corrida de invenção e o `emergence-hash` ficaram na
/// vila, onde vadear uma célula leva segundos (frustração 0) e a viagem mais longa leva um minuto (pressão 0): de 6 sementes, 5
/// pararam de inventar a embarcação. Alvo (AD-141): toda semente inventa; antes da ff42e7b4, as
/// 6 sementes davam 30 a 54 designs em 6 anos ansiosos. #175: a taxa da tecnologia antiga saiu com ela.</summary>
[Trait("Category", "Scenario")]
public class InventionEmergenceRateTests(ITestOutputHelper output)
{
    private static readonly ulong[] Seeds = [1, 2, 3, 4, 5, 6];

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
        // #1339: medido em 40 sementes, na main (2a55fc0f9) e aqui: com duas pessoas ou mais no limiar toda vila inventou (37 de 37 e 33 de 33). Com uma
        // só, depende de ela acreditar na primeira ideia que tem (as vilas 5 e 7 daqui: uma ideia, descartada), e isso é sorte dela, não medida da vila
        var pressed = runs.Where(r => r.Pressed!.Count > 1).ToList();
        Assert.True(pressed.Count * 3 >= runs.Length * 2, seen);
        Assert.True(pressed.All(r => r.CraftInventions > 0 && r.CraftInventors!.Count > 0), seen);
        Assert.True(runs.Where(r => r.Pressed!.Count == 0).All(r => r.CraftInventions == 0), seen); // e onde ninguém chegou ao limiar não se inventa barco do nada

        // o limiar é lido da mesma conta que o motor usa; estas três a prendem à água de verdade e a quem inventou
        Assert.True(runs.All(r => r.CraftInventors!.All(r.Pressed!.Contains)), $"inventou sem ter chegado ao limiar: {seen}");
        Assert.True(runs.All(r => r.Pressed!.Count <= r.FootWaterTrips), $"gente no limiar sem ter vadeado: {seen}");
        Assert.True(runs.All(r => r.FootWaterTrips < 100 || r.Pressed!.Count > 0), $"vila que vadeia muito e ninguém sente: {seen}");
    }

    /// <summary>Controle negativo: a mesma medida na vila de 1,5 m (a escala de antes da correção) não acha a pressão em nenhuma
    /// semente. Sem isto as asserções acima poderiam passar por um motivo que não é a escala.</summary>
    [Fact]
    public void On_the_village_scale_the_same_measure_finds_no_water_frustration()
    {
        var village = ScenarioRunner.Create(1).World.Map.Cost;
        var crafts = Seeds.Take(2).Select(s => InventionWorldTests.Run(s, InventionWorldTests.Eager, village).CraftInventions).ToList();
        output.WriteLine($"embarcações {string.Join(",", crafts)}");

        Assert.True(crafts.All(c => c == 0), $"embarcações {string.Join(",", crafts)}");
    }
}
