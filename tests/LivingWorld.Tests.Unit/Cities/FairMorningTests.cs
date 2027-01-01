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

    /// <summary>#1450: quem está na barraca conta como fora, mas está ali: a conversa segue enquanto os dois estão, e sair andando a encerra.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_talk_at_the_stall_goes_on_until_the_player_walks_away(bool second)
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

        if (second)
        {
            var guest = world.AliveNpcIndex.Alive.First(n => n != run.Marina && n != other && n.ControllerId is null && FairGround.StallOf(world, n) is null && n.AgeYears(world.CurrentDate) >= 18);
            Assert.True(run.Service.Incarnate(world, guest.Id, "bia", PossessionMode.Full).IsSuccess);
        }

        var stall = FairGround.StallOf(world, other)!.Value.Cell;
        if (run.Marina.Interior is not null) run.Marina.ExitBuilding();
        run.Marina.MoveTo(stall, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Objects.CriticalNeeds.SetFreeWill(world, run.Marina, false); // o corpo fica com o jogador: com livre-arbítrio ela voltava para casa sozinha, e a conversa acabava com razão
        run.Marina.SetBodyTask(null);
        run.Host.SetAccelerated(false);
        Assert.True(run.Service.SetTickDelta(world, "alan", 1000).IsSuccess); // a 1x: a conversa se confere a cada segundo
        var said = run.Service.Interact(world, "alan", "person", other.Id.Value, "talk");
        Assert.True(said.IsSuccess, said.Error);
        for (int i = 0; i < 10; i++)
        {
            run.Clock.Run(world, 1, 1000);
            Assert.NotNull(FairGround.StallOf(world, other));
            Assert.True(Talks.PartnerOf(world, run.Marina) == other, $"passo {i}: «{run.Marina.Talk?.Words}»; ela {run.Marina.CurrentAction}/{run.Marina.ControlledAction}, {run.Marina.CurrentLocation}, prédio {PlayerGround.InsideBuilding(world, run.Marina)}; outra {other.CurrentAction}, barraca {FairGround.StallOf(world, other)}");
        }

        Assert.Null(run.Marina.Talk!.ApartMs);
        run.Marina.MoveTo(new LivingWorld.Domain.Geography.CellCoord(stall.X + 10, stall.Y), world.CurrentDate.TotalHours);
        run.Clock.Run(world, 6, 1000);
        Assert.NotNull(FairGround.StallOf(world, other)); // quem saiu foi o jogador
        Assert.Null(Talks.PartnerOf(world, run.Marina));
        Assert.DoesNotContain("teve de ir", Talks.ViewOf(world, run.Marina)!.Words);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_customers_at_the_fair_greet_each_other(bool greets)
    {
        var run = Couple(body: false, 7, 275, root => { root["InitialPopulation"] = 52; SellersOf(root)["greets"] = greets; });
        var world = run.World;
        int met = 0;
        var counted = new HashSet<RelationshipKey>();
        var apart = new Dictionary<RelationshipKey, long?>(); // o último contato de cada par enquanto os dois não estavam na feira
        long? Contact(RelationshipKey key) => world.Relationships.GetValueOrDefault(key)?.LastContactTick;
        while (world.CurrentDate.TotalMilliseconds < 5 * Day + 12 * Hour)
        {
            run.Host.Cycle(run.Service);
            if (world.CurrentDate.TotalMilliseconds < 5 * Day) continue;
            var everyone = world.AliveNpcIndex.Alive.ToList();
            var there = everyone.Where(n => FairGround.StallOf(world, n) is not null && PastimeOuting.Of(world, n) is not { Place: FairSellers.Selling }).ToHashSet();
            foreach (var a in everyone)
                foreach (var b in everyone)
                {
                    if (a.Id.Value >= b.Id.Value || a.Household == b.Household) continue;
                    var pair = new RelationshipKey(a.Id, b.Id);
                    if (!there.Contains(a) || !there.Contains(b)) apart[pair] = Contact(pair);
                    // Só conta o que nasce com os dois nas barracas: quem já se falou na rua ou na porta de casa naquela manhã não prova o cumprimento.
                    else if (world.CurrentDate.TotalMilliseconds >= 5 * Day + 7 * Hour && apart.TryGetValue(pair, out var last) && Contact(pair) is { } now
                        && (last is null || now > last) && counted.Add(pair)) met++;
                }
        }

        if (greets) Assert.True(met > 0, "ninguém se cumprimentou"); else Assert.Equal(0, met);
    }

    [Fact]
    public void The_greeting_field_is_checked_by_name() =>
        Assert.Contains("greets", LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(((Func<string>)(() => { var root = SandboxFixtures.Parse(); SellersOf(root)["greets"] = 3; return root.ToJsonString(); }))()).Error);
}
