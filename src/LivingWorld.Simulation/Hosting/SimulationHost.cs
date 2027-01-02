using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Hosting;

/// <summary>Controles do hospedeiro: pausa, velocidade, avanço rápido. Nada aqui é
/// estado do mundo — por isso não aparece em <see cref="WorldState"/> nem no snapshot.</summary>
public sealed class SimulationHost(WorldHost host)
{
    /// <summary>Teto de uma pausa de admin: 30 dias reais (ADR-0015, risco de admin distraído congelar o mundo; #1033: tempo real, não voltas do laço).</summary>
    public const int MaxAdminPauseDays = 30;

    /// <summary>Teto padrão quando o admin não informa: 7 dias reais.</summary>
    public const int DefaultAdminPauseDays = 7;

    /// <summary>#1033: a pausa de quem joga ou observa dura até ele continuar; só um cliente sem dar sinal por tantas horas reais (caiu) a solta.</summary>
    public const int SilentClientHours = 1;

    public bool IsPaused { get; private set; }

    /// <summary>ADR-0050 (adendo): este servidor foi ligado pelo jogo, e enquanto ninguém está num mundo (o menu) o tempo não passa. Falso num servidor só de
    /// simulação: lá o mundo anda sem ninguém.</summary>
    public bool WaitsAtMenu { get; init; }

    /// <summary>O relógio espera alguém entrar (num corpo ou só olhando) ou uma ordem de tempo. Não é pausa: quem entra joga, sem ser recusado.</summary>
    public bool AwaitsEntry { get; private set; }

    /// <summary>Ninguém está no mundo: num servidor de jogo, o relógio espera.</summary>
    public void Empty() => AwaitsEntry = WaitsAtMenu;

    /// <summary>Alguém entrou.</summary>
    public void Enter() => AwaitsEntry = false;

    /// <summary>O mundo acabou de ser aberto ou criado e ainda não se entrou nele: parado, à espera da entrada ou, num servidor sem menu, de quem o solte.</summary>
    public void Park()
    {
        Resume(); // descarta o teto de pausa do mundo anterior
        if (WaitsAtMenu) Empty();
        else Pause();
    }
    public double TicksPerSecond { get; private set; } = 1.0;

    /// <summary>Pausa de admin em vigor (quem, por quê, desde quando e por quanto tempo real); nulo na pausa comum.</summary>
    public AdminPauseState? AdminPause { get; private set; }

    /// <summary>Chamado quando o teto vence e a simulação retoma sozinha (a auditoria registra o fato).</summary>
    public Action<AdminPauseState>? OnPauseExpired { get; set; }

    private double _pausedMs;
    private volatile bool _signal;

    public void Pause()
    {
        IsPaused = true; // não mexe em AdminPause: uma pausa comum nunca remove o teto de uma pausa de admin
    }

    public void Resume()
    {
        IsPaused = AwaitsEntry = false;
        AdminPause = null;
        _pausedMs = 0;
    }

    /// <summary>Pausa com teto: retoma sozinha depois de <paramref name="maxTicks"/> horas de tempo real, seja qual for a velocidade do laço
    /// (#1033: contava voltas, e a 20 por segundo os 7 dias duravam 8 s). <paramref name="whileSignalled"/>: o tempo conta desde o último
    /// <see cref="SignalPause"/>, e a pausa dura enquanto quem a pediu estiver lá.</summary>
    public void PauseFor(string actor, string reason, long maxTicks, long worldTick, bool whileSignalled = false)
    {
        IsPaused = true;
        _pausedMs = 0;
        _signal = false;
        AdminPause = new AdminPauseState(actor, reason, worldTick, maxTicks, whileSignalled);
    }

    /// <summary>#1033: quem tem o controle do tempo deu sinal (de qualquer thread): o prazo da pausa dele recomeça.</summary>
    public void SignalPause() => _signal = true;

    /// <summary>Passaram <paramref name="realMs"/> de tempo real com a simulação pausada. Devolve verdadeiro se o teto venceu e retomou.</summary>
    public bool CountPausedTime(double realMs)
    {
        if (!IsPaused || AdminPause is not { } pause) return false;
        _pausedMs = pause.WhileSignalled && _signal ? 0 : _pausedMs + realMs;
        _signal = false;
        if (_pausedMs < pause.MaxTicks * (double)WorldMillis.HourTick) return false;

        Resume();
        OnPauseExpired?.Invoke(pause);
        return true;
    }

