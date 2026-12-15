using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#398 (AD-319): na vila de código a ida atrás de companhia (AD-186) decidia pela verdade do mundo (o conhecido em casa agora, gente no largo agora), coisa que de casa ninguém vê.
/// Agora vai pelo que a pessoa sabe (a casa e o largo que ela lembra vazios a essa hora pesam <c>emptyFactor</c>) e pelo que vê ao chegar (sem ninguém ao alcance, desiste e volta), com os
/// números do <c>Social.rules.outing</c> do sandbox (<c>StreetRules.SightOuting</c>). Controle: sem a regra (<c>LW_AD192=nosight</c>), o de antes.</summary>
public class CompanyByBelief398Tests
{
    private static readonly Personality Neutral = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private static WorldState World(bool sight = true)
    {
        var layout = sight ? null : CityLayoutRules.Default with { Streets = CityLayoutRules.Default.Streets with { SightOuting = null } };
        var world = ScenarioRunner.Create(1, initialPopulation: 0, cityLayout: layout).World;
        world.CurrentDate = world.CurrentDate.AddHours((15 - world.CurrentDate.Hour + 24) % 24); // de tarde, na janela da folga
        return world;
    }

    private static Npc Person(WorldState world, long id, CellCoord home)
    {
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(id), $"p{id} Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, home,
            motherId: null, fatherId: null, household: null, health: 100, personality: Neutral, profession: ProfessionType.None, currentLocation: home, city: city.Id);
        world.AddNpc(npc);
        var house = new Household(new HouseholdId(id), home, npc.Id, [npc.Id], city: city.Id);
        world.AddHousehold(house);
        npc.JoinHousehold(house.Id);
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        return npc;
    }

    /// <summary>Ela, só em casa, com falta de gente e já sentindo a solidão; o conhecido de quem gosta mora a 12 células e está fora (longe de casa e do largo).</summary>
    private static (WorldState World, Npc Her, Npc Friend, CellCoord Home, CellCoord FriendHome, CellCoord Square) Lonely(bool sight = true, bool friendHome = false)
    {
        var world = World(sight);
        var square = world.ActiveCities().First().Location;
        var home = new CellCoord(square.X + 6, square.Y);
        var theirs = new CellCoord(square.X - 6, square.Y);
        var her = Person(world, 1, home);
        var friend = Person(world, 2, theirs);
        if (!friendHome) friend.MoveTo(new CellCoord(square.X, square.Y + 10), world.CurrentDate.TotalHours);
        world.GetOrCreateRelationship(new RelationshipKey(her.Id, friend.Id), 1).CopyAxesFrom(Relationship.FromAxes(50, 80, 50, 0, 1));
        her.SetSocial(0, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, her, world.CurrentDate.TotalHours, default, loneliness: 0.5);
        return (world, her, friend, home, theirs, square);
    }

    /// <summary>Ela chega à casa do conhecido e olha em volta duas vezes, com <paramref name="minutes"/> minutos entre as olhadas (o despertar de quem o motor decide).</summary>
    private static void ArriveAndWait(WorldState world, Npc her, CellCoord at, int minutes)
    {
        her.MoveTo(at, world.CurrentDate.TotalHours);
        var markets = MarketIndex.BuildForTick(world);
        long now = world.CurrentDate.TotalMilliseconds;
        SocialOuting.Look(world, her, now, markets);
        SocialOuting.Look(world, her, now + minutes * 60_000L, markets);
    }

    [Fact]
    public void From_home_she_goes_to_the_friends_house_by_habit_without_seeing_whether_he_is_there()
    {
        var (world, her, _, _, friendHome, _) = Lonely();
        Assert.Equal(friendHome, BehaviorDecisionSystem.CompanyDestinationOf(world, her)); // antes: ele fora de casa, e ela sabia (a verdade do mundo)
    }

    [Fact]
    public void At_the_friends_house_with_nobody_in_reach_she_gives_up_after_the_wait_and_heads_home()
    {
        var (world, her, _, home, friendHome, _) = Lonely();
        ArriveAndWait(world, her, friendHome, minutes: 10);
        Assert.False(SocialOuting.GaveUpHere(world, her)); // ainda espera (aloneGiveUpMin 20)
        ArriveAndWait(world, her, friendHome, minutes: 21);
        Assert.True(SocialOuting.GaveUpHere(world, her));
        Assert.Equal(home, BehaviorDecisionSystem.OutingDestinationOf(world, her, ActionType.Socialize, MarketIndex.BuildForTick(world)));
    }

    [Fact]
    public void Remembering_his_house_empty_at_this_hour_she_goes_to_the_square_instead()
    {
        var (world, her, _, home, friendHome, square) = Lonely();
        ArriveAndWait(world, her, friendHome, minutes: 21);
        her.MoveTo(home, world.CurrentDate.TotalHours);
        // #495 (AD-355): achado vazio agora mesmo (dentro de emptyHourSpan), o lugar não pesa nada (antes 0,15 já na volta); no dia seguinte à mesma hora, a lembrança pesa 0,15
        Assert.Equal(0, SocialOuting.Belief(world, her, friendHome, world.CurrentDate.TotalMilliseconds), 3);
        Assert.Equal(0.15, SocialOuting.Belief(world, her, friendHome, world.CurrentDate.TotalMilliseconds + 24 * WorldMillis.PerHour), 3);
        Assert.Equal(square, BehaviorDecisionSystem.CompanyDestinationOf(world, her));
    }

    [Fact]
    public void With_the_friend_at_home_she_stays_and_remembers_nothing_empty()
    {
        var (world, her, _, _, friendHome, _) = Lonely(friendHome: true);
        ArriveAndWait(world, her, friendHome, minutes: 60);
        Assert.False(SocialOuting.GaveUpHere(world, her));
        Assert.Equal(1, SocialOuting.Belief(world, her, friendHome, world.CurrentDate.TotalMilliseconds));
    }

    [Fact]
    public void Without_the_rule_she_reads_the_truth_as_before_and_nobody_gives_up()
    {
        var (out_, herOut, _, _, friendHomeOut, _) = Lonely(sight: false);
        Assert.Null(BehaviorDecisionSystem.CompanyDestinationOf(out_, herOut)); // ele fora e o largo vazio: não sai
        var (home_, herHome, _, _, friendHome, _) = Lonely(sight: false, friendHome: true);
        Assert.Equal(friendHome, BehaviorDecisionSystem.CompanyDestinationOf(home_, herHome)); // ele em casa: vai
        ArriveAndWait(out_, herOut, friendHomeOut, minutes: 60);
        Assert.False(SocialOuting.GaveUpHere(out_, herOut));
        Assert.Null(out_.Careers?.OutingsSeen);
    }
}

