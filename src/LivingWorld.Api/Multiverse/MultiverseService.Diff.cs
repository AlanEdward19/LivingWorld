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
    /// bytes são lidos. Com <paramref name="playerId"/>, diz quem o corpo dele conhece no mundo aberto.
    /// Sem <paramref name="strangers"/>, quem ele não conhece só entra nas contas (#1064).</summary>
    public Outcome<DiffView> Diff(Guid? a, Guid b, long? atMs, int limit, string? playerId = null, bool strangers = true)
    {
        var found = Compare(a, b, atMs, playerId);
        return found.Ok ? View(found.Value!, limit, strangers) : Outcome<DiffView>.Refuse(found.Status, found.Error);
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

    private sealed record Compared(Guid A, string NameA, Func<long, bool> KnowsInA, Guid B, string NameB, Func<long, bool> KnowsInB, LineComparison Lines);

    private static DiffView View(Compared c, int limit, bool strangers = true) => new(c.A, c.B, c.Lines.SharedUntilMs, Side(c.NameA, c.Lines.A, c.Lines.OnlyInA, c.Lines.FactsOnlyInA, limit, c.KnowsInA, strangers),
        Side(c.NameB, c.Lines.B, c.Lines.OnlyInB, c.Lines.FactsOnlyInB, limit, c.KnowsInB, strangers), c.Lines.SameInBoth);

    private Outcome<Compared> Compare(Guid? a, Guid b, long? atMs, string? playerId = null)
    {
        string nameA, nameB;
        Guid idA;
        Func<LineDigest>? one, two;
        Dictionary<long, (string Name, WorldDate Birth)> known;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<Compared>.Refuse(409, OffError);
            if (registry.Find(a ?? _library.CurrentId) is not { } left) return Outcome<Compared>.Refuse(404, "a: universo desconhecido");
            if (registry.Find(b) is not { } right) return Outcome<Compared>.Refuse(404, "b: universo desconhecido");
            long at = atMs ?? Math.Min(left.SimulatedToMs, right.SimulatedToMs);
            (idA, nameA, nameB, one, two) = (left.Id, left.Name, right.Name, At(left.Id, at), At(right.Id, at));
            known = KnownTo(playerId);
            _library.CloseIdleFiles();
        }
        if (one is null) return Outcome<Compared>.Refuse(404, "atMs: não há instante gravado tão antigo em a");
        if (two is null) return Outcome<Compared>.Refuse(404, "atMs: não há instante gravado tão antigo em b");
        var (digestA, digestB) = (one(), two());
        return new Compared(idA, nameA, id => Knows(id, digestA), b, nameB, id => Knows(id, digestB), LineComparison.Between(digestA, digestB));

        bool Knows(long id, LineDigest side) => known.TryGetValue(id, out var person) && side.Has(id, person.Name, person.Birth);
    }

    /// <summary>Quem o corpo de <paramref name="playerId"/> conhece no mundo aberto, ele próprio incluído, com o que diz se é a mesma pessoa na outra
    /// linha (<see cref="LineDigest.Has"/>): depois da separação o mesmo id pode ser de outra.</summary>
    private Dictionary<long, (string Name, WorldDate Birth)> KnownTo(string? playerId)
    {
        var world = _host.Current;
        if (playerId is null || VoyagerOf(playerId) is not { } voyager) return [];
        var known = new Dictionary<long, (string, WorldDate)>();
        foreach (var id in world.Relationships.Keys.Where(k => k.From == voyager.Npc).Select(k => k.To).Append(voyager.Npc).Distinct())
            if (world.FindNpc(id) is { } npc) known[id.Value] = (npc.Name, npc.BirthDate);
            else if (world.ColdArchive.AllNpcSummaries.GetValueOrDefault(id.Value) is { } gone) known[id.Value] = (gone.Name, gone.BirthDate);
        return known;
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

    private static DiffSide Side(string name, LineFigures figures, IReadOnlyList<OnlyHere> only, IReadOnlyList<Fact> facts, int limit, Func<long, bool> knows, bool strangers) => new(
        name, figures.AtMs, figures.Population, figures.Births, figures.Deaths, figures.Wealth, figures.Cities, figures.Technologies, only.Count,
        [.. only.Select(p => new DiffPerson(p.Id.Value, p.Name, p.AgeYears, p.Elsewhere, knows(p.Id.Value))).Where(p => strangers || p.Known).OrderByDescending(p => p.Known).Take(limit)],
        facts is not [var first, ..] || !strangers && !first.Participants.Any(p => knows(p.Value)) ? null : new DiffFact(first.Tick * WorldMillis.PerHour, first.Kind.ToString(), LivingEventPresentationCatalog.Describe(first),
            [.. first.Participants.Select(p => p.Value)], first.Participants.Any(p => knows(p.Value))));
}
