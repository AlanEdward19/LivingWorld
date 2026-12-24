using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>O que uma tentativa deu: o resultado, o instante a que se chega de fato e a saúde que custou.</summary>
public readonly record struct CrossingAttempt(ResolutionResult Result, long? ToMs, int Injury)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Opened => Result is not (ResolutionResult.Failure or ResolutionResult.CriticalFailure);
}

/// <summary>A inércia da história (ADR-0008, ADR-0068): voltar é tanto mais difícil quanto mais longe e quanto mais aconteceu no caminho.
/// Quem atravessa por poder ou artefato rola contra ela; o erro machuca, e nunca mata sozinho.</summary>
public static class CrossingRoll
{
    /// <summary>A dificuldade de voltar a <paramref name="toMs"/> (nulo = ir a outro universo: não há história a vencer).</summary>
    public static int Difficulty(WorldState world, long? toMs)
    {
        var rules = world.Multiverse!.Rules.Travel;
        if (toMs is not { } to) return Math.Min(rules.BaseDifficulty, rules.MaxDifficulty);
        long now = world.CurrentDate.TotalMilliseconds;
        double decades = Math.Max(0, now - to) / (10.0 * world.Calendar.HoursPerYear * WorldMillis.PerHour);
        var written = world.Books.Where(b => !b.Lost).Select(b => b.CarriesReportId).ToHashSet();
        var recorded = world.Reports.Where(r => written.Contains(r.Id)).Select(r => r.OriginFactId).ToHashSet();
        long fromTick = WorldMillis.ToHourFloor(to);
        double weight = 0;
        foreach (var fact in world.Facts)
            if (fact.Tick > fromTick) weight += fact.Significance * (recorded.Contains(fact.Id) ? 1 + rules.WrittenBonus : 1);
        double difficulty = rules.BaseDifficulty + rules.PerDecade * decades + rules.FactWeight * Math.Sqrt(weight);
        return (int)Math.Min(rules.MaxDifficulty, Math.Round(difficulty));
    }

    /// <summary>A dificuldade para <paramref name="npc"/>, de onde está: perto da marca de outra passagem (#1166) o caminho cede mais fácil.</summary>
    public static int Difficulty(WorldState world, long? toMs, Npc npc) => Math.Max(0, Difficulty(world, toMs) - PassageGround.EaseAt(world, npc));

    /// <summary>A chance (0 a 1) de cada resultado de <see cref="Attempt"/> com esta dificuldade. Nada é sorteado.</summary>
    public static double Chance(ResolutionResult result, int difficulty) => Resolver.D20Chance(result, difficulty, 0, VarianceProfile.Dramatico("multiverse"));

    /// <summary>Rola e cobra: falha fere, a crítica fere o dobro, e o sucesso parcial fere e (na volta no tempo) erra o instante. O sorteio
    /// é um stream só desta tentativa: nenhum outro sorteio do mundo se desloca.</summary>
    public static CrossingAttempt Attempt(WorldState world, TickContext ctx, Npc npc, long? toMs)
    {
        var rules = world.Multiverse!.Rules.Travel;
        long attempt = world.TouchMultiverse().TakeCrossingNumber();
        var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"multiverse-attempt-{npc.Id.Value}-{attempt}"));
        var result = Resolver.Resolve(Difficulty(world, toMs, npc), 0, VarianceProfile.Dramatico("multiverse"), rng);
        if (result == ResolutionResult.PartialSuccess && toMs is { } aimed && rules.DriftDays > 0)
        {
            long days = 1 + (long)(rng.NextDouble() * rules.DriftDays);
            long drift = days * world.Calendar.HoursPerDay * WorldMillis.PerHour * (rng.NextDouble() < 0.5 ? -1 : 1);
            toMs = Math.Clamp(aimed + drift, 0, world.CurrentDate.TotalMilliseconds);
        }
        return new CrossingAttempt(result, toMs, Hurt(world, ctx, npc, result));
    }

    /// <summary>A passagem se abriu para lugar nenhum (não há universo ao alcance, ou o multiverso está cheio): quem a abriu paga como numa
    /// falha, e a história registra.</summary>
    public static CrossingAttempt Fizzle(WorldState world, TickContext ctx, Npc npc) =>
        new(ResolutionResult.Failure, null, Hurt(world, ctx, npc, ResolutionResult.Failure));

    /// <summary>O hospedeiro não pôde levar adiante a passagem (outro jogador entrou, o destino sumiu): quem a abriu não foi, então o que
    /// ela custou volta a ele, e a história registra que ficou. O ferimento de uma passagem que saiu torta não se desfaz, e
    /// o que o uso fez ao corpo (#1158: cansaço, saúde que cobriu o que faltava, dano) também não: a passagem se abriu, e abri-la foi o esforço.</summary>
    public static void CallOff(WorldState world, TickContext ctx, Npc npc, CrossingPrice paid)
    {
        Refund(world, ctx, npc, paid);
        ctx.LogEvent(WorldEventKind.CrossingWentWrong, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|Refused|0"), sourceSystem: Crossing.SourceSystem);
    }

    internal static void Refund(WorldState world, TickContext ctx, Npc npc, CrossingPrice paid)
    {
        ExtraordinaryInvocationEngine.Refund(world, ctx, npc, paid.Costs);
        if (paid.Artifact is { } artifact && Hands.Add(world, npc, artifact, 1, long.MaxValue).IsSuccess) world.RecordResourceProduced(artifact, 1);
    }

    private static int Hurt(WorldState world, TickContext ctx, Npc npc, ResolutionResult result)
    {
        var rules = world.Multiverse!.Rules.Travel;
        int injury = result switch
        {
            ResolutionResult.PartialSuccess or ResolutionResult.Failure => rules.Injury,
            ResolutionResult.CriticalFailure => rules.Injury * 2,
            _ => 0,
        };
        injury = Math.Min(injury, Math.Max(0, npc.Health - 1));
        if (injury > 0) npc.SetHealth(npc.Health - injury);
        if (result is not (ResolutionResult.Success or ResolutionResult.CriticalSuccess))
            ctx.LogEvent(WorldEventKind.CrossingWentWrong, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{result}|{injury}"), sourceSystem: Crossing.SourceSystem);
        return injury;
    }
}
