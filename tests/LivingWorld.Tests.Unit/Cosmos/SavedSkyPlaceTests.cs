using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Snapshot;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#876: o mundo salvo com placas e cosmos antes do #751, cuja longitude pedida é mar, abre no lugar em que estava: o mesmo hash, os mesmos
/// eventos do céu e a pedra que cai a 33 km da vila (na terra mais próxima, a 62° dali, ninguém a sentiria).</summary>
public sealed class SavedSkyPlaceTests
{
    private const long Day = 86_400_000;

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_world_saved_over_the_sea_keeps_its_place_and_its_sky(bool positional)
    {
        string[] recorded = File.ReadAllLines(OldSaves.PathOf(OldSaves.SkyOverTheSea + ".txt"));
        var world = positional ? PositionalSnapshot.DecodeFull(File.ReadAllBytes(OldSaves.PathOf(OldSaves.SkyOverTheSea + ".lwsnap"))) : OldSaves.Open(OldSaves.SkyOverTheSea);

        Assert.Equal(recorded[0], OldSaves.HashBeforeConversion(world, OldSaves.Text(OldSaves.SkyOverTheSea)));
        Assert.Equal(recorded[1], string.Create(CultureInfo.InvariantCulture, $"{world.Place.LatitudeDeg} {world.Place.LongitudeDeg}"));
        Assert.Equal(recorded[2..^1], world.Cosmos!.Events.Window(0, 400 * Day).Select(e =>
            string.Create(CultureInfo.InvariantCulture, $"{e.Kind} {e.Id} {e.StartMs} {e.EndMs} {e.Lat:0.00} {e.Lon:0.00}")));

        var log = new Log();
        new WorldClock(ScenarioRunner.DefaultSystems(), sink: log).Run(world, 20 * 24);
        Assert.Equal(recorded[^1], "IMPACT " + Assert.Single(log.Events, e => e.Kind == WorldEventKind.AsteroidImpact).Payload);
    }
}