    public void SetSpeed(double ticksPerSecond)
    {
        if (ticksPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(ticksPerSecond), ticksPerSecond, "Velocidade deve ser positiva.");
        TicksPerSecond = ticksPerSecond;
        Enter();
    }

    /// <summary>AD-197c: o hospedeiro escolhe o Δ e a velocidade do laço pelo ritmo do mundo (<see cref="RhythmPlan"/>). Falso
    /// (<c>LW_AD197C=off</c>): o Δ é o que o admin pediu, como na AD-197b.</summary>
    public bool AutoRhythm { get; set; } = true;

    /// <summary>AD-197c: o admin acelerou o mundo (sempre pode, com ou sem jogador): uma hora por tick.</summary>
    public bool Accelerated { get; private set; }

    /// <summary>AD-197c: Δ fixado pelo admin (<c>POST /simulation/tick-delta</c>), acima do ritmo automático; nulo = automático.</summary>
    public int? ManualDeltaMs { get; private set; }

    /// <summary>O plano do último ciclo (modo, Δ e velocidade do laço).</summary>
    public RhythmPlan LastPlan { get; private set; } = new(RhythmMode.Fast, WorldMillis.HourTick, 1.0);

    /// <param name="rung">#1466: o ritmo longo em que o admin acelera (com vários jogadores, só ele pode); <see cref="SkipRung"/> = o do pulo.</param>
    public void SetAccelerated(bool on, int rung = SkipRung)
    {
        (Accelerated, _acceleratedRung) = (on, rung);
        Enter();
    }

    private int _acceleratedRung = SkipRung;

    /// <summary>#1466: o que os controles do tempo pedem agora, para devolver depois de um avanço.</summary>
    public (bool Accelerated, int Rung, int? ObserverSpeed) Controls
    {
        get => (Accelerated, _acceleratedRung, ObserverSpeed);
        set => (Accelerated, _acceleratedRung, ObserverSpeed) = value;
    }

    /// <summary>Velocidades que o jogador escolhe (#260): 0 pausa, 1 normal, 2 e 3 vezes o ritmo do mundo. Os valores vêm de dado
    /// (<see cref="TimeRules.MaxPlayerSpeed"/>); aqui só se guarda a escolha.</summary>
    public int PlayerSpeed { get; private set; } = 1;

    /// <summary>#260: a velocidade que vale agora: a do jogador só quando um único jogador conduz um corpo (com dois, o relógio é de todos
    /// e volta a 1×).</summary>
    public int EffectiveSpeed(WorldState world) => PlayerService.PlayersPresent(world) == 1 ? PlayerSpeed : 1;

    /// <summary>O mundo está parado pela pausa do jogador (velocidade 0 com ele sozinho).</summary>
    public bool PlayerPaused(WorldState world) => AutoRhythm && ManualDeltaMs is null && EffectiveSpeed(world) == 0;

    /// <summary>Escolhe a velocidade do jogador; a validação (só quem joga sozinho, valor do dado) é de <see cref="PlayerService.SetSpeed"/>.</summary>
    public void SetPlayerSpeed(int speed)
    {
        PlayerSpeed = speed;
        HeldForCare = false;
    }

    /// <summary>#1187: o tempo parou pelo perigo do corpo que espera a ordem (não foi o jogador que pausou): uma ordem dele o solta.</summary>
    public bool HeldForCare { get; private set; }

    private readonly Dictionary<string, CareLevel> _warned = new(StringComparer.Ordinal);
    private long _warnedBody;

    /// <summary>#1187: o jogador deu uma ordem: o tempo que o perigo parou volta a correr a 1×.</summary>
    public void ReleaseCareHold()
    {
        if (HeldForCare) SetPlayerSpeed(1);
    }

