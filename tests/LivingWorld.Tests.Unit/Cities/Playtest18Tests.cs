using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>Playtest 14 (#246): o que o jogo ao vivo mostrou. Cada teste falha sem a correção que ele nomeia.</summary>
public class Playtest18Tests
{
    /// <summary>Ao vivo (dia 1): o corpo livre sem emprego abriu a roda das vagas 4 vezes entre 08h e 19h (as mesmas 2 vagas), cada uma parando o mundo. Quem leu o jornal de vagas hoje não o relê
    /// até dormir: as vagas do dia são as mesmas (a marca `paper-read` da casa, ligada ao ler, desligada ao dormir).</summary>
    [Fact]
    public void An_unemployed_body_reads_the_job_paper_once_a_day_not_every_time_the_afternoon_gets_idle()
    {
        var run = Couple(body: true, 7, 275);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        int reads = 0;
        bool reading = false;
        Playtest16Tests.Measure(run, 3, w =>
        {
            bool now = run.Marina.BodyTask is { Action: ObjectUsage.Action, Use: "search-job", Doing: true };
            if (now && !reading) reads++;
            reading = now;
            if (w.Careers?.JobOf(run.Marina.Id.Value) is not null) w.Careers.RemoveJob(run.Marina.Id.Value); // sem emprego nos 3 dias: o que se mede é a leitura, não a contratação
        });
        Assert.InRange(reads, 1, 3); // ao menos uma leitura (o desejo existe) e no máximo uma por dia
    }
}
