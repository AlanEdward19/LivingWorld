using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>Ritmo do mundo sem jogador conectado (ADR-0050, decisão do dono de 2026-11-23: padrão rápido, o ritmo do admin).</summary>
public enum IdleRhythm
{
    /// <summary>Uma hora de mundo por tick, na velocidade do laço que o admin escolhe (o de sempre).</summary>
    Fast = 0,

    /// <summary>Tempo real na escala do mundo, como se houvesse jogador.</summary>
    RealTime = 1,
}

/// <summary>Ritmo do relógio e passo fino com jogador (AD-197c, ADR-0050). Dado de cenário, por mundo: <c>{"Players": {"Time":
/// {"TimeScale": 12, "IdleRhythm": "RealTime"}}}</c>. <see cref="FineDecisions"/> falso (<c>LW_AD197C=off</c>) deixa o Δ fino
/// andar só o relógio, como na AD-197b.</summary>
public sealed record TimeRules
{
    /// <summary>Tempo de mundo por tempo real com jogador conectado. 1 = 1:1 (o padrão do dono); 12 = um dia em duas horas reais.</summary>
    public double TimeScale { get; init; } = 1.0;

    /// <summary>O que o mundo faz quando ninguém está conectado.</summary>
    public IdleRhythm IdleRhythm { get; init; } = IdleRhythm.Fast;

    /// <summary>Período real do tick fino, em ms reais (20 ticks por segundo). O Δ de mundo é este × <see cref="TimeScale"/>.</summary>
    public int FineTickRealMs { get; init; } = 50;

    /// <summary>Horas de mundo por segundo real quando o tempo é acelerado (sono acelerado, jogador sozinho parado; uma hora por tick).</summary>
    public double AcceleratedHoursPerSecond { get; init; } = 8;

    /// <summary>Decisão, ação e rota dos NPCs com granulação fina quando Δ é menor que a hora (AD-197c).</summary>
    public bool FineDecisions { get; init; } = true;

    /// <summary>Déficit (0–100) de fome ou sede que acorda quem dorme acelerado: o mesmo limiar em que a necessidade de
    /// sobrevivência deixa de competir como preferência na decisão (<c>BehaviorDecisionSystem.CriticalDeficit</c>).</summary>
    public int CriticalNeedDeficit { get; init; } = 80;

    /// <summary>#1187: déficit (0–100) de sede, fome ou sono em que o personagem próprio que espera a ordem ouve o primeiro aviso, antes do perigo
    /// (<see cref="CriticalNeedDeficit"/>). Nulo = 60.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? EarlyNeedDeficit { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public int EarlyDeficit => EarlyNeedDeficit ?? Math.Min(60, CriticalNeedDeficit);

    /// <summary>#1187: sensação (°C) da noite ao relento abaixo da qual o personagem próprio sem teto ouve o primeiro aviso do frio, antes da geada
    /// que mata (abaixo de 0). Nulo = 8.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? EarlyColdNightC { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public double EarlyColdC => EarlyColdNightC ?? 8;

    /// <summary>#1187: com um jogador sozinho, o tempo volta a 1× no primeiro aviso e para no perigo do corpo que espera a ordem. Nulo = sim.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? HoldOnDanger { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public bool HoldsOnDanger => HoldOnDanger ?? true;

    /// <summary>Temperatura do lugar (°C) a partir da qual quem dorme acorda queimando: o motor ainda não tem incêndio, só o calor
    /// do lugar (clima, poder de temperatura). 50 °C queima a pele em minutos (escolha do modelo).</summary>
    public double BurnTemperatureC { get; init; } = 50;

    /// <summary>Afeição (0–100) de quem, conversando ao lado, chama quem dorme: quem mora junto sempre chama; de fora, só um conhecido
    /// próximo, não um estranho.</summary>
    public double CallerAffection { get; init; } = 30;

    /// <summary>#261: as velocidades que o jogador escolhe, em vezes o ritmo do mundo (1 = tempo real, o padrão). Dado do cenário
    /// (<c>Players.Time.Speeds: [1, 3, 10, 60, 300]</c>); 0 é sempre a pausa. #535 (AD-391): é a régua única de jogador e observador; nula, vale
    /// <see cref="DefaultSpeeds"/> (ou 1 até <see cref="MaxPlayerSpeedValue"/>, quando o cenário antigo só dá o teto).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Speeds { get; init; }

