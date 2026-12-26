using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>AD-194: o mundo da cidade média criado pelo caminho do menu (o payload do período, o mesmo da API) abre obra de casa para
/// o casal que mora de favor, e a carga de material chega ao lote. Seed 1 (a seed 7 ainda não acha lote de rua dentro dos limites;
/// diagnóstico da AD-194). #192: a cidade nasce com solteiros só de 16 a 20 anos; com o costume eles esperam idade e meios, e a primeira
/// obra vem no 6º ano, não no 2º. #173: aqui sem a regra de parentes: com ela a cidade não se parte numa vila de quatro a oito pessoas (que abria
/// obra), os jovens servem mais cedo nas casas que já há, e a primeira obra só vem no 15º ano, longe demais para este teste.</summary>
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
            root =>
            {
                root["Kin"] = new System.Text.Json.Nodes.JsonObject { ["Enabled"] = false };
                if (!marriageCustom) root["Marriage"] = new System.Text.Json.Nodes.JsonObject { ["Enabled"] = false }; // #192: casa-se assim que se quer
            });
        var sink = new Sink();
        var clock = new WorldClock(baseClock.Systems, baseClock.MaxIterationsPerTick, sink);
        long limit = world.Calendar.HoursPerYear * years;
        // a obra de poço (#194) também recebe material e pode vir antes: o que se espera é a carga de uma obra de casa
        HashSet<string> Houses() => sink.Events.Where(e => e.Kind == WorldEventKind.BuildWorkStarted && e.Payload.Split('|')[2] == "casa")
            .Select(e => e.Payload.Split('|')[0]).ToHashSet();
        bool HouseGotMaterial()
        {
            var houses = Houses();
            return sink.Events.Any(e => e.Kind == WorldEventKind.WorkMaterialArrived && houses.Contains(e.Payload.Split('|')[0]));
        }
        for (long h = 0; h < limit && !HouseGotMaterial(); h += world.Calendar.HoursPerMonth)
            clock.Run(world, world.Calendar.HoursPerMonth);
        var log = string.Join(" ; ", sink.Events.Take(8).Select(e => $"{e.Tick} {e.Kind} {e.Payload}"));
        Assert.True(Houses().Count > 0, log);
        Assert.True(HouseGotMaterial(), log);
    }
}
