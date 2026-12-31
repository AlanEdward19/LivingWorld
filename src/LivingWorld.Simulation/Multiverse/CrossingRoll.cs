using LivingWorld.Domain.Multiverse;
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

/// <summary>Por que a passagem se abriu e ninguém foi (#691): o universo escolhido deixou de existir, o multiverso está cheio, não há aonde chegar, ou este mundo não pôde
/// ser trocado (outro jogador entrou). Grava-se pelo número: motivo novo entra no fim.</summary>
public enum CrossingRefusal { Gone, Full, Nowhere, Held }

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
        double weight = 0, seen = rules.WitnessBonus ?? TravelRules.DefaultWitnessBonus;
        var witnesses = seen > 0 && rules.FactWeight > 0 ? WitnessesSince(world, fromTick) : null;
        foreach (var fact in world.Facts)
            if (fact.Tick > fromTick && world.HistoryIndex.Reads(fact.Id))
                weight += fact.Significance * (1 + (recorded.Contains(fact.Id) ? rules.WrittenBonus : 0) + (witnesses?.TryGetValue(fact.Id.Value, out var who) == true ? seen * Math.Sqrt(who.Count) : 0));
        double difficulty = rules.BaseDifficulty + rules.PerDecade * decades + rules.FactWeight * Math.Sqrt(weight);
        return (int)Math.Min(rules.MaxDifficulty, Math.Round(difficulty));
    }

    /// <summary>#1070: quem, ainda vivo, viu cada fato (<see cref="Domain.Cognition.HeardFact.Hops"/> 0). Quem é do próprio fato já pesa na significância dele, e não conta outra vez; de quem só ouviu
    /// contar, o fato não depende.</summary>
    private static Dictionary<long, HashSet<long>> WitnessesSince(WorldState world, long fromTick)
    {
        var known = new Dictionary<long, HashSet<long>>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            foreach (var heard in npc.Psyche?.Heard ?? [])
                if (heard is { Hops: 0, Fact: > 0 } && heard.When > fromTick)
                    (known.TryGetValue(heard.Fact, out var who) ? who : known[heard.Fact] = []).Add(npc.Id.Value);
        if (known.Count > 0)
            foreach (var fact in world.Facts)
                if (known.TryGetValue(fact.Id.Value, out var who))
                    foreach (var own in fact.Participants) who.Remove(own.Value);
        return known;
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
    public static CrossingAttempt Fizzle(WorldState world, TickContext ctx, Npc npc, CrossingRefusal? why = null)
    {
        Keep(world, npc, why);
        return new(ResolutionResult.Failure, null, Hurt(world, ctx, npc, ResolutionResult.Failure));
    }

    /// <summary>O hospedeiro não pôde levar adiante a passagem (outro jogador entrou, o destino sumiu): quem a abriu não foi, então o que
    /// ela custou volta a ele, e a história registra que ficou. O ferimento de uma passagem que saiu torta não se desfaz, e
    /// o que o uso fez ao corpo (#1158: cansaço, saúde que cobriu o que faltava, dano) também não: a passagem se abriu, e abri-la foi o esforço.</summary>
    public static void CallOff(WorldState world, TickContext ctx, Npc npc, CrossingPrice paid, CrossingRefusal? why = null)
    {
        Refund(world, ctx, npc, paid);
        Stay(world, ctx, npc, why);
    }

    /// <summary>A história registra que <paramref name="npc"/> não foi, e o mundo guarda por quê (<see cref="MultiverseState.Stays"/>): é o que o diário dele diz.</summary>
    public static void Stay(WorldState world, TickContext ctx, Npc npc, CrossingRefusal? why)
    {
        ctx.LogEvent(WorldEventKind.CrossingWentWrong, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|Refused|0"), sourceSystem: Crossing.SourceSystem);
        Keep(world, npc, why);
    }

    private static void Keep(WorldState world, Npc npc, CrossingRefusal? why)
    {
        if (why is { } reason) world.TouchMultiverse().Stayed(new StayedBehind(npc.Id, world.CurrentDate.TotalMilliseconds, reason));
    }

    public static string Tell(CrossingRefusal why) => why switch
    {
        CrossingRefusal.Gone => "o universo para onde ia deixou de existir",
        CrossingRefusal.Full => "o multiverso está cheio e nenhuma linha nova cabe nele",
        CrossingRefusal.Held => "este mundo não podia ser trocado naquela hora",
        _ => "não havia aonde chegar",
    };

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
