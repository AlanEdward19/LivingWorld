using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Core;

/// <summary>Avança o mundo em ticks de Δ milissegundos (ADR-0050; sem argumento, Δ = 1 hora, o de produção sem jogador). Os
/// sistemas rodam quando o tick cruza a fronteira do calendário (hora, dia, meio do turno, mês, ano), nunca "a cada tick": Δ
/// divide a hora e o tick nunca a atravessa, então toda hora cheia é um tick e a hora inteira roda uma vez só, com qualquer Δ.
/// Ordem de execução dos sistemas é a ordem declarada na lista recebida no construtor — nunca ordem de registro acidental ou
/// de dicionário.</summary>
public sealed class WorldClock(IReadOnlyList<ISimulationSystem> systems, int maxIterationsPerTick = 1000, IWorldEventSink? sink = null)
{
    private Dictionary<string, ISimulationSystem> _byName = systems.ToDictionary(s => s.Name);
    private IRunsBetweenHours[] _betweenHours = systems.OfType<IRunsBetweenHours>().ToArray();

    public IReadOnlyList<ISimulationSystem> Systems => systems;
    public int MaxIterationsPerTick => maxIterationsPerTick;

    /// <summary>#1368: alguém ganhou um poder num mundo que não tinha nenhum: os sistemas dos poderes entram no fim da lista, onde estariam se o mundo tivesse
    /// nascido com eles (<see cref="LivingWorld.Simulation.Scenarios.ScenarioRunner.PowerSystems"/>).</summary>
    private void TakePowers()
    {
        var missing = LivingWorld.Simulation.Scenarios.ScenarioRunner.PowerSystems().Where(s => !_byName.ContainsKey(s.Name)).ToList();
        if (missing.Count == 0) return;
        systems = [.. systems, .. missing];
        _byName = systems.ToDictionary(s => s.Name);
        _betweenHours = systems.OfType<IRunsBetweenHours>().ToArray();
    }

    /// <summary>#690: avisado depois do tick que chega à virada do dia, com o mundo parado nela. É o instante fixo em que o hospedeiro faz o
    /// que o mundo sozinho não pode (levar quem atravessa universos), qualquer que seja o ritmo ou a hora de gravar.</summary>
    public Action<WorldState>? DayTurned { get; set; }

    /// <summary>#691: avisado depois do tick que chega a uma hora cheia que não é a virada do dia: quem foge de um universo que acabou chega aos poucos, na hora marcada.</summary>
    public Action<WorldState>? HourTurned { get; set; }

    /// <summary>Roda <paramref name="ticks"/> ticks de 1 hora.</summary>
    public void Run(WorldState world, long ticks)
    {
        for (long i = 0; i < ticks; i++)
            Tick(world);
    }

    /// <summary>Roda <paramref name="ticks"/> ticks de <paramref name="deltaMs"/>.</summary>
    public void Run(WorldState world, long ticks, int deltaMs)
    {
        for (long i = 0; i < ticks; i++)
            Tick(world, deltaMs);
    }

    public void Tick(WorldState world) => Tick(world, WorldMillis.HourTick);

    /// <summary>Avança Δ milissegundos, sem passar da próxima hora cheia (o tick que chegaria depois dela para nela). Δ divide a hora
    /// (<see cref="WorldMillis.IsValidTickDelta"/>). Todo tick despacha os eventos agendados que venceram (instante ≤ agora);
    /// os sistemas rodam no tick que chega à hora cheia.</summary>
    public void Tick(WorldState world, int deltaMs)
    {
        if (!WorldMillis.IsValidTickDelta(deltaMs))
            throw new ArgumentOutOfRangeException(nameof(deltaMs), deltaMs, "Δ precisa dividir a hora (1 a 3.600.000 ms)");
        // #365: o tick inteiro lê um estado só da observação; o escopo que a API grava no meio dele vale no próximo
        world.ObservationRegistry.PinForTick();
        try { TickCore(world, deltaMs); }
        finally { world.ObservationRegistry.UnpinTick(); }
        bool full = world.CurrentDate.MillisecondOfHour == 0;
        if (full && world.CurrentDate.Hour != 0) HourTurned?.Invoke(world);
        if (DayTurned is { } turned && (full && world.CurrentDate.Hour == 0 || world.Multiverse is { PassageOpen: true })) turned(world); // #1166: quem já passou não espera a virada
    }

