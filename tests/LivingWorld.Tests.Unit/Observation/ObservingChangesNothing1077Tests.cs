using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>#1077: observar nunca muda o mundo. A posição do retrato (na planta de um prédio, ou a da última vez que alguém olhou) não é a da
/// pessoa no mapa, e gravada nela levava gente para o canto do mapa ou para fora dele, onde o avanço parava.</summary>
public class ObservingChangesNothing1077Tests
{
    /// <summary>A mesma vila, olhada e não olhada: um dia sem ninguém, a cidade observada, ninguém de novo e o mundo inteiro observado.</summary>
    [Fact]
    public void The_same_village_lives_the_same_life_with_or_without_someone_watching()
    {
        var (alone, aloneClock) = MenuWorlds.Load("vila-pequena", 2);
        var (watched, watchedClock) = MenuWorlds.Load("vila-pequena", 2);
        var city = watched.ActiveCities().First().Id;
        SpaceScope?[] days = [null, SpaceScope.City(city), null, SpaceScope.World(), SpaceScope.City(city)];
        int hours = watched.Calendar.HoursPerDay, indoors = 0;

        for (int day = 0; day < days.Length; day++)
        {
            if (days[day] is { } scope) watched.ObservationRegistry.SetScope("cliente", scope);
            else watched.ObservationRegistry.ClearScope("cliente");
            for (int hour = 0; hour < hours; hour++)
            {
                aloneClock.Run(alone, 1);
                watchedClock.Run(watched, 1);
                indoors += watched.Npcs.Count(n => n.IsAlive && n.Interior is not null);
                Assert.Equal(alone.Npcs.Select(n => (n.Id, n.CurrentLocation)), watched.Npcs.Select(n => (n.Id, n.CurrentLocation)));
            }
            Assert.Equal(WorldSnapshot.CanonicalHash(alone), WorldSnapshot.CanonicalHash(watched));
        }
        Assert.True(indoors > 0, "ninguém entrou em prédio: o teste não mediu nada");
    }

    /// <summary>O posto na lavoura guarda uma célula local fora da planta, que pode ser negativa: quem estava nele quando a camada do retrato o viu pela primeira
    /// vez continua onde está no mapa quando alguém passa a olhar, esteja ainda no posto ou já na rua.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_works_outside_the_plan_stays_on_the_map_when_someone_looks(bool stillThere)
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 2);
        var npc = world.Npcs.First(n => n.IsAlive);
        var farm = world.Buildings.First(b => b.Position is { X: > 5 } p && world.Map.TryGetCell(new CellCoord(p.X - 5, p.Y), out _));
        Assert.True(InteriorEntry.TryStand(world, npc, farm.Id, new CellCoord(farm.Position!.Value.X - 5, farm.Position.Value.Y)).IsSuccess);
        Assert.Equal(-5, npc.Interior!.LocalCell.X);
        Sync(world);
        if (!stillThere) npc.ExitBuilding();
        var before = npc.CurrentLocation;

        world.ObservationRegistry.SetScope("cliente", SpaceScope.World());
        Sync(world);

        Assert.Equal(before, npc.CurrentLocation);
        Assert.True(world.Map.TryGetCell(npc.CurrentLocation, out _));
    }

    private static void Sync(WorldState world) => new MaterializationSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler));
}
