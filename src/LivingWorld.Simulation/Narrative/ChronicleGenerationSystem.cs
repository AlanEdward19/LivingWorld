using LivingWorld.Domain.History;
using LivingWorld.Domain.Narrative;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Towns;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Narrative;

/// <summary>Job periódico de crônicas — publica, por cidade, a crônica da
/// janela do mês recém-fechado, reaproveitando <see cref="WindowedHistoryAggregator"/> (top-K
/// fatos por significância) e <see cref="NarrativeRenderer"/> (template determinístico, sem LLM).
/// <see cref="Frequency"/> é <see cref="TickFrequency.Monthly"/> — nunca diário (spec.md Edge
/// Cases: "geração narrativa roda por 10 anos simulados THEN sistema SHALL não executar sistema
/// narrativo no tick diário"); <see cref="WorldClock"/> só chama <see cref="Tick"/> em fronteira
/// de mês, então esta garantia vem da própria declaração de frequência, não de lógica extra
/// aqui. Publicação idempotente por <c>(local, periodStart, periodEnd)</c> (edge case de dois
/// jobs concorrentes processando a mesma janela): reprocessar a mesma chave devolve o mesmo
/// documento já publicado, nunca duplica. Estado próprio do sistema (não em <see
/// cref="WorldState"/>) — mesmo molde de <see
/// cref="LivingWorld.Simulation.Llm.ConversationSessionStore"/>: reprocessar do zero após religar
/// produz a mesma crônica a partir dos mesmos <see cref="Fact"/>s, então não há nada
/// que precise sobreviver ao snapshot.</summary>
[LivingCapability("NARRATIVE", Consumers = ["inspector.narrative"])]
public sealed class ChronicleGenerationSystem : ISimulationSystem
{
    public const string SystemName = "narrative-chronicle-generation";

    private readonly Dictionary<(CityId? Location, long PeriodStart, long PeriodEnd), NarrativeDocument> _published = new();
    private readonly WeakReference<WorldState?> _world = new(null); // fraca: a crônica não segura o mundo que já foi trocado
    private long _nextNarrativeId;

    /// <summary>As crônicas são de um mundo só: o fato 7 de outro mundo é outro fato. Mundo novo ou carregado começa sem nenhuma.</summary>
    private void Follow(WorldState world)
    {
        if (IsOf(world)) return;
        _published.Clear();
        _discarded.Clear();
        _world.SetTarget(world);
    }

    private bool IsOf(WorldState world) => _world.TryGetTarget(out var mine) && ReferenceEquals(mine, world);

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    /// <summary>Crônicas publicadas até agora (uma por chave `(local, periodStart, periodEnd)`).</summary>
    public IReadOnlyCollection<NarrativeDocument> Chronicles => _published.Values;

    public sealed record PublishedChronicle(CityId? Location, long PeriodStart, long PeriodEnd, NarrativeDocument Document);

    /// <summary>Crônicas deste mundo que citam o fato, por ordem de publicação (console de admin, #62).</summary>
    public IReadOnlyList<PublishedChronicle> About(WorldState world, long factId) => !IsOf(world) ? [] : _published
        .Where(p => p.Value.Claims.Any(c => c.EventIds.Contains(factId)))
        .OrderBy(p => p.Value.Id.Value)
        .Select(p => new PublishedChronicle(p.Key.Location, p.Key.PeriodStart, p.Key.PeriodEnd, p.Value))
        .ToList();

    private readonly List<ClaimDiscard> _discarded = new();

    /// <summary>Registro dos claims descartados por falta de ancoragem (sem `eventIds`), na ordem em
    /// que apareceram — a crônica nunca os publica, mas o descarte fica auditável.</summary>
    public IReadOnlyList<ClaimDiscard> DiscardedClaims => _discarded;

    public sealed record ClaimDiscard(CityId? Location, long PeriodStart, long PeriodEnd, NarrativeClaim Claim, string Reason);

