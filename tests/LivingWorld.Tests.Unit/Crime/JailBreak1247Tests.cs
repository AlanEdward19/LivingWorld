using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1247: o preso com um poder que o tira da cela às vezes foge; quem sai do jogo tem a cela à espera; quem parte sob fiança a perde.</summary>
public class JailBreak1247Tests
{
    private static readonly string Gate = Power("porta", "\"npc.teleport:50\"");
    private static readonly string Muscle = Power("forca", "\"attribute.strength:3\"", mode: "Passive");

    private static Extraordinary.Realtime.PowerArena Cell(ulong seed, string power, int fear, long days, bool player = false)
    {
        var a = Of(seed, $"{Gate}, {Muscle}", power, player: player);
        a.World.UseCrime(CrimeRules.Default with { Court = new CourtRules() });
        var crime = new CrimeCase { Id = a.World.Crime!.NextCaseId++, Kind = CrimeKind.Assault, Accused = a.Hero.Id.Value, Offender = a.Hero.Id.Value, City = a.Hero.City.Value };
        a.World.Crime.Cases.Add(crime);
        a.Hero.ImprintPersonality(a.Hero.Personality with { RiskAversion = fear });
        long now = a.World.CurrentDate.TotalHours;
        CourtCustody.Put(a.World, a.Hero, CustodyKind.Sentence, crime.Id, a.Hero.CurrentLocation, now + days * a.World.Calendar.HoursPerDay, now);
        a.Sink.Events.Clear();
        return a;
    }

