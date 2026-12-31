using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Cognition.Aspirations;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96 com #148: o que a pessoa quer da vida e o ofício que nasce do que ela faz são a mesma vida.</summary>
public class TradeAspirationTests
{
    private const int Forge = 2, Smithing = 7;

    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent worldEvent) => Events.Add(worldEvent);
    }

    /// <summary>Todo mundo quer só isto, e por muito tempo.</summary>
    private static void EveryoneWants(WorldState world, AspirationGoal goal, double target = 100)
    {
        var all = DefaultAspirations.ApplyTo(world.NeedsRules);
        var only = all.Aspirations!.Types.First(t => t.Goal == goal) with { Base = 10, Target = target, GiveUpYears = 100, Push = 10, MaxAgeYears = 90 };
        world.NeedsRules = all with { Aspirations = all.Aspirations with { Types = [only] } };
    }

    /// <summary>A pessoa pesa a própria vida agora.</summary>
    private static List<WorldEvent> Weigh(WorldState world, Npc npc)
    {
        var log = new Log();
        npc.SetAspiration((npc.Aspiration ?? new AspirationState(0)) with { NextReviewTick = 0 });
        Aspirations.OnWake(world, new TickContext(world, world.Rng, world.Scheduler, log), npc, LifeStage.Adult, ScenarioRunner.DefaultSkillsRules, world.CurrentDate.TotalHours);
        return log.Events;
    }

    /// <summary>O ferreiro que queria dominar a forja continua querendo quando ela, somada à lavoura, vira ofício: o que ele faz é o mesmo, e maior. Quem passou a
    /// outro ofício desiste.</summary>
    [Fact]
    public void Who_wanted_to_master_the_craft_still_does_when_it_grows_into_a_born_trade()
    {
        var (world, _, smiths) = TradeEmergenceTests.Village();
        EveryoneWants(world, AspirationGoal.Mastery);
        foreach (var smith in smiths) Weigh(world, smith);
        Assert.All(smiths, s => Assert.Equal(Forge, s.Aspiration!.Craft));

        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        Assert.All(smiths, s => Assert.Equal(trade.ProfessionId, s.Profession.Id));
        Assert.All(smiths, s => Assert.DoesNotContain(Weigh(world, s), e => e.Kind == WorldEventKind.AspirationEnded));
        Assert.All(smiths, s => Assert.NotNull(s.Aspiration!.Id));

        smiths[0].SwitchProfession(new ProfessionType(1));
        Assert.Contains(Weigh(world, smiths[0]), e => e.Kind == WorldEventKind.AspirationEnded && e.Payload.Contains("|abandoned|profession|", StringComparison.Ordinal));
    }

    /// <summary>Quem já tem um ofício nascido no mundo também pode querer dominá-lo, e o domínio dele é o da habilidade nascida.</summary>
    [Fact]
    public void A_born_trade_can_be_what_one_wants_to_master()
    {
        var (world, _, smiths) = TradeEmergenceTests.Village();
        TradeEmergenceTests.Months(world, 6);
        var trade = Assert.Single(world.TradeBook!.Trades);
        double level = smiths[0].Skills.Get(new SkillType(trade.SkillId));
        EveryoneWants(world, AspirationGoal.Mastery, target: level + 1);
        Assert.Contains(Weigh(world, smiths[0]), e => e.Kind == WorldEventKind.AspirationFormed);
        Assert.Equal(trade.ProfessionId, smiths[0].Aspiration!.Craft);

        smiths[0].GainSkill(new SkillType(trade.SkillId), 2, 100);
        Assert.Contains(Weigh(world, smiths[0]), e => e.Kind == WorldEventKind.AspirationEnded && e.Payload.Contains("|achieved|", StringComparison.Ordinal));
    }

    /// <summary>As horas a mais de quem quer dominar o ofício ensinam as duas habilidades que ele pratica no posto: a nascida e a do lugar.</summary>
    [Fact]
    public void The_longer_day_teaches_the_born_skill_and_the_one_of_the_place()
    {
        (double Born, double Place) Gains(double extraHours)
        {
            var (world, clock) = MenuWorlds.Load("vila-pequena", 5);
            clock.Run(world, 5 * world.Calendar.HoursPerDay); // o tempo de achar emprego
            var skills = ScenarioRunner.DefaultSkillsRules;
            var npc = world.AliveNpcIndex.Alive.First(n => n.Employer is { } job && world.EconomyCatalog.LocationTypeByProfession.TryGetValue(n.Profession.Id, out int type)
                && world.FindWorkplace(job)!.LocationType.Id == type && skills.SkillByProfession.ContainsKey(n.Profession.Id));
            var shop = world.FindWorkplace(npc.Employer!.Value)!;
            int from = npc.Profession.Id, own = skills.SkillByProfession[from].Id, other = own == 0 ? Smithing : 0;
            world.UseTrades(null, new EmergentTradeRules { MinMonths = 1, MinPractitioners = 1, RecognitionChancePm = 1000 });
            npc.GainSkill(new SkillType(own), 40 - npc.Skills.Get(new SkillType(own)), 100);
            npc.GainSkill(new SkillType(other), 60 - npc.Skills.Get(new SkillType(other)), 100);
            TradeEmergenceTests.Months(world, 1);
            Assert.True(world.TradeBook!.Trades.Exists(t => t.ProfessionId == npc.Profession.Id), $"{npc.Profession.Id} em {shop.LocationType.Id}: {string.Join(' ', world.TradeBook.Trades.Select(t => t.Key))}");
            var trade = world.TradeBook.Trades.Single(t => t.ProfessionId == npc.Profession.Id);
            Assert.Equal(from, trade.FromProfessionId);

            long now = world.CurrentDate.TotalHours, hourMs = 3_600_000;
            npc.SetAspiration(new AspirationState(long.MaxValue) { Stay = new ExtraStay(shop.Id.Value, now * hourMs, 0, (long)(extraHours * hourMs)) });
            npc.MoveTo(shop.Location, now);
            npc.SetCurrentAction(ActionType.Work, now);
            double born = npc.Skills.Get(new SkillType(trade.SkillId)), place = npc.Skills.Get(new SkillType(own));
            new SkillPracticeSystem(skills).Tick(world, new TickContext(world, world.Rng, world.Scheduler));
            return (npc.Skills.Get(new SkillType(trade.SkillId)) - born, npc.Skills.Get(new SkillType(own)) - place);
        }

        var plain = Gains(0);
        var longer = Gains(3);
        Assert.True(plain.Born > 0 && plain.Place > 0, $"{plain}");
        Assert.True(longer.Born > plain.Born * 1.1, $"{plain} -> {longer}");
        Assert.Equal(longer.Born / plain.Born, longer.Place / plain.Place, 6);
    }

    /// <summary>Viver da obra segura a pessoa na cidade, menos quem quer viver noutro lugar: este parte, como parte quem tem emprego.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Living_from_the_site_does_not_hold_who_wants_another_place(bool wants)
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 5);
        world.UseTrades(null, new EmergentTradeRules());
        EveryoneWants(world, AspirationGoal.Move, target: 1);
        var emigration = new EmigrationSystem();
        long month = world.Calendar.HoursPerMonth;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (npc.Employer is { } job) { world.FindWorkplace(job)!.Fire(npc.Id); npc.Fire(); }
            if (npc.AgeYears(world.CurrentDate) >= 18 && wants) Weigh(world, npc);
        }
        for (int i = 0; i < 24; i++)
        {
            foreach (var npc in world.AliveNpcIndex.Alive) TradeWork.Note(world, npc, TradeActivity.SiteWork, 80);
            Assert.All(world.AliveNpcIndex.Alive, n => Assert.True(TradeWork.Sustains(world, n)));
            world.CurrentDate = world.CurrentDate.AddHours(month);
            emigration.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        }
        int left = world.Npcs.Count(n => n.Emigrated);
        Assert.True(wants ? left > 0 : left == 0, $"{left} partiram");
    }
}
