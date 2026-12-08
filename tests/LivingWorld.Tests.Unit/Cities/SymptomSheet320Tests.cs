using System.Text.Json;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#320/#321 na ficha do NPC (<see cref="NpcInspectionDto"/>, a API serve o mesmo registro): os sintomas que a pessoa sente e a doença do sintoma em diante. Na base a ficha não tinha nenhum dos dois
/// (o cliente só lia sintomas pelo interior da casa).</summary>
public class SymptomSheet320Tests
{
    [Fact]
    public void The_sheet_shows_the_symptoms_and_the_illness_once_it_is_felt()
    {
        var run = Couple(body: false, 10, 275);
        var (world, rafael) = (run.World, run.Rafael);
        long onset = world.CurrentDate.TotalMilliseconds + 2 * WorldMillis.PerHour;
        Assert.True(Illness.Introduce(world, rafael, "flu", onset));

        var before = NpcInspectionQuery.Inspect(world, rafael.Id).Value!;
        Assert.Null(before.Illness); // incubando: ainda não sente
        Assert.Null(before.Symptoms);
        Assert.DoesNotContain("\"illness\"", JsonSerializer.Serialize(before, new JsonSerializerOptions(JsonSerializerDefaults.Web))); // campo aditivo: some quando nulo

        while (world.CurrentDate.TotalMilliseconds < onset + 6 * WorldMillis.PerHour) run.Host.Cycle(run.Service);
        var sick = NpcInspectionQuery.Inspect(world, rafael.Id).Value!;

        Assert.NotNull(sick.Illness);
        Assert.Equal("flu", sick.Illness!.Profile);
        Assert.Equal(onset, sick.Illness.OnsetMs);
        Assert.Contains(sick.Symptoms!, s => s.Id == "fever" && s.Intensity > 30);
        Assert.Equal(BodySymptoms.Readings(world, rafael, world.CurrentDate.TotalMilliseconds), sick.Symptoms);
        Assert.Null(NpcInspectionQuery.Inspect(world, run.Marina.Id).Value!.Illness);
    }
}
