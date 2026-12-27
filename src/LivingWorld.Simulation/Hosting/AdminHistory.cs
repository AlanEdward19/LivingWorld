using System.Globalization;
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

/// <summary>Um pedaço da história. <see cref="Total"/> conta tudo o que o filtro acha, não só este pedaço. <see cref="Next"/>: o que mandar em
/// <c>after</c> para continuar; nulo no último.</summary>
public sealed record AdminFactPage(int Total, IReadOnlyList<TruthFactView> Items, string? Next);

/// <summary>Leitura da história pelo console (#62 fatias B e C). Exige <see cref="AdminAccess"/>, que só nasce do token de admin: o
/// jogo não tem como chamar. Só lê: não sorteia em série do mundo nem muda o hash.</summary>
public static class AdminHistory
{
    public const int DefaultTake = 50;
    public const int MaxTake = 500;
    public const int DefaultTruthTake = 500;
    public const int MaxTruthTake = 5000;

    /// <summary>A Verdade, em ordem de id, a partir de <paramref name="fromTick"/>.</summary>
    public static Result<AdminFactPage> Truth(WorldState world, AdminAccess access, long fromTick, int? take = null, string? after = null)
    {
        if (Refusal(world, take, after, MaxTruthTake, out var last) is { } refusal) return Result<AdminFactPage>.Fail(refusal);
        var skeleton = HistoryTruthGateway.Skeleton(world, EngineScope.For(access), fromTick);
        if (!skeleton.IsSuccess) return Result<AdminFactPage>.Fail(skeleton.Error!);
        return Page(world, skeleton.Value!.Count, skeleton.Value.Where(f => last is null || f.Id > last.Id.Value), take ?? DefaultTruthTake);
    }

    /// <summary>Os fatos mais marcantes primeiro; no empate, o mais antigo e depois o menor id.</summary>
    public static Result<AdminFactPage> Notable(
        WorldState world, AdminAccess access, double minSignificance, long fromTick, int? take = null, string? after = null)
    {
        if (double.IsNaN(minSignificance)) return Result<AdminFactPage>.Fail("minSignificance: número inválido");
        if (Refusal(world, take, after, MaxTake, out var last) is { } refusal) return Result<AdminFactPage>.Fail(refusal);
        var found = world.Facts.Where(f => f.Significance >= minSignificance && f.Tick >= fromTick && world.HistoryIndex.Reads(f.Id)).ToList();
        return Page(world, found.Count, MostNotable(found.Where(f => last is null || Rank(f).CompareTo(Rank(last)) > 0)).Select(HistoryTruthGateway.ViewOf), take ?? DefaultTake);
    }

    /// <summary>Os fatos do mais marcante ao menos; no empate, o mais antigo e depois o menor id.</summary>
    public static IEnumerable<Domain.History.Fact> MostNotable(IEnumerable<Domain.History.Fact> facts) => facts.OrderBy(Rank);

    /// <summary>A posição do fato entre os marcantes. Fato não muda, então a página seguinte continua certa com o mundo andando.</summary>
    private static (double, long, long) Rank(Domain.History.Fact f) => (-f.Significance, f.Tick, f.Id.Value);

    private static Result<AdminFactPage> Page(WorldState world, int total, IEnumerable<TruthFactView> rest, int take)
    {
        var items = rest.Take(take + 1).ToList(); // um a mais: diz se há outra página
        bool more = items.Count > take;
        if (more) items.RemoveAt(take);
        return Result<AdminFactPage>.Ok(new AdminFactPage(total, items, more ? AdminCursor.Of(world, items[^1].Id.ToString(CultureInfo.InvariantCulture)) : null));
    }

    private static string? Refusal(WorldState world, int? take, string? after, int maxTake, out Domain.History.Fact? last)
    {
        last = null;
        if (take < 1 || take > maxTake) return $"take: entre 1 e {maxTake}";
        if (string.IsNullOrEmpty(after)) return null;
        last = long.TryParse(AdminCursor.ItemOf(world, after), NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? world.FindFact(new FactId(id)) : null;
        return last is null ? "after: não é deste mundo; comece de novo sem ele" : null;
    }

    /// <summary>O fato com todos os documentos atrelados. Falha se ele não existe ou se é de bicho, gravado como de gente antes da #856.</summary>
    public static Result<AdminEventDetail> Event(WorldState world, AdminAccess access, FactId id, ChronicleGenerationSystem? chronicles = null)
    {
        if (world.FindFact(id) is not { } fact || !world.HistoryIndex.Reads(id)) return Result<AdminEventDetail>.Fail("Fact: não existe");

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
        foreach (var chronicle in chronicles?.About(world, id.Value) ?? [])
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
    internal static int VersionOf(List<DistortedReport> versions, DistortedReport told)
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