    /// <summary>#1187: com um jogador sozinho, cada perigo do corpo que espera a ordem age no tempo uma vez por degrau: o primeiro aviso o traz a 1×
    /// (salvo quem dorme), o perigo o para. O que melhorou volta a contar do começo.</summary>
    private void WatchCare(WorldState world, PlayerService players, Action? beforeRecord)
    {
        if (!world.Players.Time.HoldsOnDanger || !AutoRhythm || ManualDeltaMs is not null || PlayerService.SoleBody(world) is not { } npc) { _warned.Clear(); return; }
        if (_warnedBody != npc.Id.Value) { _warned.Clear(); _warnedBody = npc.Id.Value; }
        var now = CareWatch.Of(world, npc);
        if (now.Count == 0) { _warned.Clear(); return; }
        var worst = CareLevel.None;
        foreach (var (id, level) in now)
            if (level > _warned.GetValueOrDefault(id) && level > worst) worst = level;
        _warned.Clear();
        foreach (var (id, level) in now) _warned[id] = level;
        bool sleeping = players.Skip is { Sleeping: true };
        if (worst == CareLevel.None || (worst == CareLevel.Early && sleeping)) return;
        if (players.Skip is not null)
        {
            beforeRecord?.Invoke();
            players.EndSkip(world, worst == CareLevel.Early ? "aviso" : "perigo");
        }
        if (worst == CareLevel.Early) { if (PlayerSpeed > 1) PlayerSpeed = 1; return; }
        PlayerSpeed = 0;
        HeldForCare = true;
    }

    public void SetManualDelta(int? deltaMs, bool followRun = false)
    {
        (ManualDeltaMs, _followRun) = (deltaMs, followRun && deltaMs is not null);
        Enter();
    }

    /// <summary>#1505: com o Δ fixado, o mundo ainda desacelera para quem corre: a gravação mostra a corrida como o jogo a mostra.</summary>
    private bool _followRun;

    /// <summary>#535 (AD-391): o degrau do pulo na régua do tempo (a tecla depois da última velocidade): o mundo corre em horas por segundo.</summary>
    public const int SkipRung = -1;

    /// <summary>#535 (AD-391): o degrau da régua que o observador escolheu (uma velocidade de <see cref="TimeRules.SpeedList"/>, em vezes o tempo
    /// real, <see cref="SkipRung"/> ou um ritmo longo, <see cref="LongPace"/>); nulo = o ritmo ocioso do mundo (<see cref="TimeRules.IdleRhythm"/>, ADR-0050). Só vale sem jogador: com
    /// alguém conduzindo um corpo o relógio é o dele.</summary>
    public int? ObserverSpeed { get; private set; }

    public void SetObserverSpeed(int? speed)
    {
        ObserverSpeed = speed;
        if (speed is not null) Accelerated = false; // o observador escolheu um degrau: o acelerado do admin cede a ele
    }

    /// <summary>#535 (AD-391): horas de mundo por segundo real no pulo (o mesmo para jogador e observador): a do acelerado do mundo, ou a do laço
    /// do admin se for maior.</summary>
    public double SkipHoursPerSecond(WorldState world) => Math.Max(TicksPerSecond, world.Players.Time.AcceleratedHoursPerSecond);

    /// <summary>#535 (AD-391): o degrau da régua em vigor agora para quem olha a tela: <see cref="SkipRung"/> quando o mundo corre em horas
    /// (pulo, acelerado ou o ritmo rápido ocioso); com jogador, a velocidade dele; sem, a do observador ou 1 (tempo real ocioso).</summary>
    public int Rung(WorldState world, PlayerService players)
    {
        if (LongPaceNow(world, players) is { } pace) return pace.Rung;
        var mode = Plan(world, players).Mode;
        if (mode is RhythmMode.Accelerated or RhythmMode.Fast) return SkipRung;
        if (PlayerService.PlayersPresent(world) > 0) return EffectiveSpeed(world);
        return ObserverSpeed is > 0 and var chosen ? chosen : 1;
    }

    /// <summary>#1466: o ritmo longo em vigor: o do admin que acelera ou, sem jogador, o do observador. O pulo de quem joga segue no ritmo dele.</summary>
    public LongPace? LongPaceNow(WorldState world, PlayerService players)
    {
        if (!AutoRhythm || ManualDeltaMs is not null) return null;
        int rung = Accelerated ? _acceleratedRung : players.Skip is null && PlayerService.PlayersPresent(world) == 0 ? ObserverSpeed ?? 0 : 0;
        if (rung > LongPace.FirstRung) return null;
        foreach (var pace in world.Players.Time.LongPacesOn(world.Calendar))
            if (pace.Rung == rung) return pace;
        return null;
    }

