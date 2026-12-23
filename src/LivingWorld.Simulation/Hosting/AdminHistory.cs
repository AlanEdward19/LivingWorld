using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Simulation.Hosting;

/// <summary>Um documento sobre um fato e de onde ele veio. <see cref="Version"/> numera as versões que se contradizem (1, 2, …) e é
/// nulo em quem não dá uma versão própria (crônica). <see cref="InCanon"/>: a comunidade ainda conta. <see cref="Lost"/>: livro perdido.</summary>
public sealed record AdminDocument(
    string Type, long Id, Guid? Community, string? Medium, long Tick, long? ToldTick, double? ToldMagnitude,
    IReadOnlyList<long> ToldParticipants, string Text, int? Version, bool InCanon, bool Lost);

/// <summary>O fato como foi e tudo o que se escreveu ou se conta dele. <see cref="Divergent"/>: há mais de uma versão.</summary>
public sealed record AdminEventDetail(TruthFactView Fact, bool Divergent, IReadOnlyList<AdminDocument> Documents);

/// <summary>Leitura da história pelo console (#62 fatias B e C). Exige <see cref="AdminAccess"/>, que só nasce do token de admin: o
/// jogo não tem como chamar. Só lê: não sorteia em série do mundo nem muda o hash.</summary>
public static class AdminHistory
{
    public const int DefaultTake = 50;
    public const int MaxTake = 500;

    /// <summary>A Verdade, em ordem de id, a partir de <paramref name="fromTick"/>.</summary>
    public static Result<IReadOnlyList<TruthFactView>> Truth(WorldState world, AdminAccess access, long fromTick) =>
        HistoryTruthGateway.Skeleton(world, EngineScope.For(access), fromTick);

    /// <summary>Os fatos mais marcantes primeiro; no empate, o mais antigo e depois o menor id.</summary>
    public static Result<IReadOnlyList<TruthFactView>> Notable(WorldState world, AdminAccess access, double minSignificance, long fromTick, int? take)
    {
        if (take is < 1 or > MaxTake) return Result<IReadOnlyList<TruthFactView>>.Fail($"take: entre 1 e {MaxTake}");
        if (double.IsNaN(minSignificance)) return Result<IReadOnlyList<TruthFactView>>.Fail("minSignificance: número inválido");
        return Result<IReadOnlyList<TruthFactView>>.Ok(world.Facts
            .Where(f => f.Significance >= minSignificance && f.Tick >= fromTick)
            .OrderByDescending(f => f.Significance).ThenBy(f => f.Tick).ThenBy(f => f.Id.Value)
            .Take(take ?? DefaultTake)
            .Select(HistoryTruthGateway.ViewOf)
            .ToList());
    }

    /// <summary>O fato com todos os documentos atrelados. Falha se ele não existe.</summary>
    public static Result<AdminEventDetail> Event(WorldState world, AdminAccess access, FactId id, ChronicleGenerationSystem? chronicles = null)
    {
        if (world.FindFact(id) is not { } fact) return Result<AdminEventDetail>.Fail("Fact: não existe");

        var versions = new List<DistortedReport>();
        var documents = new List<AdminDocument>();
        foreach (var (report, inCanon) in ReportsOf(world, id))
        {
            var told = DistortionEngine.Materialize(report, fact, world.HistoryRules, world.Rng, world);
            int version = VersionOf(versions, told);
            documents.Add(Document("report", report.Id.Value, report, told, version, inCanon, lost: false));
            foreach (var book in world.Books)
                if (book.CarriesReportId == report.Id)
                    documents.Add(Document("book", book.Id.Value, report, told, version, inCanon: false, book.Lost));
        }
        foreach (var chronicle in chronicles?.About(id.Value) ?? [])
            documents.Add(new AdminDocument("chronicle", chronicle.Document.Id.Value, chronicle.Location?.Value, null, chronicle.PeriodEnd,
                null, null, [], chronicle.Document.Prose, null, false, false));

        return Result<AdminEventDetail>.Ok(new AdminEventDetail(HistoryTruthGateway.ViewOf(fact), versions.Count > 1, documents));
    }

    /// <summary>Todo relato do fato, uma vez: o que está no cânone de cada cidade e o que já saiu dele.</summary>
    private static IEnumerable<(ReportState Report, bool InCanon)> ReportsOf(WorldState world, FactId fact)
    {
        var canon = world.Cities.SelectMany(c => c.CanonSlots).Where(r => r.OriginFactId == fact).ToList();
        var seen = canon.Select(r => r.Id).ToHashSet();
        return canon.Select(r => (r, true))
            .Concat(world.Reports.Where(r => r.OriginFactId == fact && !seen.Contains(r.Id)).Select(r => (r, false)))
            .OrderBy(r => r.Item1.Id.Value);
    }

    /// <summary>Duas versões se contradizem quando mudam a data, o tamanho, quem participou ou a lição do fato.</summary>
    private static int VersionOf(List<DistortedReport> versions, DistortedReport told)
    {
        int known = versions.FindIndex(v => v.DistortedTick == told.DistortedTick && v.DistortedMagnitude.Equals(told.DistortedMagnitude)
            && v.MoralizedNarrativeSeed == told.MoralizedNarrativeSeed && v.AttributedParticipants.SequenceEqual(told.AttributedParticipants));
        if (known >= 0) return known + 1;
        versions.Add(told);
        return versions.Count;
    }

    private static AdminDocument Document(string type, long id, ReportState report, DistortedReport told, int version, bool inCanon, bool lost) =>
        new(type, id, report.CommunityId.Value, report.Medium.ToString(), report.CreatedAtTick, told.DistortedTick, told.DistortedMagnitude,
            told.AttributedParticipants.Select(p => p.Value).ToList(), told.MoralizedNarrativeSeed, version, inCanon, lost);
}
