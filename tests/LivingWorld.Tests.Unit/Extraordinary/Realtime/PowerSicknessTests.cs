using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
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

    private const string Relic = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"pedra\", \"Parts\": [{ \"Shape\": \"Box\", \"LengthMm\": 60, \"WidthMm\": 40, \"HeightMm\": 20, \"Material\": 5 }], \"Powers\": [\"comum\"], \"LifeHours\": 8760000 }], "
        + "\"Emitters\": [{ \"Id\": \"brilho\", \"Type\": \"brasa\", \"Source\": \"artifact:pedra\", \"RadiusM\": 6, \"DosePerHour\": 1 }], "
        + "\"Exposures\": [{ \"Type\": \"brasa\", \"Threshold\": 100000, \"HealthPerDose\": 0, \"DecayPerDay\": 6, \"Sickness\": { \"From\": 150, \"HealthPerDay\": 1, \"NoticePercent\": 60, \"MistakePercent\": 30 } }] }";

    /// <summary>A fonte é um objeto na casa: quem mora com quem o porta adoece, a casa descobre, às vezes depois de errar, e alguém o leva para onde não alcança casa nenhuma.</summary>
    [Fact]
    public void The_house_of_who_carries_the_source_sickens_works_it_out_and_takes_the_object_away()
    {
        int away = 0, wrong = 0;
        for (ulong seed = 1; seed <= 8; seed++)
        {
            var a = Of(seed, Power("comum"), "comum", block: Relic, player: false);
            var state = a.World.PowerOrigins!.Artifacts.Single();
            var home = PowerArtifacts.HomeOf(a.World, state)!.Value.Home;
            foreach (var id in home.Members) if (a.World.FindNpc(id) is { IsAlive: true } n) Place(a.World, n, home.Location);
            Hours(a, 24 * 40);
            var doses = a.World.PowerOrigins!.Doses.Where(d => home.Members.Any(m => m.Value == d.NpcId)).ToList();
            Assert.NotEmpty(Told(a, "adoeceu"));
            if (Told(a, "culpou outra coisa").Length > 0) wrong++;
            if (Told(a, "levou para longe").Length == 0) continue;
            away++;
            Assert.DoesNotContain(a.World.Households.Where(h => !h.IsEmpty), h => PowerEmissions.Reaches(a.World, "brilho", h.Location));
        }
        Assert.InRange(away, 5, 8);
        Assert.InRange(wrong, 1, 8);
    }

    /// <summary>Quem culpou uma fonte e depois é alcançado por outra do mesmo tipo descobre a outra.</summary>
    [Fact]
    public void Who_moves_from_one_source_to_another_works_out_the_new_one()
    {
        string sure = Ill.Replace("\"MistakePercent\": 30", "\"MistakePercent\": 0").Replace("\"NoticePercent\": 40", "\"NoticePercent\": 100");
        var a = Near(Block(0, sure).Replace("\"DosePerHour\": 2} ]", "").Replace("\"Emitters\": [", "\"Emitters\": [{ \"Id\": \"fenda\", \"Type\": \"brasa\", \"Source\": \"place:1:20\", \"RadiusM\": 6, \"DosePerHour\": 2 }, "));
        Hours(a, 48);
        Assert.Equal("poco", a.World.PowerOrigins!.Doses.Single(d => d.NpcId == a.Other.Id.Value).Blames);
        Place(a.World, a.Other, new CellCoord(1, 21));
        Hours(a, 48);
        Assert.Equal("fenda", a.World.PowerOrigins!.Doses.Single(d => d.NpcId == a.Other.Id.Value).Blames);
    }

    /// <summary>O corpo conduzido avisa que está doente sem dizer de quê, e quem trata só o faz quando o jogador pede, pela paga e uma vez por dia.</summary>
    [Fact]
    public void The_player_feels_it_and_asks_for_care()
    {
        var a = Near(Block(0, Ill.Replace("\"AvoidDays\"", "\"Care\": { \"Skill\": 3, \"Fee\": 3 }, \"AvoidDays\"")));
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.Null(BodyPeril.Of(a.World, a.Other)?.FirstOrDefault(d => d.Id == "sick"));
        Hours(a, 48);
        var felt = BodyPeril.Of(a.World, a.Other)!.Single(d => d.Id == "sick");
        Assert.DoesNotContain("brasa", felt.Text, StringComparison.Ordinal);
        Assert.Empty(Told(a, "tratou"));
        Assert.DoesNotContain(LifeRequests.ForSelf(a.World, a.Other), u => u.Id == PowerSickness.CareVerb); // ninguém sabe tratar

        a.Hero.GainSkill(new SkillType(3), 80, 100);
        a.Other.CreditWallet(new Money(10));
        long coins = a.Other.Wallet.Amount, dose = a.World.PowerOrigins!.Doses.Single(d => d.NpcId == a.Other.Id.Value).Milli;
        Assert.Contains(LifeRequests.ForSelf(a.World, a.Other), u => u.Id == PowerSickness.CareVerb);
        Assert.True(LifeRequests.Do(a.World, a.Ctx, a.Other, LifeRequests.Self, PowerSickness.CareVerb).IsSuccess);
        Assert.Equal(coins - 3, a.Other.Wallet.Amount);
        Assert.True(a.World.PowerOrigins.Doses.Single(d => d.NpcId == a.Other.Id.Value).Milli < dose);
        Assert.DoesNotContain(LifeRequests.ForSelf(a.World, a.Other), u => u.Id == PowerSickness.CareVerb); // uma vez por dia
    }

    /// <summary>A dose que vai com a pessoa para outro mundo lembra de onde veio.</summary>
    [Fact]
    public void The_dose_keeps_its_source_across_worlds()
    {
        var a = Near(Block(0, Ill));
        Hours(a, 48);
        var mine = a.World.PowerOrigins!.Doses.Where(d => d.NpcId == a.Other.Id.Value).ToList();
        PowerAbsence.BringDoses(a.World, a.Other.Id, mine, 0);
        Assert.Equal("poco", a.World.PowerOrigins.Doses.Single(d => d.NpcId == a.Other.Id.Value).From);
    }

    /// <summary>Sem o bloco, nada do que ele guarda aparece no mundo salvo.</summary>
    [Fact]
    public void Without_the_rule_the_world_is_the_one_from_before()
    {
        var a = Near(Block(0));
        Hours(a, 72);
        string saved = WorldSnapshot.Serialize(a.World);
        Assert.Contains("\"DosePerHour\"", saved, StringComparison.Ordinal);
        foreach (string field in (string[])["\"Sickness\"", "\"Ill\"", "\"Blames\"", "\"BlamedTick\""]) Assert.DoesNotContain(field, saved, StringComparison.Ordinal);
        Assert.Null(a.World.PowerOrigins!.Doses.First().From);
        Assert.DoesNotContain(a.Sink.Events, e => e.Payload.Contains(PowerSickness.Token, StringComparison.Ordinal));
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