    /// <summary>#256: criar ou abrir outro mundo larga o que o admin fixou no mundo anterior (Δ manual e acelerado). Sem isto o Δ de
    /// uma sessão de teste sobrevivia ao mundo novo e o jogador via o relógio correr mesmo em tempo real.</summary>
    public void ResetRhythmOverrides()
    {
        SetManualDelta(null);
        SetAccelerated(false);
        PlayerSpeed = 1;
        ObserverSpeed = null;
        HeldForCare = false;
        _warned.Clear();
    }

    /// <summary>#1163: quanto do tempo de todos (0 a 1) o mundo anda agora porque quem joga corre; nulo = o de sempre. Para a tela.</summary>
    public double? WorldScale(WorldState world, PlayerService players) =>
        AutoRhythm && (ManualDeltaMs is null || _followRun) && !Accelerated && players.Skip is null && EffectiveSpeed(world) == 1 && world.Players.Time.FineDecisions
        && HighSpeed.ScalePercent(world) is < 100 and var percent ? percent / 100 : null;

    /// <summary>O ritmo agora (ADR-0050, decisão 3): Δ fixado pelo admin; acelerado (admin, ou o pulo de quem joga sozinho): uma
    /// hora por tick; com jogador: tempo real na escala do mundo (<see cref="TimeRules.TimeScale"/>); sem ninguém: o
    /// <see cref="TimeRules.IdleRhythm"/> do mundo (padrão rápido, o ritmo do admin).</summary>
    public RhythmPlan Plan(WorldState world, PlayerService players)
    {
        if (!AutoRhythm) return new RhythmPlan(RhythmMode.Manual, players.Log.TickDeltaMs, TicksPerSecond);
        var time = world.Players.Time;
        bool body = PlayerService.PlayersPresent(world) > 0 || LivingWorld.Simulation.Objects.HomeLife.Catalog(world) is not null; // #274/#275: com corpo conduzido, ou numa casa com vida (necessidades do catálogo), o passo acelerado não passa do dado: o de uma hora fazia o casal morrer de descuido
        if (ManualDeltaMs is { } manual)
        {
            if (WorldScale(world, players) is { } slow)
            {
                var (runStep, runTicks) = time.SlowPlan(slow * 100);
                return new RhythmPlan(RhythmMode.Manual, runStep, runTicks * TicksPerSecond * manual / (1000 * time.TimeScale)); // o mesmo ritmo fixado, vezes a escala
            }
            var (manualStep, manualTicks) = body ? time.CapStep(manual) : (manual, 1);
            return new RhythmPlan(RhythmMode.Manual, manualStep, TicksPerSecond * manualTicks);
        }

        bool alone = PlayerService.PlayersPresent(world) == 0;
        if (Accelerated || players.Skip is not null || (alone && ObserverSpeed <= SkipRung)) // #535: o pulo do observador é o mesmo do jogador
        {
            var (step, ticks) = body ? time.CapStep(WorldMillis.HourTick) : (WorldMillis.HourTick, 1);
            if (LongPaceNow(world, players) is { } pace) // #1466: os mesmos ticks do pulo, só mais por segundo real
                return new RhythmPlan(RhythmMode.Accelerated, step, (pace.HoursPerSecond ?? double.PositiveInfinity) * ticks, Long: true);
            return new RhythmPlan(RhythmMode.Accelerated, step, SkipHoursPerSecond(world) * ticks);
        }

        // #535 (AD-391): sem jogador, o degrau do observador anda na mesma régua do jogador (1× = tempo real)
        int speed = alone && ObserverSpeed is > 0 and var chosen ? chosen : EffectiveSpeed(world);
        double scale = !alone && speed == 1 && time.FineDecisions ? HighSpeed.ScalePercent(world) : 100; // #1163: o poder de quem joga sozinho segura o relógio de todos
        var (stepMs, tps) = scale < 100 ? time.SlowPlan(scale) : time.SpeedPlan(Math.Max(1, speed));
        var real = new RhythmPlan(RhythmMode.RealTime, stepMs, tps);
        if (!alone || ObserverSpeed is > 0) return real;
        return time.IdleRhythm == IdleRhythm.RealTime ? real : new RhythmPlan(RhythmMode.Fast, WorldMillis.HourTick, TicksPerSecond);
    }

