using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.History.Towns;
using LivingWorld.Simulation.History.Trajectory;

namespace LivingWorld.Simulation.Scheduling;

/// <summary>Fachada que um sistema recebe a cada tick: RNG por stream, agendamento de eventos
/// futuros e o tick atual. Nunca o relógio da máquina.</summary>
public sealed class TickContext(WorldState world, WorldRngRegistry rng, EventScheduler scheduler, IWorldEventSink? sink = null)
{
    /// <summary>A hora do calendário em que o mundo está (ADR-0050: o tempo é guardado em milissegundos; os sistemas de fronteira rodam
    /// na hora cheia e contam em horas).</summary>
    public long CurrentTick => world.CurrentDate.TotalHours;

    /// <summary>O instante do mundo em milissegundos (ADR-0050).</summary>
    public long CurrentMs => world.CurrentDate.TotalMilliseconds;

    /// <summary>Registra um evento de história — sem-op no sink se ninguém persiste,
    /// mas sempre gera <see cref="WorldEvent.EventId"/>. Compat: call sites legados
    /// usam <c>SourceSystem = "Unknown"</c> e sem causa.</summary>
    public long LogEvent(WorldEventKind kind, string payload) =>
        LogEvent(kind, payload, sourceSystem: "Unknown", causeEventId: null);

    public long LogEvent(WorldEventKind kind, string payload, string sourceSystem, long? causeEventId = null)
    {
        var eventId = world.NextHistoryEventIdAndAdvance();
        // Record before witness-loss handling, even when there is no external sink.
        if (world.HistoryRules.Enabled && kind is not (WorldEventKind.FactRecorded
            or WorldEventKind.ReportConverted or WorldEventKind.CompensatingCorrection
            or WorldEventKind.PossessionResisted or WorldEventKind.NpcInstantiated
            or WorldEventKind.PregnancyEnded or WorldEventKind.NewbornRefused)) // #1436: é segredo, não história da vila; quem soube está no caso
        {
            bool ofNature = SignificanceCalculator.IsOfNature(sourceSystem);
            bool ofTown = world.HistoryRules.Towns is not null && !ofNature && SocietyMilestones.EventKinds.Contains(kind) // #827: o que é da cidade pesa por ela
                && TownHistory.OnEvent(world, this, new WorldEvent(CurrentTick, kind, payload, eventId, causeEventId, sourceSystem));
            if (!ofTown && SignificanceCalculator.CanMeetThreshold(kind, world.HistoryRules))
            {
                var recorded = SignificanceCalculator.TryRecord(
                    new WorldEvent(CurrentTick, kind, payload, eventId, causeEventId, sourceSystem), world, world.HistoryRules);
                if (recorded.IsSuccess && !ofNature) LivingWorld.Simulation.Cognition.Gossip.OnFact(world, recorded.Value!); // #144: quem viu passa a saber (bicho e planta não: o número deles não é o de uma pessoa, #856)
            }
        }
        sink?.Record(new WorldEvent(CurrentTick, kind, payload, eventId, causeEventId, sourceSystem));
        // AD-138: quem viveu o evento lembra e sente (consumidor do log, no mesmo instante; eventos sem vivência saem cedo)
        if (world.NeedsRules.Psyche.Enabled)
            LivingWorld.Simulation.Cognition.LifeEventIntake.OnEvent(world, kind, payload, sourceSystem, CurrentTick, this);
        // AD-141: quem morreu leva o que sabia (o último que sabia leva o design)
        if (world.InventionOn) LivingWorld.Simulation.Invention.InventionIntake.OnEvent(world, kind, payload, sourceSystem, CurrentTick, this, eventId);
        // AD-183: o feito que a cidade comenta vira boa fama de quem o fez (e respinga na linhagem)
        if (world.FamilyRules.Names.HonorOn) LivingWorld.Simulation.Population.Naming.Honor.OnEvent(world, kind, payload, CurrentTick);
        // AD-150: o traído guarda ciúme do amante (mágoa que pode virar briga)
        if (kind == WorldEventKind.AffairDiscovered && world.CrimeOn) LivingWorld.Simulation.Crime.CrimeSystem.OnEvent(world, kind, payload, CurrentTick);
        // #164: a criança que veio de violência nasceu: a mãe decide sobre ela dias depois (sem nenhuma gravidez assim, nada a ler)
        if (kind == WorldEventKind.Birth && world.Crime?.Unwanted is not null && sourceSystem == "NatalitySystem")
            LivingWorld.Simulation.Crime.UnwantedPregnancies.OnBirth(world, this, payload);
        else if (kind == WorldEventKind.StillBirth && world.Crime?.Unwanted is not null)
            LivingWorld.Simulation.Crime.UnwantedPregnancies.OnLoss(world, payload);
        // #115: o que a cidade viveu empurra os valores dela na virada do ano
        if (world.Cultures is not null) LivingWorld.Simulation.Cultures.CultureMechanic.OnEvent(world, kind, payload, sourceSystem, eventId);
        if (world.Multiverse is { Travelers.Count: > 0 }) LivingWorld.Simulation.Multiverse.Alterations.OnEvent(world, this, kind, payload, sourceSystem); // #1173: quem é de fora deixa rastro
        if (world.Press is not null) LivingWorld.Simulation.Press.PressIntake.OnEvent(world, this, kind, payload, sourceSystem); // #1566: o que pode virar matéria
        return eventId;
    }

    /// <summary>RNG derivado do stream desta chave. Streams independentes:
    /// consumir um stream novo não desloca a sequência dos outros.</summary>
    public WorldRng Rng(string streamKey) => rng.Stream(streamKey);

    public WorldRng StreamFor(string purpose, long id) => rng.StreamFor(purpose, id);

    /// <summary>O primeiro sorteio de <see cref="StreamFor"/>, sem alocar o stream (AD-167).</summary>
    public double DrawFor(string purpose, long id) => rng.DrawFor(purpose, id);

    /// <summary>Stream de uso único para uma chave que nunca se repete (traz o tick, o dia ou o id do evento): o mesmo
    /// primeiro sorteio de <see cref="Rng"/>, sem deixar o stream no snapshot para sempre (#157).</summary>
    public WorldRng OneShot(string uniqueKey) => rng.OneShot(uniqueKey);

    /// <summary>Agenda um evento para o sistema <paramref name="systemName"/> no começo da hora <paramref name="targetTick"/> (a
    /// hora do calendário, como <see cref="CurrentTick"/>). O ID é atribuído pelo <see cref="WorldState"/> — monotônico e
    /// determinístico entre processos.</summary>
    public ScheduledEvent ScheduleEvent(long targetTick, string systemName, string? payload = null) =>
        ScheduleEventAtMs(targetTick >= long.MaxValue / WorldMillis.PerHour ? long.MaxValue : WorldMillis.FromHours(targetTick),
            systemName, payload);

    /// <summary>Agenda um evento para o instante <paramref name="targetMs"/> do mundo, em milissegundos (ADR-0050): vence no
    /// primeiro tick em que o relógio chega a ele, também dentro da hora.</summary>
    public ScheduledEvent ScheduleEventAtMs(long targetMs, string systemName, string? payload = null)
    {
        var evt = new ScheduledEvent(world.NextEventIdAndAdvance(), targetMs, systemName, payload);
        scheduler.Schedule(evt);
        return evt;
    }

    public bool CancelEvent(long id) => scheduler.Cancel(id);
}