    private void TickCore(WorldState world, int deltaMs)
    {
        int intoHour = world.CurrentDate.MillisecondOfHour;
        world.TickDeltaMs = deltaMs;
        if (world.PowersArrived)
        {
            TakePowers();
            world.PowersSettled();
        }
        bool fine = world.FineTime;
        if (fine && world.InFineStep is null)
        {
            NpcWakeScheduler.CatchUpOnFineEntry(world); // #594: entrou no passo fino
            LivingWorld.Simulation.Extraordinary.Realtime.PowerWeakness.OnFineEntry(world); // #1155
            LivingWorld.Simulation.Extraordinary.Realtime.PowerSun.OnFineEntry(world); // #1156
        }
        world.NoteStep(fine); // #771: do mundo, não do relógio: salvo no meio da hora e reaberto, ele não entra de novo
        if (world.OpeningPassMs is { } opening) // #290: a hora em que o mundo começa também tem a sua passada (antes a primeira era a da hora seguinte)
        {
            world.ClearOpeningPass();
            if (opening == world.CurrentDate.TotalMilliseconds && intoHour == 0) RunOpeningPass(world);
        }
        world.CurrentDate = world.CurrentDate.AddMilliseconds(Math.Min(deltaMs, WorldMillis.PerHour - intoHour));
        if (world.FineTime || world.AliveNpcIndex.HasPoses || world.AliveNpcIndex.TrackingTravellers || world.AliveNpcIndex.HasHourlyLegs) // AD-197h: quem viaja está na célula da rota (#353: de hora em hora, a ida de horas)
            LivingWorld.Simulation.Behavior.Decision.TravelPose.Refresh(world);
        if (world.CurrentDate.MillisecondOfHour != 0)
        {
            TickInsideHour(world);
            LivingWorld.Simulation.Objects.RoomLighting.Tick(world);
            LivingWorld.Simulation.Objects.Doors.Tick(world); // #325: a porta da rua aberta no calor // #274: a luz que acende sozinha (só com o bloco AutoLight no catálogo)
            return;
        }

        NpcWakeScheduler.PrepareWakeBatch(world, world.CurrentDate.TotalMilliseconds);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);

        bool isDayBoundary = world.CurrentDate.Hour == 0;
        bool isMonthBoundary = isDayBoundary && world.CurrentDate.Day == 0;
        bool isYearBoundary = isMonthBoundary && world.CurrentDate.Month == 0;
        bool isMidshift = world.CurrentDate.Hour == world.CurrentDate.Calendar.HoursPerDay * 10 / 24;

        foreach (var system in systems)
        {
            bool runsThisTick = system.Frequency switch
            {
                TickFrequency.Hourly => true,
                TickFrequency.Daily => isDayBoundary,
                TickFrequency.Monthly => isMonthBoundary,
                TickFrequency.Yearly => isYearBoundary,
                TickFrequency.Midshift => isMidshift,
                _ => throw new ArgumentOutOfRangeException(nameof(system.Frequency)),
            };
            if (runsThisTick)
                system.Tick(world, ctx);
        }

        DispatchDueEvents(world, ctx);
        LivingWorld.Simulation.Objects.RoomLighting.Tick(world);
        LivingWorld.Simulation.Objects.Doors.Tick(world); // #325: a porta da rua aberta no calor // #274
    }

    /// <summary>#290: a passada da hora em que o mundo começa, antes do primeiro tick andar. Todo cheque de hora exata do mundo (despertador,
    /// aviso, falta, conta, busca de vaga) olha a hora que o relógio MOSTRA quando a passada roda; como o tick anda e só então roda, a hora de
    /// começo nunca era olhada e o mundo das 07:00 começava a olhar às 08:00. Roda o que roda toda hora cheia (<see cref="TickFrequency.Hourly"/>)
    /// e, se for a hora, o meio do turno: são estados do instante. Diário, mensal e anual são o fechamento de um período que acabou, e um mundo
    /// que acaba de nascer não tem período atrás de si: esses seguem esperando o primeiro cruzamento de verdade. Nada anda no relógio.</summary>
    private void RunOpeningPass(WorldState world)
    {
        NpcWakeScheduler.PrepareWakeBatch(world, world.CurrentDate.TotalMilliseconds);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        bool isMidshift = world.CurrentDate.Hour == world.CurrentDate.Calendar.HoursPerDay * 10 / 24;
        foreach (var system in systems)
            if (system.Frequency == TickFrequency.Hourly || (isMidshift && system.Frequency == TickFrequency.Midshift))
                system.Tick(world, ctx);
        DispatchDueEvents(world, ctx);
        LivingWorld.Simulation.Objects.RoomLighting.Tick(world);
        LivingWorld.Simulation.Objects.Doors.Tick(world); // #325: a porta da rua aberta no calor
    }

    /// <summary>Tick dentro da hora: despacha os eventos vencidos e, com o passo fino (AD-197c), acorda quem tem despertar vencido
    /// agora e roda para ele os sistemas de <see cref="IRunsBetweenHours"/> (a decisão). Sem nada vencido, só o relógio anda.</summary>
    private void TickInsideHour(WorldState world)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds;
        TickContext? ctx = null;
        if (world.FineTime && _betweenHours.Length > 0)
        {
            NpcWakeScheduler.PrepareWakeBatch(world, nowMs);
            if (world.NpcWakeBatch.Count > 0)
            {
                ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
                foreach (var system in _betweenHours)
                    system.Tick(world, ctx);
            }
        }
        if (world.Scheduler.HasDue(nowMs))
            DispatchDueEvents(world, ctx ?? new TickContext(world, world.Rng, world.Scheduler, sink));
    }

    private void DispatchDueEvents(WorldState world, TickContext ctx)
    {
        long tick = world.CurrentDate.TotalMilliseconds;
        int iterations = 0;
        string? lastSystem = null;

        while (world.Scheduler.HasDue(tick))
        {
            if (++iterations > maxIterationsPerTick)
                throw new TickBudgetExceededException(lastSystem ?? "(desconhecido)", maxIterationsPerTick);

            var due = world.Scheduler.PopDue(tick);
            foreach (var evt in due)
            {
                lastSystem = evt.SystemName;
                if (_byName.TryGetValue(evt.SystemName, out var system))
                    system.HandleEvent(world, ctx, evt);
            }

            world.Scheduler.Release(due);
        }
    }
}
