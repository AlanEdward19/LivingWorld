using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#748: os quatro bairros de hoje têm quartel e bombeiros empregados, com turno de dia e de noite, tudo no dado do período.</summary>
public class FireStationTownTests
{
    [Theory]
    [InlineData("bairro-das-horas")]
    [InlineData("altos-do-varal")]
    [InlineData("campina-do-poente")]
    [InlineData("vale-da-brasa")]
    public void Day_and_night_somebody_is_at_the_station_and_leaves_it_when_a_house_burns(string period)
    {
        string json = PeriodPacks.Split(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", $"{period}.json"))).Value.Json;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UseFire(world.FireRules! with { Causes = [.. world.FireRules.Causes.Select(c => c with { Rate = 0 })] });
        var brigade = world.FireRules!.Brigade!;
        var station = Assert.Single(world.Workplaces, w => w.LocationType.Id == brigade.Station);
        Assert.NotNull(world.FindBuilding(station.Building!.Value)!.Position);
        Assert.Equal(6, station.Employees.Count);

        var onDuty = new List<(int Hour, int People)>();
        for (int h = 0; h < 24 * 4; h++)
        {
            clock.Tick(world);
            int hour = (int)(world.CurrentDate.TotalHours % 24);
            if (h >= 24 && hour is 11 or 15 or 23 or 3) onDuty.Add((hour, Crew(world, station)));
        }

        string seen = string.Join(" ", onDuty.Select(d => $"{d.Hour}h:{d.People}"));
        Assert.True(onDuty.Count(d => d.Hour is 11 or 15 && d.People > 0) >= 5, $"de dia o quartel fica vazio: {seen}");
        Assert.True(onDuty.Count(d => d.Hour is 23 or 3 && d.People > 0) >= 5, $"de noite o quartel fica vazio: {seen}");

        while (Crew(world, station) == 0) clock.Tick(world);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var home = world.Buildings.Where(b => b.UnderWork is null && b.Position is not null && world.Workplaces.All(w => w.Building != b.Id)).OrderBy(b => b.Id.Value).First();
        var fire = Fires.IgniteBuilding(world, ctx, "cozinha", home, 500)!;
        fire.NoticedMs = ctx.CurrentMs;
        clock.Tick(world, 5 * 60_000);
        var hand = fire.Crew.First(h => h.Brigade);
        var worker = world.FindNpc(new NpcId(hand.Npc))!;
        Assert.Contains(worker.Id, station.Employees);
        long pay = world.Careers!.JobOf(hand.Npc)!.WorkedMs;
        for (int i = 0; i < 48 && world.Fire!.Burning; i++) clock.Tick(world, 5 * 60_000);
        Assert.False(world.Fire!.Burning);
        Assert.True(world.Careers.JobOf(hand.Npc) is { } job && (job.WorkedMs >= pay || job.ArriveMs == 0), "apagar o fogo é trabalho: as horas contam");
    }

    private static int Crew(WorldState world, LivingWorld.Domain.Economy.Workplace station) =>
        station.Employees.Select(world.FindNpc).Count(n => n is { IsAlive: true, CurrentAction: ActionType.Work } && n.CurrentLocation == station.Location);
}