    /// <summary>Os dias de pena, um a um, só com a corte: o dia em que fugiu, ou nulo.</summary>
    private static int? Escaped(ulong seed, string power, int fear, long days)
    {
        var a = Cell(seed, power, fear, days);
        for (int day = 0; day < days; day++)
        {
            if (JailBreak.Tried(a.World, new TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink), a.World.Crime!.Court!, a.World.Crime.Court!.CustodyOf(a.Hero.Id.Value)!, a.Hero)) return day;
            a.World.CurrentDate = a.World.CurrentDate.AddHours(a.World.Calendar.HoursPerDay);
        }
        return null;
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void The_brave_with_a_way_out_sometimes_break_out_and_the_timid_with_a_short_sentence_almost_never()
    {
        int brave = 0, timid = 0, powerless = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            if (Escaped(seed, "porta", fear: 20, days: 40) is not null) brave++;
            if (Escaped(seed, "porta", fear: 90, days: 5) is not null) timid++;
            if (Escaped(seed, "forca", fear: 0, days: 40) is not null) powerless++;
        }
        Assert.InRange(brave, 5, 20);
        Assert.InRange(timid, 0, 1);
        Assert.Equal(0, powerless); // a força não atravessa a parede
        Assert.Equal(Escaped(4, "porta", 20, 40), Escaped(4, "porta", 20, 40)); // a mesma seed, a mesma fuga
    }

    [Fact]
    public void Who_breaks_out_leaves_the_town_as_an_outlaw_and_the_case_is_closed()
    {
        var a = Cell(3, "porta", fear: 0, days: 400);
        a.World.UseCrime(CrimeRules.Default with { Court = new CourtRules { Breakout = new JailBreakRules { ChancePerDay = 1, FamilyHolds = 0, CaughtPerGuard = 0 } } }, a.World.Crime);
        long caseId = a.World.Crime!.Court!.CustodyOf(a.Hero.Id.Value)!.CaseId;
        Assert.True(JailBreak.Tried(a.World, a.Ctx, a.World.Crime.Court, a.World.Crime.Court.CustodyOf(a.Hero.Id.Value)!, a.Hero));
        Assert.Null(a.World.Crime.Court.CustodyOf(a.Hero.Id.Value));
        Assert.Equal(a.Hero.Id.Value, Assert.Single(a.World.Crime.Court.Outlaws).Npc);
        Assert.True(a.World.Crime.Cases.Single(c => c.Id == caseId).Closed);
        Assert.False(a.Hero.IsAlive); // foi embora
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Banished && e.Payload.EndsWith("|fuga", StringComparison.Ordinal));
    }

    /// <summary>Sem energia para o salto não há fuga; com ela, o salto gasta a de sempre.</summary>
    [Theory]
    [InlineData("\"npc.teleport:50\"", "\"energy.spend:40\"", 5, false)]
    [InlineData("\"npc.teleport:50\"", "\"energy.spend:40\"", 100, true)]
    [InlineData("\"movement.ascend:40:12:4\"", "", 5, false)] // o voo gasta por segundo: dez deles
    [InlineData("\"movement.ascend:40:12:4\"", "", 100, true)]
    [InlineData("\"movement.climb:3:4\"", "", 5, false)]
    [InlineData("\"movement.climb:3:4\"", "", 100, true)]
    public void Breaking_out_costs_what_the_power_always_costs(string effect, string costs, int energy, bool leaves)
    {
        var a = Of(3, Power("porta", effect, costs: costs, extra: "\"Energy\": { \"Max\": 100, \"Start\": 1 }"), "porta", player: false);
        a.World.UseCrime(CrimeRules.Default with { Court = new CourtRules { Breakout = new JailBreakRules { ChancePerDay = 1, FamilyHolds = 0, CaughtPerGuard = 0 } } });
        a.Hero.ImprintPersonality(a.Hero.Personality with { RiskAversion = 0 });
        LivingWorld.Simulation.Extraordinary.Realtime.PowerEnergy.Add(a.World, a.Ctx, a.Hero, energy - 100);
        long now = a.World.CurrentDate.TotalHours;
        CourtCustody.Put(a.World, a.Hero, CustodyKind.Sentence, 1, a.Hero.CurrentLocation, now + 9600, now);
        Assert.Equal(leaves, JailBreak.Tried(a.World, a.Ctx, a.World.Crime!.Court!, a.World.Crime.Court!.CustodyOf(a.Hero.Id.Value)!, a.Hero));
        Assert.Equal(leaves ? 60 : 5, a.Energy, 1);
    }

    private static readonly CrimeRules Eager = CrimeRules.Default with { Court = new CourtRules { Breakout = new JailBreakRules { ChancePerDay = 1, FamilyHolds = 0, CaughtPerGuard = 0 } } };

    [Fact]
    public void Who_lies_senseless_does_not_escape()
    {
        var a = Cell(3, "porta", fear: 0, days: 400);
        a.World.UseCrime(Eager, a.World.Crime);
        a.Hero.SetBodyTask(new LivingWorld.Domain.Population.BodyTask(LivingWorld.Simulation.Objects.Fainting.FaintAction, 0, long.MaxValue));
        Assert.True(LivingWorld.Simulation.Objects.Fainting.Down(a.Hero));
        Assert.False(JailBreak.Tried(a.World, a.Ctx, a.World.Crime!.Court!, a.World.Crime.Court!.CustodyOf(a.Hero.Id.Value)!, a.Hero));
    }

    /// <summary>A corte inteira: quem foi condenado depois de tentar fugir vai para a cela, qualquer que fosse a pena; o inocentado sai livre.</summary>
    [Fact]
    public void The_court_makes_the_convicted_pay_for_the_attempt_and_lets_the_innocent_go()
    {
        int convicted = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var a = Cell(seed, "porta", fear: 0, days: 10);
            var court = a.World.Crime!.Court!;
            var held = court.CustodyOf(a.Hero.Id.Value)!;
            (held.Kind, held.UntilTick, held.Attempts) = (CustodyKind.Awaiting, null, 2);
            var crime = a.World.Crime.Cases.Single(c => c.Id == held.CaseId);
            (crime.Victim, crime.ReportedBy, crime.Witnesses, crime.Caught) = (a.Other.Id.Value, a.Other.Id.Value, 2, true);
            CourtSession.Try(a.World, a.Ctx, crime, a.World.Rng.OneShot($"t{seed}"));
            string verdict = a.Sink.Events.Single(e => e.Kind == WorldEventKind.Verdict).Payload;
            var after = court.CustodyOf(a.Hero.Id.Value);
            if (verdict.Contains("|culpado|", StringComparison.Ordinal) && !verdict.Contains("|banimento|", StringComparison.Ordinal) && !verdict.Contains("|forca|", StringComparison.Ordinal))
            {
                convicted++;
                Assert.True(after!.UntilTick >= a.World.CurrentDate.TotalHours + 2 * JailBreakRules.Default.CaughtDays * a.World.Calendar.HoursPerDay, verdict);
            }
            else Assert.Null(after);
        }
        Assert.InRange(convicted, 1, 12);
    }

    /// <summary>Apanhado antes do julgamento: a tentativa espera a corte e pesa na pena, de cadeia ou não.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_was_caught_trying_before_the_trial_pays_for_it_in_the_sentence(bool jailed)
    {
        var a = Cell(3, "porta", fear: 0, days: 10);
        var rules = Eager.CourtOn!.Breakout! with { CaughtPerGuard = 1000, GuardCeiling = 1, LongDays = 1 };
        a.World.UseCrime(Eager with { Court = new CourtRules { Breakout = rules } }, a.World.Crime);
        var court = a.World.Crime!.Court!;
        var held = court.CustodyOf(a.Hero.Id.Value)!;
        long now = a.World.CurrentDate.TotalHours, more = rules.CaughtDays * a.World.Calendar.HoursPerDay;
        (held.Kind, held.UntilTick) = (CustodyKind.Awaiting, null);
        var city = court.EnsureCity(a.Hero.City.Value);
        (city.Residents, city.Guards) = (40, [a.Other.Id.Value]);
        Assert.False(JailBreak.Tried(a.World, a.Ctx, court, held, a.Hero));
        Assert.Equal((1, null), (held.Attempts, held.UntilTick));
        var crime = a.World.Crime.Cases.Single(c => c.Id == held.CaseId);
        CourtCustody.Release(a.World, a.Ctx, held, "sentenca", silent: true);
        if (jailed) CourtCustody.Put(a.World, a.Hero, CustodyKind.Sentence, crime.Id, a.Hero.CurrentLocation, now + 240, now);
        JailBreak.Owed(a.World, a.Ctx, a.Hero, crime, held);
        Assert.Equal(now + more + (jailed ? 240 : 0), court.CustodyOf(a.Hero.Id.Value)!.UntilTick);
    }

    /// <summary>Um mundo sem ninguém que saia da cela é o mesmo com a regra calibrada de outro jeito.</summary>
    [Fact]
    public void A_prisoner_without_such_a_power_neither_draws_nor_changes_the_world()
    {
        var a = Cell(3, "forca", fear: 0, days: 40);
        string before = a.Hash();
        Assert.False(JailBreak.Tried(a.World, a.Ctx, a.World.Crime!.Court!, a.World.Crime.Court!.CustodyOf(a.Hero.Id.Value)!, a.Hero));
        Assert.Equal(before, a.Hash());
    }

    [Fact]
    public void Nobody_escapes_for_the_player_nor_by_a_power_that_is_silenced()
    {
        var led = Cell(3, "porta", fear: 0, days: 400, player: true);
        Assert.False(JailBreak.Tried(led.World, led.Ctx, led.World.Crime!.Court!, led.World.Crime.Court!.CustodyOf(led.Hero.Id.Value)!, led.Hero));
        var weak = Cell(3, "porta", fear: 0, days: 400);
        weak.World.UseCrime(CrimeRules.Default with { Court = new CourtRules { Breakout = new JailBreakRules { ChancePerDay = 1, FamilyHolds = 0, CaughtPerGuard = 0 } } }, weak.World.Crime);
        weak.World.UpsertExtraordinaryCarrier(weak.State with { Runtime = new PowerRuntime { WeakenedBy = "pedra" } });
        Assert.False(JailBreak.Tried(weak.World, weak.Ctx, weak.World.Crime!.Court!, weak.World.Crime.Court!.CustodyOf(weak.Hero.Id.Value)!, weak.Hero));
    }

    [Theory]
    [InlineData(CustodyKind.Sentence)]
    [InlineData(CustodyKind.Awaiting)]
    public void Leaving_the_game_in_jail_and_coming_back_finds_the_same_cell_case_and_time_left(CustodyKind kind)
    {
        var a = Cell(3, "forca", fear: 50, days: 20, player: true);
        var held = a.World.Crime!.Court!.CustodyOf(a.Hero.Id.Value)!;
        (held.Kind, held.UntilTick) = (kind, kind == CustodyKind.Sentence ? held.UntilTick : null);
        long? left = held.UntilTick - a.World.CurrentDate.TotalHours;
        var crime = a.World.Crime.Cases.Single(c => c.Id == held.CaseId);
        PlayerAway.Leave(a.World, a.Ctx, a.Hero);
        for (int day = 1; day <= 30; day++) // mais que a pena inteira
        {
            a.World.CurrentDate = a.World.CurrentDate.AddHours(a.World.Calendar.HoursPerDay);
            var ctx = new TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink);
            CourtSession.Daily(a.World, ctx, day, courtDay: day % 7 == 0);
            if (day % 7 == 0 && kind == CustodyKind.Awaiting) CourtSession.Try(a.World, ctx, crime, a.World.Rng.OneShot($"t{day}"));
        }
        PlayerAway.Return(a.World, a.Ctx, a.Hero);
        Assert.Same(held, a.World.Crime.Court.CustodyOf(a.Hero.Id.Value));
        Assert.Equal(left, held.UntilTick - a.World.CurrentDate.TotalHours);
        Assert.False(crime.Closed);
    }

    [Fact]
    public void Leaving_for_another_world_on_bail_loses_the_bond_and_makes_an_outlaw()
    {
        var a = Cell(3, "forca", fear: 50, days: 20);
        a.World.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
        var court = a.World.Crime!.Court!;
        var held = court.CustodyOf(a.Hero.Id.Value)!;
        var crime = a.World.Crime.Cases.Single(c => c.Id == held.CaseId);
        court.Bonds.Add(new BailBond { Npc = a.Hero.Id.Value, CaseId = crime.Id, Payer = a.Other.Id.Value, City = crime.City, Coin = 60 });
        CourtCustody.Release(a.World, a.Ctx, held, "fianca", 60);
        long payer = a.Other.Wallet.Amount;
        LivingWorld.Simulation.Multiverse.Crossing.Leave(a.World, a.Ctx, a.Hero, 9);

        CourtSession.Try(a.World, a.Ctx, crime, a.World.Rng.OneShot("t"));

        Assert.True(crime.Closed);
        Assert.Empty(court.Bonds);
        Assert.Equal(payer, a.Other.Wallet.Amount);
        Assert.Equal(a.Hero.Id.Value, Assert.Single(court.Outlaws).Npc);
    }
}