    /// <summary>#260 (compatível): o teto da lista antiga 1..N; vale só quando <see cref="Speeds"/> não vem. Nulo = 3 e some do JSON.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxPlayerSpeedValue { get; init; }

    /// <summary>#1466: os ritmos longos depois do pulo, na ordem da régua (<see cref="LongPace.Read"/>: <c>day</c>, <c>week</c>, <c>month</c>, <c>year</c>,
    /// <c>max</c>, <c>3 month</c>…). Nulo = <see cref="LongPace.Defaults"/>; lista vazia desliga.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? LongPaces { get; init; }

    /// <summary>#1466: os ritmos longos no calendário do mundo (a lista já foi conferida ao carregar o cenário).</summary>
    public IReadOnlyList<LongPace> LongPacesOn(WorldCalendar calendar) =>
        LongPace.Read((IReadOnlyList<string>?)LongPaces ?? LongPace.Defaults, calendar) is { IsSuccess: true, Value: { } paces } ? paces : [];

    /// <summary>#261: o maior Δ do tick em velocidade alta (ms de mundo). Acima disso o motor roda MAIS ticks por segundo em vez de Δ maior,
    /// e andar do corpo, usos, interações e sono seguem corretos (nada pula mais que isto). Nulo = 2000.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxStepMsValue { get; init; }

    /// <summary>#261: com Δ acima disto o corpo não anda por WASD (o comando chega a cada ~0,1 s reais, em mundo são minutos): só por ordem ou rota do
    /// motor (usar móvel, interação, ir até). Nulo = 500 (até 10× no padrão).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? WalkMaxStepMsValue { get; init; }

    /// <summary>#274: o maior Δ do tick com um corpo conduzido quando o tempo é acelerado (pulo, admin, "parado"). O passo de uma hora deixava cada cuidado (banho, vaso, cozinha) ocupar a hora
    /// inteira e o corpo livre e o parceiro chegavam a sono 0 e saúde 0 em 4 dias: acima disto o motor roda mais ticks (o mesmo passo fino do tempo real, só mais rápido). Nulo = 300000 (5 min).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? AcceleratedStepMsValue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public int AcceleratedStepMs => Math.Clamp(AcceleratedStepMsValue ?? 300_000, 50, WorldMillis.PerHour);

    /// <summary>#274: o Δ que o motor usa de fato quando o pedido é <paramref name="deltaMs"/> com corpo conduzido: o maior divisor dele que não passa de <see cref="AcceleratedStepMs"/>, e quantos
    /// ticks isso dá por tick pedido. Sem decisão fina ou com Δ já pequeno, o pedido é mantido.</summary>
    public (int StepMs, int Ticks) CapStep(int deltaMs)
    {
        if (!FineDecisions || deltaMs <= AcceleratedStepMs) return (deltaMs, 1);
        int step = 1;
        for (int d = 1; (long)d * d <= deltaMs; d++)
        {
            if (deltaMs % d != 0) continue;
            if (d <= AcceleratedStepMs && d > step) step = d;
            int pair = deltaMs / d;
            if (pair <= AcceleratedStepMs && pair > step) step = pair;
        }

        return (step, deltaMs / step);
    }

    [System.Text.Json.Serialization.JsonIgnore] public int MaxStepMs => Math.Clamp(MaxStepMsValue ?? 2000, 50, WorldMillis.PerHour);
    [System.Text.Json.Serialization.JsonIgnore] public int WalkMaxStepMs => WalkMaxStepMsValue ?? 500;

    /// <summary>#261: a maior velocidade (vezes o ritmo do mundo) em que o corpo ainda anda por WASD: a do Δ de <see cref="WalkMaxStepMs"/>. Acima, só por ordem do motor.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int WalkMaxSpeed => (int)Math.Max(1, Math.Floor(WalkMaxStepMs / Math.Max(1.0, FineTickRealMs * TimeScale)));

