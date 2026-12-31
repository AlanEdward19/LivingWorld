using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1323: a dose que adoece, a desconfiança (às vezes errada), o afastamento, o cuidado e a morte de quem ninguém ajudou.</summary>
public class PowerSicknessTests(ITestOutputHelper output)
{
    private const string Ill = ", \"Sickness\": { \"From\": 30, \"HealthPerDay\": 4, \"NoticePercent\": 40, \"MistakePercent\": 30, \"AvoidDays\": 60 }";

    private static string Block(double hurt, string sickness = "", int dose = 2) =>
        $"\"Origins\": {{ \"Emitters\": [{{ \"Id\": \"poco\", \"Type\": \"brasa\", \"Source\": \"place:1:1\", \"RadiusM\": 6, \"DosePerHour\": {dose} }}], "
        + FormattableString.Invariant($"\"Exposures\": [{{ \"Type\": \"brasa\", \"Threshold\": 100000, \"HealthPerDose\": {hurt}, \"DecayPerDay\": 6{sickness} }}] }}");

    private static PowerArena Near(string block, ulong seed = 3)
    {
        var a = Of(seed, Power("comum"), "comum", block: block, player: false);
        Place(a.World, a.Other, new CellCoord(1, 2));
        Place(a.World, a.Hero, new CellCoord(1, 30));
        return a;
    }

    /// <summary>As horas de quem fica parado ali, só com o que emana: a saúde a cada hora.</summary>
    private static List<int> Hours(PowerArena a, int hours)
    {
        var health = new List<int>();
        for (int h = 0; h < hours && a.Other.IsAlive; h++)
        {
            new PowerRealtimeSystem().Tick(a.World, new TickContext(a.World, a.World.Rng, a.World.Scheduler, a.Sink));
            health.Add(a.Other.Health);
            a.World.CurrentDate = a.World.CurrentDate.AddHours(1);
        }
        return health;
    }

    private static string[] Told(PowerArena a, string what) =>
        [.. a.Sink.Events.Where(e => e.Payload.Contains($"|{PowerSickness.Token}|brasa|{what}|", StringComparison.Ordinal)).Select(e => e.Payload)];

    /// <summary>A causa da #1323, hora a hora: o dano da dose para em saúde 1 e segura a pessoa ali enquanto ela fica perto.</summary>
    [Fact]
    public void The_dose_alone_pins_the_health_at_one_and_without_it_nothing_is_lost()
    {
        var with = Hours(Near(Block(0.5)), 24 * 10);
        var without = Hours(Near(Block(0)), 24 * 10);
        output.WriteLine($"com: {string.Join(' ', with.Where((_, i) => i % 24 == 0))} | sem: {string.Join(' ', without.Where((_, i) => i % 24 == 0))}");
        Assert.Equal(1, with[^1]);
        Assert.True(with.Count(h => h == 1) > 24);
        Assert.All(without, h => Assert.Equal(100, h));
    }

    [Fact]
    public void Who_nobody_helps_dies_of_it_with_the_cause_told()
    {
        var a = Near(Block(0, Ill.Replace("\"NoticePercent\": 40", "\"NoticePercent\": 0")));
        Hours(a, 24 * 60);
        Assert.False(a.Other.IsAlive);
        Assert.NotEmpty(Told(a, "adoeceu"));
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Death && e.Payload.Contains(PowerSickness.DeathCause, StringComparison.Ordinal));
    }

    [Fact]
    public void People_work_out_the_cause_sometimes_after_blaming_the_wrong_thing()
    {
        int right = 0, wrong = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var a = Near(Block(0, Ill), seed);
            Hours(a, 24 * 15);
            if (Told(a, "desconfiou").Length > 0) right++;
            if (Told(a, "culpou outra coisa").Length > 0) wrong++;
        }
        Assert.InRange(right, 15, 20);
        Assert.InRange(wrong, 1, 19);
    }

    [Fact]
    public void Who_knows_stays_away_and_recovers_and_remembers_the_place()
    {
        var a = Near(Block(0, Ill.Replace("\"MistakePercent\": 30", "\"MistakePercent\": 0").Replace("\"NoticePercent\": 40", "\"NoticePercent\": 100")));
        Assert.Null(PowerSunSeeking.Spot(a.World, a.Other));
        Hours(a, 48);
        var away = PowerSunSeeking.Spot(a.World, a.Other);
        Assert.NotNull(away);
        Assert.False(PowerEmissions.Reaches(a.World, "poco", away!.Value));
        Place(a.World, a.Other, away.Value);
        Hours(a, 24 * 20);
        Assert.True(a.Other.IsAlive);
        Assert.NotEmpty(Told(a, "melhorou"));
        Place(a.World, a.Other, new CellCoord(1, 2));
        Assert.NotNull(PowerSunSeeking.Spot(a.World, a.Other)); // ainda se lembra
        Hours(a, 0);
    }

    [Fact]
    public void Who_knows_how_to_treat_takes_part_of_the_dose_for_a_fee()
    {
        const string care = ", \"Care\": { \"Skill\": 3, \"Level\": 50, \"Fee\": 7, \"CutsPercent\": 80 } }";
        string ill = Ill.Replace("\"NoticePercent\": 40", "\"NoticePercent\": 0").TrimEnd('}', ' ') + care;
        var a = Near(Block(0, ill));
        foreach (var n in a.World.Npcs) if (n.Id != a.Hero.Id && n.Skills.Get(new SkillType(3)) >= 50) n.GainSkill(new SkillType(3), -100, 100);
        a.Hero.GainSkill(new SkillType(3), 100, 100);
        a.Other.CreditWallet(new LivingWorld.Domain.Shared.Money(500));
        long had = a.Hero.Wallet.Amount;
        Hours(a, 24 * 4);
        Assert.NotEmpty(Told(a, "tratou"));
        Assert.True(a.Hero.Wallet.Amount >= had + 7);
        Assert.True(a.World.PowerOrigins!.Doses.Single(d => d.NpcId == a.Other.Id.Value).Milli < 60_000);
    }

    [Theory]
    [InlineData("{ \"HealthPerDay\": 1 }", "Sickness.From")]
    [InlineData("{ \"From\": 1 }", "Sickness.HealthPerDay")]
    [InlineData("{ \"From\": 1, \"HealthPerDay\": 1, \"Care\": {} }", "Sickness.Care.Skill")]
    public void A_wrong_sickness_names_the_field(string sickness, string field) =>
        Assert.Contains(field, LoadError(Power("comum"), Block(0, ", \"Sickness\": " + sickness)));

    [Fact]
    public void The_sick_world_opens_again_the_same()
    {
        var a = Near(Block(0, Ill));
        Hours(a, 24 * 3);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Contains("\"Ill\"", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
    }
}
