using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#632 e #638 (AD-412), a Vila do menu no inverno (o mundo abre com o sol de pé, pelo nascer do motor): quem nasce com o mundo
/// decide na passada de abertura (antes ninguém tinha ação nem emprego até as 10:00, e às 10:00 a vila inteira era contratada e saía
/// junta para o mesmo posto); e, no passo fino, quem chega ao posto entra no canteiro na chegada (antes esperava de pé na célula da
/// porta até a hora cheia: 11–35 pessoas numa célula).</summary>
public class OpeningShiftAndDoorCrowd638Tests(ITestOutputHelper output)
{
    private const int StepMs = 2_000; // o passo fino da gravação a 60× (Δ = 2 s)

    private static int FarmWorkers(WorldState world) => world.Npcs.Count(n => n.IsAlive && n.CurrentAction == ActionType.Work
        && n.Employer is { } e && world.FindWorkplace(e) is { } place && place.LocationType.Id == CropSystem.DefaultFarmLocationTypeId);

    /// <summary>Quem trabalha de pé na célula da porta do próprio posto, fora do canteiro (o bolo da issue), por posto.</summary>
    private static int WorstDoorCrowd(WorldState world) => world.Workplaces.Select(w => world.Npcs.Count(n => n.IsAlive && n.Interior is null
        && n.CurrentAction == ActionType.Work && n.Employer == w.Id && n.CurrentLocation == w.Location)).DefaultIfEmpty(0).Max();

    private static void RunFine(WorldState world, WorldClock clock, long untilMs, Action? sample = null)
    {
        while (world.CurrentDate.TotalMilliseconds < untilMs)
        {
            clock.Tick(world, StepMs);
            sample?.Invoke();
        }
    }

    [Theory]
    [InlineData(4242UL)]
    [InlineData(2UL)]
    [InlineData(7UL)]
    public void The_winter_village_opens_already_deciding_and_the_farm_is_worked_36_minutes_later(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed);
        long open = world.CurrentDate.TotalMilliseconds;
        // o nascer do sol de janeiro na latitude da vila + meia hora, na hora cheia seguinte: 09:00 a 53° N, 08:00 a 37° e 41° N (#311)
        Assert.Equal(Math.Ceiling(MenuWorlds.TextbookSunrise(world) + 0.5), world.CurrentDate.Hour);

        clock.Tick(world, StepMs);
        int undecided = world.Npcs.Count(n => n.IsAlive && n.CurrentAction is null);
        int employed = world.Npcs.Count(n => n.IsAlive && n.Employer is not null);
        RunFine(world, clock, open + 36 * 60_000);
        int at36 = FarmWorkers(world);
        RunFine(world, clock, open + 60 * 60_000);
        int at60 = FarmWorkers(world);
        output.WriteLine($"semente {seed}: sem ação no 1º tick {undecided}, empregados {employed}; na lavoura aos 36 min {at36}, aos 60 {at60}");

        Assert.Equal(0, undecided); // antes: 150 sem ação e 0 empregados até as 10:00
        Assert.True(employed > 0, "ninguém empregado na abertura");
        Assert.True(at36 >= 1 && at60 >= 1, $"lavoura vazia: aos 36 min {at36}, aos 60 {at60}");
    }

    [Theory]
    [InlineData(4242UL)]
    [InlineData(2UL)]
    public void Who_arrives_at_the_post_inside_the_hour_takes_a_stand_and_does_not_wait_at_the_door(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed);
        long open = world.CurrentDate.TotalMilliseconds;
        int worstDay1 = 0, worstDay2 = 0;
        RunFine(world, clock, open + 2 * 3_600_000L, () => worstDay1 = Math.Max(worstDay1, WorstDoorCrowd(world)));
        while (world.CurrentDate.Hour != 6) clock.Tick(world, 3_600_000); // a noite de hora em hora
        RunFine(world, clock, world.CurrentDate.TotalMilliseconds + 5 * 3_600_000L, () => worstDay2 = Math.Max(worstDay2, WorstDoorCrowd(world)));
        output.WriteLine($"semente {seed}: o pior bolo na porta de um posto, dia 1 (as 2 primeiras horas) {worstDay1}, dia 2 (06–11 h) {worstDay2}");

        Assert.Equal((0, 0), (worstDay1, worstDay2)); // antes: 35 e 16 (semente 4242)
    }

    [Fact]
    public void The_opening_and_the_arrival_at_the_post_stay_deterministic()
    {
        string Run()
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
            RunFine(world, clock, world.CurrentDate.TotalMilliseconds + 40 * 60_000);
            return WorldSnapshot.CanonicalHash(world);
        }

        var (other, otherClock) = MenuWorlds.Load("cidade-media", 4243);
        RunFine(other, otherClock, other.CurrentDate.TotalMilliseconds + 40 * 60_000);
        string a = Run();
        Assert.Equal(a, Run());
        Assert.NotEqual(a, WorldSnapshot.CanonicalHash(other));
    }
}
