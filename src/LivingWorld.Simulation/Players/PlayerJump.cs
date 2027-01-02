using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>AD-197u: o pulo do corpo conduzido. O motor decide se o corpo consegue e por quanto tempo fica no ar; a posição na grade
/// não muda (não atravessa parede nem pula prédio). O corpo recusa (<c>conflict:</c>, 409) quando já está no ar, exausto (sono abaixo de
/// <see cref="PlayerRules.JumpMinSleep"/>), ferido demais (saúde abaixo de <see cref="PlayerRules.ExertionMinHealth"/>) ou fraco demais
/// para a mecânica do corpo (<see cref="BodyMechanic"/>: passada curta de criança pequena, peso e fraqueza no custo de movimento;
/// massa muscular baixa de idoso e frágil na capacidade de força). #1441: o tempo no ar sai da altura a que o corpo chega
/// (<see cref="RiseM"/>). Só o necessário vai ao NPC: <see cref="Npc.JumpUntilMs"/>.
/// Determinístico: tudo vem do corpo e do tempo do mundo.</summary>
public static class PlayerJump
{
    private const double Gravity = 9.81, GrownM = 1.7, FitMuscleShare = 0.4; // m
    internal const double FenceM = 0.62; // a cerca do quintal, como o cliente a desenha
    private const double TuckShare = 0.42; // o quanto da própria altura ele encolhe as pernas no alto, com as mãos apoiadas na cerca, descansado e sem carga
    private const int VaultMs = 300; // as mãos apoiadas seguram o corpo por cima da cerca um pouco além do voo

    /// <summary>#1441: a que altura (m) este corpo sobe agora: a do adulto médio (a do <see cref="PlayerRules.JumpAirMs"/>), pelo músculo, pelo tamanho, pelo peso que move, pelo sono e pelo
    /// embalo de quem vem correndo, que sobe um pouco mais. O embalo do poder só conta depois do primeiro trecho feito: antes dele a velocidade sai do passo, que por sua vez pergunta pelo pulo.</summary>
    public static double RiseM(WorldState world, Npc npc)
    {
        double seconds = world.Players.JumpAirMs / 1000.0, grown = Gravity * seconds * seconds / 8;
        bool body = world.BodyRules.Enabled && npc.Weight > 0 && npc.Height > 0;
        double strength = body ? Math.Clamp(npc.MuscleMass / npc.Weight / FitMuscleShare, 0.65, 1.3) : 1, size = body ? Math.Clamp(npc.Height / GrownM, 0.5, 1.15) : 1; // o músculo pelo peso que ele move
        double sprung = npc.Fine is { Run: true } pose and not { HeadingX: 0, HeadingY: 0 } ? 1.25 * Math.Clamp(Math.Sqrt(pose.Cmps is null ? 1 : HighSpeed.SeenMps(world, npc, HighSpeed.MpsOf(world, npc)) / world.Players.RunMaxMps), 1, 3) : 1; // em supervelocidade, até o triplo; com o mundo devagar conta a velocidade que ele vê
        return grown * strength * size * sprung * Able(world, npc);
    }