/// <summary>#398: a vila de código de verdade (100 pessoas), alguns dias: as horas de adulto num lugar de ver gente longe de casa (o largo, um mercado, a casa do conhecido) sem ninguém ao alcance
/// e a maior espera seguida de alguém lá sozinho, com e sem a regra (o controle). Sem ela, quem chega sem ninguém segue a ação de horas sozinho;
/// com ela, acorda na hora da desistência e volta.</summary>
public class CompanyByBelief398VillageTests
{
    internal sealed record Wait(double AloneHours, int LongestAloneHours, double AtPlaceHours);

    internal static Wait Measure(ulong seed, bool sight, int days)
    {
        var layout = sight ? null : CityLayoutRules.Default with { Streets = CityLayoutRules.Default.Streets with { SightOuting = null } };
        var (world, clock) = ScenarioRunner.Create(seed, cityLayout: layout);
        var streak = new Dictionary<long, int>();
        double alone = 0, atPlace = 0;
        int longest = 0;
        for (int h = 0; h < days * world.Calendar.HoursPerDay; h++)
        {
            clock.Run(world, 1);
            var markets = MarketIndex.BuildForTick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                bool there = npc.AgeYears(world.CurrentDate) >= 16 && npc.CurrentAction is not (ActionType.Sleep or ActionType.Work or ActionType.Travel)
                    && npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && npc.CurrentLocation != home.Location
                    && SocialOuting.IsGatheringPlace(world, npc, npc.CurrentLocation, markets);
                bool lonely = there && !SocialInteractions.AnyoneInReach(world, npc);
                if (there) atPlace++;
                if (!lonely) { streak.Remove(npc.Id.Value); continue; }
                alone++;
                int s = streak[npc.Id.Value] = streak.GetValueOrDefault(npc.Id.Value) + 1;
                longest = Math.Max(longest, s);
            }
        }

        return new Wait(alone, longest, atPlace);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_the_code_village_whoever_finds_nobody_at_the_place_gives_up_instead_of_waiting_for_hours()
    {
        var seeds = new[] { 1UL, 2UL, 3UL };
        var rows = seeds.Select(seed => (Seed: seed, Now: Measure(seed, sight: true, days: 10), Before: Measure(seed, sight: false, days: 10))).ToList();
        string table = string.Join("; ", rows.Select(r => $"{r.Seed}: sozinho {r.Before.AloneHours:F0} -> {r.Now.AloneHours:F0} h (maior espera {r.Before.LongestAloneHours} -> {r.Now.LongestAloneHours} h), no lugar {r.Before.AtPlaceHours:F0} -> {r.Now.AtPlaceHours:F0} h"));
        Assert.True(rows.Any(r => r.Before.LongestAloneHours >= 5), table); // o achado: sem a regra, horas seguidas sozinho no lugar
        foreach (var r in rows)
            Assert.True(r.Now.LongestAloneHours <= 3, table); // chega, olha na hora seguinte e desiste (a comida já começada no mercado, no máximo mais uma)
        Assert.True(rows.Sum(r => r.Now.AloneHours) < 0.85 * rows.Sum(r => r.Before.AloneHours), table);
    }
}
