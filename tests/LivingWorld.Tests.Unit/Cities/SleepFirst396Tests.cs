using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#396 (AD-311): o sono vence o cuidado que pode esperar (<c>NeedCritical.sleepFirst</c>). No mundo de passo de uma hora, o Seu Joaquim que lavou roupa à meia-noite achava um cuidado a cada
/// despertar (comer, o vaso, o banho, trocar de roupa, a TV) e a cama nunca vencia: mais de um dia acordado, e os avisos da casa empurravam os da conta para fora do livro. Com o sono abaixo do
/// crítico só o crítico da lista (bexiga, fome, sede) reabre a vigília, e o mesmo passada a rotina da noite (<c>bedtime.routineMin</c>); na hora da cama a procura é só a do corpo; e a lavagem que pode
/// esperar a manhã não começa na hora da cama. Mesma regra para NPC e corpo do jogador.</summary>
public class SleepFirst396Tests
{
    /// <summary>O controle: o mesmo dado sem <c>sleepFirst</c>.</summary>
    internal static void NoSleepFirst(JsonObject root)
    {
        var critical = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone().AsObject();
        Assert.True(critical.Remove("sleepFirst"));
        root["NeedCritical"] = critical;
    }

    internal sealed record Night(int SleepHours, int LongestAwake, bool Fired, bool LateNotice, bool CutNotice);

    /// <summary>O mundo do Careers263 (a conta de água que não se paga, seed 263, de hora em hora, 5 dias): as horas em que o Seu Joaquim dorme, a maior vigília seguida, se foi demitido e se os avisos da
    /// conta estão no livro no fim.</summary>
    internal static Night Measure(Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.WithoutNeighbors(SandboxFixtures.Parse());
        root["Seed"] = 263;
        root["Careers"] = JsonNode.Parse("""
        {"bills":[{"id":"agua","name":"Água","fixed":99999,"meterUses":["shower"],"perHour":1,"everyDays":7,"dueDays":1,"lateFeeRate":0.1,"cutAfterDays":1,"blocks":["shower"],"firstIssueDay":1}]}
        """);
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        int slept = 0, awake = 0, longest = 0;
        bool fired = false;
        for (int h = 0; h < 24 * 5; h++)
        {
            clock.Tick(world);
            if (joaquim.CurrentAction == ActionType.Sleep) { slept++; awake = 0; }
            else longest = Math.Max(longest, ++awake);
            fired |= world.Careers!.Notices.Any(n => n.Npc == joaquim.Id.Value && n.Kind == "fired");
        }

        var notices = world.Careers!.Notices;
        return new Night(slept, longest, fired, notices.Any(n => n.Kind == "bill-late"), notices.Any(n => n.Kind == "bill-cut"));
    }

    [Fact]
    public void The_shopkeeper_who_washed_at_midnight_sleeps_every_night_and_keeps_the_job_and_without_the_rule_he_does_not()
    {
        var now = Measure();
        var before = Measure(NoSleepFirst);
        string table = $"com sleepFirst {now}; sem {before}";
        Assert.True(now.SleepHours >= 4 * 6 && now.LongestAwake <= 24 && !now.Fired, table); // dorme toda noite (27 h em 5 dias), nenhum dia inteiro acordado, segue no emprego
        Assert.True(before.LongestAwake > 24 && before.SleepHours < now.SleepHours / 2, table); // o achado: sem a regra, 40 h seguidas acordado (10 h de sono); antes de AD-322 (#403) as faltas o demitiam (7 h)
        // os avisos da conta no livro no fim do mesmo mundo: o Careers263Tests
    }
}
