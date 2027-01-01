using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Careers;

/// <summary>#285: a rotina de quem tem cargo no local (<c>OnSite</c>, dado): o horário do cargo (começo, horas, dias da semana do nível) É a faixa de trabalho dela; fora dele vale a rotina
/// de quem não tem ofício (a da fase da vida), nunca a faixa de <c>Work</c> da profissão. Quem não tem cargo no local recebe a tabela de sempre (<see cref="RoutineBoundaries"/>), no mesmo custo:
/// sem livro de carreiras (o mundo grande) a consulta nem olha o livro. As horas são absolutas (horas do mundo), porque o dia da semana conta. #282: com <c>ActionCatalog.Rhythm</c>
/// (o mundo grande) a rotina de quem não tem cargo no local é a da pessoa (<see cref="PersonalRhythm"/>), não a tabela global.</summary>
internal static class CareerRoutine
{
    /// <summary>A ação de rotina da pessoa na hora absoluta <paramref name="absHour"/>.</summary>
    public static ActionType At(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long absHour)
    {
        if (CareerWork.OnSiteOf(world, npc) is { } on) return OnSiteAt(world, on.Catalog, on.Level, catalog, stage, absHour);
        int hpd = world.Calendar.HoursPerDay;
        return catalog.Rhythm is { } rhythm ? PersonalRhythm.At(world, npc, rhythm, profession, stage, absHour) // #282: o dia da pessoa
            : Extraordinary.Study.StudyShift.Works(world, npc, absHour) ? ActionType.Work // #1371: o posto num lugar do povo mágico
            : RoutineBoundaries.RoutineAt(catalog, profession, stage, (int)(absHour % hpd), hpd);
    }

    /// <summary>A rotina de quem tem cargo no local, com o cargo já resolvido: quem olha várias horas à frente (<see cref="HoursUntilChange"/>, a cada despertar) o procura uma vez só (#409, custo).</summary>
    private static ActionType OnSiteAt(WorldState world, CareerCatalog careers, CareerLevel level, ActionCatalog catalog, LifeStage stage, long absHour)
    {
        if (CareerWork.InOnSiteShift(world, careers, level, absHour)) return ActionType.Work;
        int hpd = world.Calendar.HoursPerDay;
        var free = RoutineBoundaries.RoutineAt(catalog, null, stage, (int)(absHour % hpd), hpd);
        return free == ActionType.Work ? ActionType.Idle : free; // fora do horário do cargo não há outro trabalho
    }

    /// <summary>#594 (AD-403): a ação de rotina no instante <paramref name="atMs"/>. Com o ritmo pessoal no passo fino o plano tem minutos;
    /// fora dele (a tabela, o cargo no local) é a da hora em que o instante cai.</summary>
    public static ActionType AtMs(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long atMs) =>
        catalog.Rhythm is { } rhythm && world.FineTime && CareerWork.OnSiteOf(world, npc) is null
            ? PersonalRhythm.AtMs(world, npc, rhythm, profession, stage, atMs)
            : At(world, npc, catalog, profession, stage, LivingWorld.Domain.Shared.WorldMillis.ToHourFloor(atMs));

    /// <summary>#594: a ação de rotina de agora (o instante no passo fino, a hora de hora em hora).</summary>
    public static ActionType Now(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage) =>
        AtMs(world, npc, catalog, profession, stage, world.CurrentDate.TotalMilliseconds);

    /// <summary>#594 (AD-403): o instante da próxima troca da rotina e a ação dali. Com o ritmo pessoal no passo fino, o minuto do plano; fora
    /// dele, a hora cheia de <see cref="HoursUntilChange"/>.</summary>
    public static (long AtMs, ActionType Next) NextChangeMs(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long atMs)
    {
        if (catalog.Rhythm is { } rhythm && world.FineTime && CareerWork.OnSiteOf(world, npc) is null)
            return PersonalRhythm.NextChangeMs(world, npc, rhythm, profession, stage, atMs);
        long hour = LivingWorld.Domain.Shared.WorldMillis.ToHourFloor(atMs);
        int until = HoursUntilChange(world, npc, catalog, profession, stage, hour);
        return ((hour + until) * LivingWorld.Domain.Shared.WorldMillis.PerHour, At(world, npc, catalog, profession, stage, hour + until));
    }

    /// <summary>#167 (custo): <see cref="HoursUntilChange"/> e a ação dali, com o cargo e o plano da pessoa lidos uma vez.</summary>
    public static (int Hours, ActionType Next) NextChange(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long absHour)
    {
        if (catalog.Rhythm is { } rhythm && CareerWork.OnSiteOf(world, npc) is null) return PersonalRhythm.NextChange(world, npc, rhythm, profession, stage, absHour);
        int until = HoursUntilChange(world, npc, catalog, profession, stage, absHour);
        return (until, At(world, npc, catalog, profession, stage, absHour + until));
    }

    /// <summary>#167 (custo): <see cref="At"/> para as várias horas que uma decisão olha, com o cargo e o plano da pessoa lidos uma vez.</summary>
    internal readonly ref struct Rota
    {
        private readonly PersonalRhythm.Reading _personal;
        private readonly WorldState _world;
        private readonly Npc _npc;
        private readonly ActionCatalog _catalog;
        private readonly ProfessionType? _profession;
        private readonly LifeStage _stage;
        private readonly bool _isPersonal;

        public Rota(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long absHour)
        {
            (_world, _npc, _catalog, _profession, _stage) = (world, npc, catalog, profession, stage);
            if (catalog.Rhythm is not { } rhythm || CareerWork.OnSiteOf(world, npc) is not null) return;
            _isPersonal = true;
            _personal = new PersonalRhythm.Reading(world, npc, rhythm, profession, stage, absHour);
        }

        public ActionType At(long absHour) => _isPersonal ? _personal.At(absHour) : CareerRoutine.At(_world, _npc, _catalog, _profession, _stage, absHour);
    }

    /// <summary>Horas até a ação de rotina mudar (1..horas do dia), como <see cref="RoutineBoundaries.HoursUntilChange"/>.</summary>
    public static int HoursUntilChange(WorldState world, Npc npc, ActionCatalog catalog, ProfessionType? profession, LifeStage stage, long absHour)
    {
        int hpd = world.Calendar.HoursPerDay;
        if (CareerWork.OnSiteOf(world, npc) is not { } on)
            return catalog.Rhythm is { } rhythm ? PersonalRhythm.HoursUntilChange(world, npc, rhythm, profession, stage, absHour) // #282
                : Extraordinary.Study.StudyShift.Until(world, npc, absHour, RoutineBoundaries.HoursUntilChange(catalog, profession, stage, (int)(absHour % hpd), hpd));
        var now = OnSiteAt(world, on.Catalog, on.Level, catalog, stage, absHour);
        for (int ahead = 1; ahead < hpd; ahead++)
            if (OnSiteAt(world, on.Catalog, on.Level, catalog, stage, absHour + ahead) != now) return ahead;
        return hpd;
    }
}