    /// <summary>O quanto do corpo inteiro ele tem agora (1 = descansado, são e de mãos livres): o ferimento, o sono e o peso que leva.</summary>
    private static double Able(WorldState world, Npc npc)
    {
        double rested = Math.Clamp(npc.Health / 80.0, 0.6, 1) * (0.75 + 0.25 * Math.Clamp(npc.SleepNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) / 60, 0, 1));
        double load = Math.Max(1, LivingWorld.Simulation.Objects.HomeFreight.LoadFactor(world, npc)) * (npc.Arms is { } arms && npc.Weight > 0 ? 1 + arms.Grams / 1000.0 / npc.Weight : 1);
        return rested / load;
    }

    /// <summary>A altura (m) do que ele passa por cima num pulo agora: o que sobe mais as pernas encolhidas, que pesam para quem está cansado, ferido ou carregado.</summary>
    public static double ReachM(WorldState world, Npc npc) => RiseM(world, npc) + TuckShare * npc.Height * Able(world, npc);

    /// <summary>Tempo no ar (ms do relógio do corpo) que ele teria agora (ver <see cref="Refusal"/> para quando nem pula).</summary>
    public static int AirMs(WorldState world, Npc npc) => (int)Math.Round(2000 * Math.Sqrt(2 * RiseM(world, npc) / Gravity));

    /// <summary>#1361: quanto o mundo anda enquanto o corpo vive estes milésimos: quem tem o mundo devagar sobe e cai no tempo dele, e não no do mundo.</summary>
    private static long InWorld(int bodyMs, double percent) => Math.Max(1, (long)Math.Ceiling(bodyMs * percent / 100));

    /// <summary>#1441: está no meio de um pulo que passa por cima de uma cerca de quintal?</summary>
    internal static bool Clears(WorldState world, Npc npc) => npc.JumpUntilMs > 0 && npc.JumpUntilMs + InWorld(VaultMs, HighSpeed.KeptPercent(world, npc)) > world.CurrentDate.TotalMilliseconds && ReachM(world, npc) >= FenceM;

    /// <summary>Pularia uma cerca de quintal agora?</summary>
    internal static bool Clearable(WorldState world, Npc npc) => ReachM(world, npc) >= FenceM && Refusal(world, npc) is null;

    /// <summary>#1441: está no ar por um pulo agora?</summary>
    internal static bool InAir(WorldState world, Npc npc) => npc.JumpUntilMs > world.CurrentDate.TotalMilliseconds;

    /// <summary>Por que o corpo não pula agora, ou nulo se pula.</summary>
    public static string? Refusal(WorldState world, Npc npc)
    {
        var rules = world.Players;
        long now = world.CurrentDate.TotalMilliseconds;
        if (LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Aloft(world, npc)) return $"{PlayerCommands.Conflict} jump: {npc.Name} já está no ar"; // ADR-0073
        if (now < npc.JumpUntilMs) return $"{PlayerCommands.Conflict} jump: ainda no ar (faltam {npc.JumpUntilMs - now} ms)";
        if (npc.SleepNeed.ValueAtMs(now) < rules.JumpMinSleep) return $"{PlayerCommands.Conflict} jump: {npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("exausto", "exausta", npc.Sex)}";
        if (npc.Health < rules.ExertionMinHealth) return $"{PlayerCommands.Conflict} jump: {npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("ferido ou fraco", "ferida ou fraca", npc.Sex)} demais";
        if (npc.AgeYears(world.CurrentDate) < rules.JumpMinAgeYears) return $"{PlayerCommands.Conflict} jump: {npc.Name} ainda é pequeno demais para pular";
        if (npc.AgeYears(world.CurrentDate) > rules.JumpMaxAgeYears) return $"{PlayerCommands.Conflict} jump: {npc.Name} já não tem idade para pular";
        if (BodyMechanic.MovementCostMultiplier(world, npc) > rules.JumpMaxBodyCost)
            return $"{PlayerCommands.Conflict} jump: {npc.Name} é pequeno ou pesado demais para pular";
        if (BodyMechanic.WorkCapacityMultiplier(world, npc) < rules.JumpMinCapacity)
            return $"{PlayerCommands.Conflict} jump: {npc.Name} não tem força para pular";
        return null;
    }

    /// <summary>O corpo pula: gasta sono, fica no ar por <see cref="AirMs"/> e devolve esse tempo, no relógio dele.</summary>
    public static Result<int> Jump(WorldState world, Npc npc)
    {
        if (Refusal(world, npc) is { } refused) return Result<int>.Fail(refused);
        long now = world.CurrentDate.TotalMilliseconds;
        int air = AirMs(world, npc);
        npc.Jump(now + InWorld(air, HighSpeed.ScalePercent(world)), world.Players.JumpSleepCost, now);
        return Result<int>.Ok(air);
    }
}