    /// <summary>Fecha a janela do mês que acabou de terminar e publica a crônica de cada cidade
    /// conhecida. Sem janela fechada ainda (menos de um mês desde a origem do mundo) ou sem
    /// cidade nenhuma, não publica nada — nunca produz preenchimento genérico sem fato algum.</summary>
    public void Tick(WorldState world, TickContext ctx)
    {
        long periodEnd = ctx.CurrentTick;
        long periodStart = periodEnd - world.Calendar.HoursPerMonth;
        if (periodStart < 0)
            return;

        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
            GenerateChronicle(world, city.Id, periodStart, periodEnd);

        long yearStart = periodEnd - world.Calendar.HoursPerYear;
        if (yearStart < 0 || periodEnd % world.Calendar.HoursPerYear != 0) return;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
            GenerateYear(world, city.Id, yearStart, periodEnd);
    }

    /// <summary>A crônica do ano (#1217). A fome, a sede e as partidas só viram fato na virada, quando a crônica do mês em que acabaram já saiu: aqui elas entram sempre,
    /// à frente dos outros fatos de mais peso. Cada uma é uma por cidade e por marco, então não tomam a crônica.</summary>
    private void GenerateYear(WorldState world, CityId city, long start, long end, int topK = 5)
    {
        Follow(world);
        if (_published.ContainsKey((city, start, end))) return;
        var ofTheYear = WindowedHistoryAggregator.TopFacts(world, city, start, end, int.MaxValue);
        var told = ofTheYear.Where(f => TownHistory.SeriesOf(f) is not null).ToList();
        told.AddRange(ofTheYear.Where(f => TownHistory.SeriesOf(f) is null).Take(Math.Max(0, topK - told.Count)));
        Publish(new NarrativeDraft(city, start, end, told.Select(ClaimOf).ToList()));
    }

    private static NarrativeClaim ClaimOf(Fact f) => new($"{f.Kind} (evento {f.Id.Value}): {f.Payload}", [f.Id.Value]);

    /// <summary>Gera (ou devolve a já publicada) a crônica de <paramref name="location"/> para
    /// <c>[periodStartTick, periodEndTick)</c>. Público para permitir disparo direto (job manual,
    /// teste, futura API/CLI) fora do <see cref="Tick"/> automático, com a mesma garantia de
    /// idempotência por chave — dois jobs concorrentes na mesma janela nunca publicam duas vezes
    /// (spec.md Edge Cases).</summary>
    public NarrativeDocument GenerateChronicle(
        WorldState world, CityId? location, long periodStartTick, long periodEndTick, int topK = 5)
    {
        Follow(world);
        var key = (location, periodStartTick, periodEndTick);
        if (_published.TryGetValue(key, out var existing))
            return existing;

        var topFacts = WindowedHistoryAggregator.TopFacts(world, location, periodStartTick, periodEndTick, topK);
        return Publish(new NarrativeDraft(location, periodStartTick, periodEndTick, topFacts.Select(ClaimOf).ToList()));
    }

    /// <summary>Publica o rascunho: todo claim sem `eventIds` é descartado e registrado em
    /// <see cref="DiscardedClaims"/> antes de renderizar. Idempotente por `(local, janela)`.</summary>
    public NarrativeDocument Publish(NarrativeDraft draft)
    {
        var key = (draft.Location, draft.PeriodStartTick, draft.PeriodEndTick);
        if (_published.TryGetValue(key, out var existing))
            return existing;

        var outcome = ClaimAnchorValidator.ValidateClaims(draft.Claims);
        foreach (var failure in outcome.Rejected)
            _discarded.Add(new ClaimDiscard(draft.Location, draft.PeriodStartTick, draft.PeriodEndTick, failure.Claim, failure.Reason));

        var document = NarrativeRenderer
            .RenderAsync(new NarrativeId(_nextNarrativeId++), NarrativeType.Chronicle,
                draft with { Claims = outcome.Approved })
            .GetAwaiter().GetResult();

        _published[key] = document;
        return document;
    }
}
