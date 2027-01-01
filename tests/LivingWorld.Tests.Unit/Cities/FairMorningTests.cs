using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1201: ninguém fica diante de uma banca sem quem venda. #868: quem está na barraca conversa e a recusa diz onde a pessoa está.</summary>
public class FairMorningTests
{
    private const long Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private static JsonObject SellersOf(JsonObject root) =>
        SandboxFixtures.Shopping349(root)["groceries"]!["stores"]!.AsArray().Select(s => s!["fair"]).First(f => f is not null)!["sellers"]!.AsObject();

    /// <summary>A semente 202 da issue: a freguesa chega às 7:11 e a barraca abre depois. Espera quem vende e compra com ele.</summary>
    [Theory]
    [InlineData(202UL)]
    [InlineData(11UL)]
    public void The_early_customer_is_never_at_a_stall_with_nobody_selling(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var world = run.World;
        int bought = 0;
        while (world.CurrentDate.TotalMilliseconds < 5 * Day + 13 * Hour)
        {
            run.Host.Cycle(run.Service);
            if (world.CurrentDate.TotalMilliseconds < 5 * Day + 6 * Hour) continue;
            var fair = world.Workplaces.Single(w => w.LocationType.Id == 7);
            foreach (var npc in world.AliveNpcIndex.Alive)
                if (FairGround.StallOf(world, npc) is { } stall && PastimeOuting.Of(world, npc) is not { Place: FairSellers.Selling })
                    Assert.Contains(stall, FairGround.StallsOf(world, fair));
            bought += world.Food!.Houses.Count(h => h.Trip is { Fair: true, Done: true, Carried: > 0 });
        }

        Assert.True(bought > 0);
    }

    [Fact]
    public void The_player_talks_to_whoever_is_at_the_stall_and_the_trip_ends_on_time()
    {
        var run = Couple(body: true, 7, 275);
        var world = run.World;
        Npc? other = null;
        while (other is null)
        {
            Assert.True(world.CurrentDate.TotalMilliseconds < 6 * Day, "ninguém foi à feira");
            run.Host.Cycle(run.Service);
            if (run.Marina.CurrentAction is not LivingWorld.Domain.Behavior.ActionType.Sleep)
                other = world.AliveNpcIndex.Alive.FirstOrDefault(n => n != run.Marina && FairGround.StallOf(world, n) is not null);
        }

        long back = PastimeOuting.Of(world, other)?.BackMs ?? world.Food!.TripOf(other.Household!.Value.Value, other.Id.Value)!.BackMs;
        if (run.Marina.Interior is not null) run.Marina.ExitBuilding();
        run.Marina.MoveTo(FairGround.StallOf(world, other)!.Value.Cell, world.CurrentDate.TotalHours);
        Assert.Equal(["talk"], PlayerInteractions.Offers(world, run.Marina).Single(o => o.Kind == "person" && o.Id == other.Id.Value).Verbs);
        var fair = world.Workplaces.Single(w => w.LocationType.Id == 7);
        var tie = new RelationshipKey(run.Marina.Id, other.Id);
        var before = world.Relationships.GetValueOrDefault(tie)?.LastContactTick;
        FairSellers.Greet(world, run.Marina, fair.Id.Value, FairGround.RuleOf(world, fair)!.Sellers!, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(before, world.Relationships.GetValueOrDefault(tie)?.LastContactTick); // chegar não faz o corpo do jogador cumprimentar sem ordem
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        var talk = PlayerInteractions.Interact(world, ctx, run.Marina, "person", other.Id.Value, "talk");
        Assert.True(talk.IsSuccess, talk.Error);
        Assert.Contains("feira", AwayWords.Of(world, other));
        while (world.CurrentDate.TotalMilliseconds < back) { Assert.True(LivingWorld.Simulation.Careers.CareerWork.IsAway(world, other)); run.Host.Cycle(run.Service); }
        run.Host.Cycle(run.Service);
        Assert.False(LivingWorld.Simulation.Careers.CareerWork.IsAway(world, other));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_customers_at_the_fair_greet_each_other(bool greets)
    {
        var run = Couple(body: false, 7, 275, root => { root["InitialPopulation"] = 52; SellersOf(root)["greets"] = greets; });
        var world = run.World;
        int met = 0;
        var before = new HashSet<(long, long)>();
        while (world.CurrentDate.TotalMilliseconds < 5 * Day + 12 * Hour)
        {
            long since = world.CurrentDate.TotalHours; // o contato de antes (dois amigos que se falaram em casa às 8h e chegaram às 10h) não é cumprimento na feira
            run.Host.Cycle(run.Service);
            if (world.CurrentDate.TotalMilliseconds < 5 * Day + 7 * Hour) continue;
            var there = world.AliveNpcIndex.Alive.Where(n => FairGround.StallOf(world, n) is not null && PastimeOuting.Of(world, n) is not { Place: FairSellers.Selling }).ToList();
            foreach (var a in there)
                foreach (var b in there)
                    if (a.Id.Value < b.Id.Value && a.Household != b.Household && world.Relationships.GetValueOrDefault(new RelationshipKey(a.Id, b.Id)) is { } tie
                        && tie.LastContactTick >= since && before.Add((a.Id.Value, b.Id.Value))) met++;
        }

        if (greets) Assert.True(met > 0, "ninguém se cumprimentou"); else Assert.Equal(0, met);
    }

    [Fact]
    public void The_greeting_field_is_checked_by_name() =>
        Assert.Contains("greets", LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(((Func<string>)(() => { var root = SandboxFixtures.Parse(); SellersOf(root)["greets"] = 3; return root.ToJsonString(); }))()).Error);
}
