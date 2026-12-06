using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>Playtest 14 (#246): ao vivo o corpo livre sem emprego abriu a roda das mesmas 2 vagas 4 vezes entre 08h e 19h, cada uma parando o mundo. O jornal de vagas é lido uma vez por dia do mundo, por pessoa
/// (<c>oncePerDay</c> no passatempo <c>search-job</c>, lembrado no livro de hábitos). Cada teste falha sem a correção que nomeia.</summary>
public class JobPaperOncePerDayTests
{
    private static int[] ReadsPerDay(Run run, int days, params Npc[] readers)
    {
        long first = run.World.CurrentDate.TotalMilliseconds / (24L * WorldMillis.PerHour);
        var reads = new int[days * readers.Length];
        var reading = new bool[readers.Length];
        Playtest16Tests.Measure(run, days, w =>
        {
            for (int i = 0; i < readers.Length; i++)
            {
                bool now = readers[i].BodyTask is { Action: ObjectUsage.Action, Use: "search-job", Doing: true };
                int day = (int)(w.CurrentDate.TotalMilliseconds / (24L * WorldMillis.PerHour) - first);
                if (now && !reading[i] && day < days) reads[i * days + day]++; // #281: a leitura das 06h do dia seguinte (já de dia, sem janela de relógio) é de um dia que este teste não mede
                reading[i] = now;
                if (w.Careers?.JobOf(readers[i].Id.Value) is not null) w.Careers.RemoveJob(readers[i].Id.Value); // sem emprego nos dias: o que se mede é a leitura, não a contratação
            }
        });
        return reads;
    }

    [Fact]
    public void An_unemployed_body_reads_the_job_paper_exactly_once_each_world_day()
    {
        var run = Couple(body: true, 7, 275);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        Assert.Equal([1, 1, 1], ReadsPerDay(run, 3, run.Marina)); // sem a correção: 27 leituras em 3 dias
    }

    [Fact]
    public void Each_spouse_reads_on_their_own_so_the_first_reader_does_not_block_the_other()
    {
        var run = Couple(body: false, 7, 275);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        run.World.Careers.RemoveJob(run.Rafael.Id.Value);
        var reads = ReadsPerDay(run, 3, run.Marina, run.Rafael);
        Assert.True(reads[..3].All(r => r <= 1) && reads[3..].All(r => r <= 1), string.Join(",", reads));
        Assert.True(reads[..3].Sum() >= 1 && reads[3..].Sum() >= 1, "os dois leem: " + string.Join(",", reads));
    }
}
