using System.Text.Json;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#149: a folga fecha o posto, não a casa: o acamado tem quem fique com ele, o parto tem quem o receba, a guarda passa, e a criança pequena não fica só porque a mãe foi do
/// posto à festa.</summary>
public class RestDayCareTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private sealed class Log : IWorldEventSink
    {
        public readonly List<(WorldEventKind Kind, long Day)> All = [];
        public WorldState? World;
        public void Record(WorldEvent evt) => All.Add((evt.Kind, World is null ? -1 : World.CurrentDate.TotalHours / 24));
    }

    private static bool Rest(WorldState world, long day) => SocialDays.Closed(world.ActionCatalog.Rhythm!.Calendar, world.Calendar, day, world.AliveNpcIndex.Alive[0].Culture.Id, reaping: false);

    /// <summary>Um acamado em cada casa de três ou mais: das 8 às 19 h, em que parte das horas há alguém de pé em casa com ele, na folga e no dia comum.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Who_is_in_bed_has_someone_at_home_on_the_day_of_rest_as_on_any_other()
    {
        var runs = ParallelSeeds.Map(1, 6, seed =>
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", seed, root => root["Disease"] = JsonSerializer.SerializeToNode(new DiseaseRules(true, [new DiseaseProfile(1, 0, 0, 1, 2400)], int.MaxValue, 0)));
            clock.Run(world, 5 * 24);
            long now = world.CurrentDate.TotalHours;
            var sick = new List<Npc>();
            foreach (var home in world.Households.Where(h => !h.IsHomeless && h.Members.Count(m => world.FindNpc(m) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= 16) >= 3))
            {
                var one = home.Members.Select(m => world.FindNpc(m)!).First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 16);
                one.MoveTo(home.Location, now);
                world.AddInfection(new Infection(one.Id, 1, now + 2000) { InfectedTick = now, OnsetTick = now, Symptomatic = true, Bedridden = true });
                sick.Add(one);
            }
            int rest = 0, restWith = 0, common = 0, commonWith = 0;
            clock.Run(world, 24);
            for (int h = 0; h < 35 * 24; h++)
            {
                clock.Run(world, 1);
                if (world.CurrentDate.Hour is < 8 or > 19) continue;
                bool free = Rest(world, world.CurrentDate.TotalHours / 24);
                foreach (var s in sick)
                {
                    if (!s.IsAlive || s.Household is not { } id || world.FindHousehold(id) is not { } home || !LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, s.Id)) continue;
                    bool with = home.Members.Any(m => m != s.Id && world.FindNpc(m) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= 12 && n.CurrentLocation == home.Location
                        && !LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, m));
                    if (free) { rest++; restWith += with ? 1 : 0; }
                    else { common++; commonWith += with ? 1 : 0; }
                }
            }
            return (rest, restWith, common, commonWith);
        });
        double onRest = runs.Sum(r => r.restWith) / (double)runs.Sum(r => r.rest), onCommon = runs.Sum(r => r.commonWith) / (double)runs.Sum(r => r.common);
        output.WriteLine($"com alguém em casa: {onRest:P1} das horas na folga, {onCommon:P1} no dia comum");
        Assert.True(runs.Sum(r => r.rest) > 500, "a cena não prova nada");
        Assert.True(onRest >= onCommon - 0.05, $"com alguém em casa: {onRest:P1} das horas na folga, {onCommon:P1} no dia comum");
    }

    /// <summary>Não há parteira com expediente: quem nasce na folga nasce com o mesmo risco, e a guarda é o número de guardas vivos, não o turno deles.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Births_and_the_watch_do_not_close_on_the_day_of_rest()
    {
        var runs = ParallelSeeds.Map(1, 6, seed =>
        {
            var (world, loaded) = MenuWorlds.Load("cidade-media", seed);
            var log = new Log { World = world };
            var clock = new WorldClock(loaded.Systems, sink: log);
            int guarded = 0, days = 0;
            for (int d = 0; d < 4 * 360; d++)
            {
                clock.Run(world, 12);
                if (Rest(world, world.CurrentDate.TotalHours / 24) && world.Crime?.Court?.Cities is { } courts && courts.Any(c => c.Guards.Count > 0))
                {
                    days++;
                    if (world.ActiveCities().Any(c => CityWatch.ArrestChance(world, c.Id) > 0)) guarded++;
                }
                clock.Run(world, 12);
            }
            bool OnRest((WorldEventKind Kind, long Day) e) => Rest(world, e.Day);
            var births = log.All.Where(e => e.Kind == WorldEventKind.Birth).ToList();
            var lost = log.All.Where(e => e.Kind == WorldEventKind.MaternalDeath).ToList();
            return (Births: births.Count, OnRest: births.Count(OnRest), Lost: lost.Count, LostOnRest: lost.Count(OnRest), days, guarded);
        });
        int born = runs.Sum(r => r.Births), restBorn = runs.Sum(r => r.OnRest);
        string table = $"{born} partos, {restBorn} na folga; mães mortas {runs.Sum(r => r.Lost)}, {runs.Sum(r => r.LostOnRest)} na folga; guarda em {runs.Sum(r => r.guarded)} de {runs.Sum(r => r.days)} folgas";
        output.WriteLine(table);
        Assert.True(runs.Sum(r => r.guarded) > 0, "nenhuma vila teve guarda");
        double share = 1 / 7.0 + 4 / 360.0; // a folga da semana e as quatro festas do ano
        Assert.True(Math.Abs(restBorn - born * share) < 4 * Math.Sqrt(born * share), table);
        Assert.True(runs.Sum(r => r.LostOnRest) <= runs.Sum(r => r.Lost) * share + 4, table);
        Assert.Equal(runs.Sum(r => r.days), runs.Sum(r => r.guarded));
    }

    /// <summary>Chamada à festa no posto, com a pequena sozinha em casa: a mãe passa em casa antes. Com outro adulto lá, vai direto. Falha sem <c>ChildCare.CallsBack</c>.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void From_the_post_to_the_party_by_way_of_home_when_a_small_child_is_alone(bool someoneStays)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 5);
        clock.Run(world, 8 * 24 + 14);
        long now = world.CurrentDate.TotalHours;
        var rules = ChildCare.RulesOf(world)!;
        var child = world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => n.AgeYears(world.CurrentDate) < rules.UntilAgeYears && n.Household is not null);
        var home = world.FindHousehold(child.Household!.Value)!;
        var parent = home.Members.Select(id => world.FindNpc(id)!).First(n => n.AgeYears(world.CurrentDate) >= rules.CarrierFromAgeYears);
        foreach (var id in home.Members.ToList())
            if (id != child.Id && id != parent.Id) { world.FindNpc(id)!.LeaveHousehold(world.CurrentDate); home.RemoveMember(id); }
        child.MoveTo(home.Location, now);
        if (child.CarriedBy is not null) ChildCare.Release(world, world.FindNpc(new(child.CarriedBy.Value))!);
        if (someoneStays)
        {
            var aunt = world.AliveNpcIndex.Alive.First(n => n.Id != parent.Id && n.AgeYears(world.CurrentDate) >= 30 && n.Household is null || n.Household is { } h && h != home.Id && n.AgeYears(world.CurrentDate) >= 30);
            if (aunt.Household is { } old) { world.FindHousehold(old)!.RemoveMember(aunt.Id); aunt.LeaveHousehold(world.CurrentDate); }
            home.AddMember(aunt.Id);
            aunt.JoinHousehold(home.Id);
            aunt.MoveTo(home.Location, now);
        }
        var post = new Domain.Geography.CellCoord(home.Location.X + 6, home.Location.Y);
        var party = new Domain.Geography.CellCoord(home.Location.X - 6, home.Location.Y);
        parent.MoveTo(post, now);
        parent.Invite(new Invitation(CustomKind.Wedding, party.X, party.Y, now, now + 4, 1));

        var goes = BehaviorDecisionSystem.OutingDestinationOf(world, parent, ActionType.Socialize, MarketIndex.BuildForTick(world));
        Assert.Equal(someoneStays ? party : home.Location, goes);
    }
}
