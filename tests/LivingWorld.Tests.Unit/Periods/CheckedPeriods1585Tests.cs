using System.Text.Json;
using LivingWorld.Api.Packs;
using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#1585: o período conferido uma vez e guardado pelo conteúdo é o mesmo que a conferência inteira daria.</summary>
public class CheckedPeriods1585Tests
{
    [Theory]
    [InlineData("noite-do-berco")]
    [InlineData("vale-da-brasa")]
    [InlineData("campina-do-poente")]
    public void The_shared_result_is_the_one_of_the_whole_check(string id)
    {
        var packs = new PackLibrary(null);
        string json = DefaultPeriodSeeder.DataPayloadFor(id)!;
        var shared = CheckedPeriods.Open(packs, json);
        Assert.True(shared.IsSuccess, shared.Error);
        var whole = PeriodCatalog.From(PeriodDefinitionValidator.Validate(packs.Open(json).Value!).Value!);
        Assert.Equal(JsonSerializer.Serialize(whole), JsonSerializer.Serialize(shared.Value!.Catalog));
        Assert.Same(shared.Value, CheckedPeriods.Open(packs, json).Value); // a segunda pergunta não confere de novo
        Assert.NotSame(shared.Value, CheckedPeriods.Of(json.Replace("\"Seed\":", "\"Seed\" :"))); // o conteúdo mudou: confere
    }

    [Fact]
    public void A_bad_period_keeps_its_error_and_a_missing_pack_is_named()
    {
        Assert.NotNull(CheckedPeriods.Of("{}").Error);
        Assert.Equal(PeriodDefinitionValidator.Validate("{}").Error, CheckedPeriods.Of("{}").Error);
        var missing = CheckedPeriods.Open(new PackLibrary(null), DefaultPeriodSeeder.DataPayloadFor("vale-da-brasa")!, ["nao-existe"]);
        Assert.Contains("nao-existe", missing.Error);
    }
}