    /// <summary>#535 (AD-391): a régua de todo mundo que não declara a sua, a mesma do sandbox: 1× é tempo real (1 s de jogo por s), 300× são
    /// 5 min de jogo por s. Igual em observador, Vila e Sandbox; acima dela, o pulo (<see cref="AcceleratedHoursPerSecond"/>).</summary>
    public static readonly IReadOnlyList<int> DefaultSpeeds = [1, 3, 10, 60, 300];

    /// <summary>A lista efetiva (crescente, sem repetir, de 1 em diante, até 8 botões: a tecla seguinte é a do pulo).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<int> SpeedList => Speeds is { Length: > 0 } s
        ? s.Where(v => v >= 1).Distinct().OrderBy(v => v).Take(8).ToArray()
        : MaxPlayerSpeedValue is { } top ? Enumerable.Range(1, Math.Clamp(top, 1, 8)).ToArray() : DefaultSpeeds;

    [System.Text.Json.Serialization.JsonIgnore] public int MaxPlayerSpeed => SpeedList.Max();

    /// <summary>Velocidade válida: 0 (pausa) ou uma da lista.</summary>
    public bool IsValidSpeed(int speed) => speed == 0 || SpeedList.Contains(speed);

    /// <summary>#261: o plano do tick na velocidade do jogador: o Δ (limitado por <see cref="MaxStepMs"/>) e os ticks por segundo real que
    /// fazem o mundo andar <c>speed</c> segundos por segundo.</summary>
    public (int DeltaMs, double TicksPerSecond) SpeedPlan(int speed)
    {
        int delta = FineDeltaMs(Math.Max(1, speed), MaxStepMs);
        double worldMsPerRealSecond = 1000.0 * TimeScale * Math.Max(1, speed);
        return (delta, Math.Max(1000.0 / Math.Max(1, FineTickRealMs), worldMsPerRealSecond / delta));
    }

    /// <summary>#1163: o plano do tick com o mundo a <paramref name="percent"/>% do tempo: o mesmo número de ticks por segundo real, cada um com menos mundo, para
    /// quem corre continuar a dirigir o corpo em cada curva.</summary>
    public (int DeltaMs, double TicksPerSecond) SlowPlan(double percent)
    {
        double share = Math.Clamp(percent, 0.5, 100) / 100;
        int delta = DivisorNear(FineTickRealMs * TimeScale * share, MaxStepMs);
        return (delta, 1000.0 * TimeScale * share / delta);
    }

    public static readonly TimeRules Default = new();

    /// <summary>O Δ de mundo do tick fino: <see cref="FineTickRealMs"/> × <see cref="TimeScale"/>, ajustado ao divisor da hora mais
    /// próximo (o tick nunca atravessa a hora cheia).</summary>
    public int FineDeltaMs() => FineDeltaMs(1.0);

    /// <summary>#260: o mesmo Δ com a velocidade do jogador (1, 2 ou 3 vezes o ritmo do mundo), como o 1×/2×/3× do The Sims.</summary>
    public int FineDeltaMs(double speed) => FineDeltaMs(speed, WorldMillis.PerHour);

    /// <summary>#261: o Δ da velocidade, nunca acima de <paramref name="maxMs"/> (ainda um divisor da hora).</summary>
    public int FineDeltaMs(double speed, int maxMs)
    {
        return DivisorNear(FineTickRealMs * TimeScale * Math.Max(1.0, speed), maxMs);
    }

    private static int DivisorNear(double ms, int maxMs)
    {
        double wanted = Math.Clamp(ms, 1, Math.Min(maxMs, WorldMillis.PerHour));
        int best = 1;
        double bestGap = double.MaxValue;
        for (int d = 1; (long)d * d <= WorldMillis.PerHour; d++)
        {
            if (WorldMillis.PerHour % d != 0) continue;
            foreach (int candidate in (ReadOnlySpan<int>)[d, WorldMillis.PerHour / d])
            {
                if (candidate > maxMs) continue;
                double gap = Math.Abs(candidate - wanted);
                if (gap < bestGap || (gap == bestGap && candidate < best)) { best = candidate; bestGap = gap; }
            }
        }
        return best;
    }
}
