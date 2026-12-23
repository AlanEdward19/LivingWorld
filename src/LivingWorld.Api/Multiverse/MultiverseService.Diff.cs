using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: duas linhas lado a lado.
public sealed partial class MultiverseService
{
    /// <summary>Compara <paramref name="a"/> (o aberto, sem id) e <paramref name="b"/> no mesmo instante: o pedido, ou o último que os dois
    /// já viveram. De cada lado vale o último instante gravado até ali. Nada é simulado nem gravado, e o mundo aberto só para enquanto os
    /// bytes são lidos.</summary>
    public Outcome<DiffView> Diff(Guid? a, Guid b, long? atMs, int limit)
    {
        var found = Compare(a, b, atMs);
        return found.Ok ? View(found.Value!, limit) : Outcome<DiffView>.Refuse(found.Status, found.Error);
    }

    /// <summary>A comparação do console (#62, fatia E): a mesma do jogo e, de cada lado, os fatos que o outro não viveu, os mais marcantes primeiro. É a
    /// verdade, com quem e quando: só a rota de admin a devolve.</summary>
    public Outcome<AdminDiffView> DiffWithFacts(Guid? a, Guid b, long? atMs, int take)
    {
        var found = Compare(a, b, atMs);
        if (!found.Ok) return Outcome<AdminDiffView>.Refuse(found.Status, found.Error);
        var lines = found.Value!.Lines;
        return new AdminDiffView(View(found.Value, take), Sample(lines.FactsOnlyInA, take), Sample(lines.FactsOnlyInB, take));
    }

    private static AdminDiffFacts Sample(IReadOnlyList<Fact> facts, int take) =>
        new(facts.Count, [.. AdminHistory.MostNotable(facts).Take(take).Select(HistoryTruthGateway.ViewOf)]);

    private sealed record Compared(Guid A, string NameA, Guid B, string NameB, LineComparison Lines);

    private static DiffView View(Compared c, int limit) => new(c.A, c.B, c.Lines.SharedUntilMs, Side(c.NameA, c.Lines.A, c.Lines.OnlyInA, c.Lines.FactsOnlyInA, limit),
        Side(c.NameB, c.Lines.B, c.Lines.OnlyInB, c.Lines.FactsOnlyInB, limit), c.Lines.SameInBoth);

    private Outcome<Compared> Compare(Guid? a, Guid b, long? atMs)
    {
        string nameA, nameB;
        Guid idA;
        Func<LineDigest>? one, two;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<Compared>.Refuse(409, OffError);
            if (registry.Find(a ?? _library.CurrentId) is not { } left) return Outcome<Compared>.Refuse(404, "a: universo desconhecido");
            if (registry.Find(b) is not { } right) return Outcome<Compared>.Refuse(404, "b: universo desconhecido");
            long at = atMs ?? Math.Min(left.SimulatedToMs, right.SimulatedToMs);
            (idA, nameA, nameB, one, two) = (left.Id, left.Name, right.Name, At(left.Id, at), At(right.Id, at));
            _library.CloseIdleFiles();
        }
        if (one is null) return Outcome<Compared>.Refuse(404, "atMs: não há instante gravado tão antigo em a");
        if (two is null) return Outcome<Compared>.Refuse(404, "atMs: não há instante gravado tão antigo em b");
        return new Compared(idA, nameA, b, nameB, LineComparison.Between(one(), two()));
    }

    /// <summary>O universo em <paramref name="atMs"/>, já lido; montá-lo fica para quem chama a função, fora do portão. Nulo se não há.</summary>
    private Func<LineDigest>? At(Guid id, long atMs)
    {
        if (id == _library.CurrentId && _host.Current.CurrentDate.TotalMilliseconds <= atMs)
        {
            var open = new LineDigest(_host.Current);
            return () => open;
        }
        return _library.ReadBlocks(id, atMs) is { } blocks ? () => new LineDigest(RestoredWorld.Of(blocks).World) : null;
    }

    private static DiffSide Side(string name, LineFigures figures, IReadOnlyList<OnlyHere> only, IReadOnlyList<Fact> facts, int limit) => new(
        name, figures.AtMs, figures.Population, figures.Births, figures.Deaths, figures.Wealth, figures.Cities, figures.Technologies, only.Count,
        [.. only.Take(limit).Select(p => new DiffPerson(p.Id.Value, p.Name, p.AgeYears, p.Elsewhere))],
        facts is not [var first, ..] ? null : new DiffFact(first.Tick * WorldMillis.PerHour, first.Kind.ToString(), LivingEventPresentationCatalog.Describe(first.Kind),
            [.. first.Participants.Select(p => p.Value)]));
}
