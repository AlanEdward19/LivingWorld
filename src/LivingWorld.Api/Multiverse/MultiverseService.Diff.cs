using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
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
        string nameA, nameB;
        Guid idA;
        Func<LineDigest>? one, two;
        lock (_library.Gate)
        {
            if (Registry() is not { } registry) return Outcome<DiffView>.Refuse(409, OffError);
            if (registry.Find(a ?? _library.CurrentId) is not { } left) return Outcome<DiffView>.Refuse(404, "a: universo desconhecido");
            if (registry.Find(b) is not { } right) return Outcome<DiffView>.Refuse(404, "b: universo desconhecido");
            long at = atMs ?? Math.Min(left.SimulatedToMs, right.SimulatedToMs);
            (idA, nameA, nameB, one, two) = (left.Id, left.Name, right.Name, At(left.Id, at), At(right.Id, at));
            _library.CloseIdleFiles();
        }
        if (one is null) return Outcome<DiffView>.Refuse(404, "atMs: não há instante gravado tão antigo em a");
        if (two is null) return Outcome<DiffView>.Refuse(404, "atMs: não há instante gravado tão antigo em b");
        var diff = LineComparison.Between(one(), two());
        return new DiffView(idA, b, diff.SharedUntilMs, Side(nameA, diff.A, diff.OnlyInA, diff.FirstOnlyInA, limit),
            Side(nameB, diff.B, diff.OnlyInB, diff.FirstOnlyInB, limit), diff.SameInBoth);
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

    private static DiffSide Side(string name, LineFigures figures, IReadOnlyList<OnlyHere> only, Fact? first, int limit) => new(
        name, figures.AtMs, figures.Population, figures.Births, figures.Deaths, figures.Wealth, figures.Cities, figures.Technologies, only.Count,
        [.. only.Take(limit).Select(p => new DiffPerson(p.Id.Value, p.Name, p.AgeYears, p.Elsewhere))],
        first is null ? null : new DiffFact(first.Tick * WorldMillis.PerHour, first.Kind.ToString(), LivingEventPresentationCatalog.Describe(first.Kind),
            [.. first.Participants.Select(p => p.Value)]));
}