    /// <summary>Um ciclo do relógio (AD-197c): encerra o pulo de tempo que tem de acabar, troca o Δ se o ritmo mudou (as duas coisas
    /// no registro do jogador, para o replay) e anda um tick. <paramref name="beforeRecord"/> é chamado antes de qualquer registro
    /// (quem persiste fixa a base do registro antes de o mundo mudar).</summary>
    public RhythmPlan Cycle(PlayerService players, Action? beforeRecord = null)
    {
        var world = host.Current;
        if (AutoRhythm && players.SkipEnding(world) is { } reason)
        {
            beforeRecord?.Invoke();
            players.EndSkip(world, reason);
        }
        var plan = Adopt(world, players, beforeRecord);
        host.Clock.Tick(world, plan.DeltaMs);
        if (world.SlowRequested) // #272: a campainha tocou para o jogador: o tempo volta a 1× (o jogador ouve e atende antes de o visitante desistir)
        {
            world.SlowRequested = false;
            if (PlayerSpeed > 1) PlayerSpeed = 1;
        }

        WatchCare(world, players, beforeRecord);
        LastPlan = plan;
        return plan;
    }

    /// <summary>#600: o mundo passa já ao Δ do ritmo em vigor, sem andar um tick. Quem acaba de entrar num corpo age no passo fino antes do
    /// primeiro tick (o guia aberto segura o relógio): sem isto o primeiro uso de um móvel via o Δ de uma hora de quando não havia ninguém.</summary>
    public void AdoptRhythm(PlayerService players, Action? beforeRecord = null)
    {
        Enter();
        if (!host.Current.FineTime) Adopt(host.Current, players, beforeRecord); // já no passo fino, o Δ em vigor fica: quem o troca é o próximo tick
    }

    private RhythmPlan Adopt(WorldState world, PlayerService players, Action? beforeRecord)
    {
        var plan = Plan(world, players);
        if (plan.DeltaMs == players.Log.TickDeltaMs && plan.DeltaMs == world.TickDeltaMs) return plan;
        if (plan.DeltaMs != players.Log.TickDeltaMs) beforeRecord?.Invoke();
        players.SetTickDelta(world, "host", plan.DeltaMs);
        return plan;
    }

    /// <summary>Avanço rápido: roda N ticks imediatamente, sem esperar tempo real e
    /// independente de pausa — é uma ação explícita do host, não o loop de tempo real.</summary>
    public void FastForward(long ticks) => host.Clock.Run(host.Current, ticks);

    /// <summary>Avança exatamente a duração de um ano do calendário do mundo atual.</summary>
    public void FastForwardOneYear() => FastForward(host.Current.Calendar.HoursPerYear);
}

/// <summary>Modo do relógio (AD-197c): rápido (uma hora por tick, sem jogador), tempo real (Δ fino na escala do mundo), acelerado
/// (admin ou pulo de quem joga sozinho) ou manual (Δ fixado pelo admin, ou ritmo automático desligado).</summary>
public enum RhythmMode { Fast, RealTime, Accelerated, Manual }

/// <summary>Δ do tick e velocidade do laço (ticks por segundo real) de um ciclo. <paramref name="Long"/> (#1466): um ritmo longo, em que o laço roda
/// quantos ticks couberem (<paramref name="TicksPerSecond"/> é o teto pedido; infinito = o máximo da máquina).</summary>
public readonly record struct RhythmPlan(RhythmMode Mode, int DeltaMs, double TicksPerSecond, bool Long = false);

/// <summary>Pausa global de admin (ADR-0015): estado do hospedeiro, fora do snapshot e do hash. <see cref="MaxTicks"/>: horas de tempo real até
/// soltar sozinha, contadas da pausa ou, com <see cref="WhileSignalled"/>, do último sinal do cliente (#1033).</summary>
public sealed record AdminPauseState(string Actor, string Reason, long PausedAtTick, long MaxTicks, bool WhileSignalled = false);
