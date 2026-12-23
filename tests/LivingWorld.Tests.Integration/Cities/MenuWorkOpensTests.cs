using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>AD-194: o mundo da cidade média criado pelo caminho do menu (o payload do período, o mesmo da API) abre obra de casa para
/// o casal que mora de favor, e a carga de material chega ao lote. Seed 1 (a seed 7 ainda não acha lote de rua dentro dos limites;
/// diagnóstico da AD-194). #192: a cidade nasce com solteiros só de 16 a 20 anos; com o costume eles esperam idade e meios, e a primeira
/// obra vem no 5º ano, não no 2º.</summary>
public class MenuWorkOpensTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) { if (evt.Kind is WorldEventKind.BuildWorkStarted or WorldEventKind.WorkMaterialArrived) Events.Add(evt); }
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 8)]
    public void The_menu_city_opens_a_house_work_and_material_reaches_the_lot(bool marriageCustom, int years)
    {
        var (world, baseClock) = MenuWorlds.Load("cidade-media", 1,
            marriageCustom ? null : root => root["Marriage"] = new System.Text.Json.Nodes.JsonObject { ["Enabled"] = false }); // #192: casa-se assim que se quer
        var sink = new Sink();
        var clock = new WorldClock(baseClock.Systems, baseClock.MaxIterationsPerTick, sink);
        long limit = world.Calendar.HoursPerYear * years;
        for (long h = 0; h < limit && !sink.Events.Any(e => e.Kind == WorldEventKind.WorkMaterialArrived); h += world.Calendar.HoursPerMonth)
            clock.Run(world, world.Calendar.HoursPerMonth);
        var houses = sink.Events.Where(e => e.Kind == WorldEventKind.BuildWorkStarted && e.Payload.Split('|')[2] == "casa")
            .Select(e => e.Payload.Split('|')[0]).ToHashSet();
        Assert.NotEmpty(houses);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.WorkMaterialArrived && houses.Contains(e.Payload.Split('|')[0]));
    }
}
