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
        var critical = (root["NeedCritical"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"])!.DeepClone().AsObject();
        Assert.True(critical.Remove("sleepFirst"));
        root["NeedCritical"] = critical;
    }

    internal sealed record Night(int SleepHours, int LongestAwake, bool Fired, bool LateNotice, bool CutNotice, int ExhaustedAwake);

    /// <summary>O mundo do Careers263 (a conta de água que não se paga, seed 263, de hora em hora, 5 dias): as horas em que o Seu Joaquim dorme, a maior vigília seguida, se foi demitido, se os avisos da
    /// conta estão no livro no fim e as horas acordado com o sono abaixo do crítico (<c>NeedCritical.below.sleep</c>, 12).</summary>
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
        int slept = 0, awake = 0, longest = 0, exhausted = 0;
        bool fired = false;
        for (int h = 0; h < 24 * 5; h++)
        {
            clock.Tick(world);
            if (joaquim.CurrentAction == ActionType.Sleep) { slept++; awake = 0; }
            else
            {
                longest = Math.Max(longest, ++awake);
                // #495: a hora do vital da lista (o vaso, a comida, a água) é a própria regra (só o crítico da lista reabre a vigília), não exaustão de pé
                if (LivingWorld.Simulation.Objects.HomeLife.Value(world, joaquim, "sleep", world.CurrentDate.TotalMilliseconds) < 12 && joaquim.BodyTask?.Use is not ("toilet" or "drink" or "snack" or "meal" or "cook")) exhausted++;
            }
            fired |= world.Careers!.Notices.Any(n => n.Npc == joaquim.Id.Value && n.Kind == "fired");
        }

        var notices = world.Careers!.Notices;
        return new Night(slept, longest, fired, notices.Any(n => n.Kind == "bill-late"), notices.Any(n => n.Kind == "bill-cut"), exhausted);
    }

    [Fact]
    public void The_shopkeeper_who_washed_at_midnight_sleeps_every_night_and_keeps_the_job_and_without_the_rule_he_does_not()
    {
        // #468: a semana do achado é a da semente 263 no bairro antigo, nos três braços; no de hoje a medida é a de catorze sementes, no teste abaixo
        var now = Measure(r => SmallMaps.OldNeighborhood(r));
        // #412: com a rotina da noite numa hora só (bedtime.chain) o mundo sem a regra também dorme (21 h de vigília, 2 h exausto): o efeito dela se mede nos dois braços do mundo de antes, um cuidado por hora
        var ruled = Measure(root => { SmallMaps.OldNeighborhood(root); BedtimeChain412Tests.NoChain(root); });
        var before = Measure(root => { SmallMaps.OldNeighborhood(root); BedtimeChain412Tests.NoChain(root); NoSleepFirst(root); });
        string table = $"hoje {now}; um cuidado por hora: com sleepFirst {ruled}; sem {before}";
        foreach (var kept in new[] { now, ruled })
            Assert.True(kept.SleepHours >= 4 * 6 && kept.LongestAwake <= 24 && kept.ExhaustedAwake <= 2 && !kept.Fired, table); // dorme toda noite (31 h em 5 dias), nenhum dia inteiro acordado, quase nunca exausto de pé, segue no emprego
        // o achado: sem a regra, mais de um dia seguido acordado e mais de um dia inteiro de pé exausto (51 h e 35 h). Antes de #353 o controle perdia o sono já no 2º dia (10 h de sono em 5 dias);
        // sem a ida fantasma de uma hora, as três primeiras noites dele são as mesmas da regra e a lavagem da meia-noite só começa no 4º dia (20 h de sono, todas antes dela): por isso a
        // medida é a vigília e a exaustão, não o total de sono. Antes de AD-322 (#403) as faltas o demitiam.
        Assert.True(before.LongestAwake > 24 && before.ExhaustedAwake >= 24, table);
        // #495 (AD-355): com o mercado na escolha do tempo livre também de casa vazia, a semana diverge no 1º dia (ele fica a hora depois do turno no mercado) e numa madrugada a fome crítica e o
        // vaso (bexiga 19) o levantam às 2 h e às 4 h com o sono abaixo de 12: horas da regra, que não contam como exaustão de pé (sem o filtro, 3 horas; com ele, 2)
        // os avisos da conta no livro no fim do mesmo mundo: o Careers263Tests
    }

    /// <summary>#468: no bairro de hoje, os mesmos limites na média de catorze sementes (a 263 e mais treze). Uma semana só varia: nos dois bairros, duas das catorze têm uma vigília de 25 h.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_todays_neighbourhood_the_rule_keeps_the_same_limits_on_average_and_without_it_the_vigil_is_long()
    {
        var seeds = new ulong[] { 263, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 };
        var now = new Night[seeds.Length];
        var ruled = new Night[seeds.Length]; // #412: um cuidado por hora, os dois braços em que o efeito da regra se vê
        var before = new Night[seeds.Length];
        Parallel.For(0, seeds.Length * 3, i => new[] { now, ruled, before }[i % 3][i / 3] = Measure(r =>
        {
            r["Seed"] = seeds[i / 3];
            if (i % 3 != 0) BedtimeChain412Tests.NoChain(r);
            if (i % 3 == 2) NoSleepFirst(r);
        }));
        string table = string.Join("\n", seeds.Select((s, i) => $"{s}: hoje {now[i]}; um cuidado por hora: com {ruled[i]}, sem {before[i]}"));
        foreach (var kept in new[] { now, ruled })
        {
            Assert.All(kept, n => Assert.True(n.SleepHours >= 4 * 6 && !n.Fired, table));
            Assert.True(kept.Average(n => n.LongestAwake) <= 24, table);
        }

        // #1534: as horas exaustas variam muito de uma semente a outra (de 0 a 4), e catorze não separam 1,9 de 2,1: a média é a de cem seguidas, com o mesmo limite (1,91 antes das lojas e do ônibus, 1,72 com eles)
        var wide = new Night[100];
        Parallel.For(0, wide.Length, i => wide[i] = Measure(r => { r["Seed"] = (ulong)(i + 1); BedtimeChain412Tests.NoChain(r); }));
        Assert.True(now.Average(n => n.ExhaustedAwake) <= 2 && wide.Average(n => n.ExhaustedAwake) <= 2, $"{wide.Average(n => n.ExhaustedAwake)}\n{table}");

        Assert.True(before.Average(n => n.LongestAwake) > 24 && before.Average(n => n.ExhaustedAwake) >= 24, table);
    }
}
