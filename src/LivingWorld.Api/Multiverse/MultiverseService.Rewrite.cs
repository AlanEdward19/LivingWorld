using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Api.Multiverse;

// Parte de MultiverseService: reescrever um fato (#62, fatia D).
public sealed partial class MultiverseService
{
    /// <summary>Reescreve um fato do universo aberto sem tocar nele: abre uma linha no último instante gravado antes do fato, com sorte própria, e
    /// guarda na ficha dela quem mandou, quando e qual fato. Na linha nova o fato ainda não aconteceu, e nada garante que aconteça.</summary>
    public Outcome<RewriteResponse> Rewrite(FactId factId, string actor, string? name, bool enter)
    {
        lock (_doors)
        {
            using var hold = Hold(waits: enter); // nem o menu de mundos salvos troca o mundo aberto entre achar o fato e abrir a linha
            FactRewrite rewrite;
            lock (_library.Gate)
            {
                if (Registry() is null) return Outcome<RewriteResponse>.Refuse(409, OffError);
                if (Busy) return Outcome<RewriteResponse>.Refuse(409, BusyError);
                var world = _host.Current;
                if (world.Facts.FirstOrDefault(f => f.Id == factId) is not { } fact) return Outcome<RewriteResponse>.Refuse(404, "factId: fato desconhecido neste universo");
                rewrite = new FactRewrite(actor, world.CurrentDate.TotalMilliseconds, fact.Id.Value, fact.Kind.ToString(), fact.Tick * WorldMillis.PerHour);
                if (!_library.Instants(_library.CurrentId).Any(i => i.Tick * WorldMillis.PerHour < rewrite.FactMs))
                    return Outcome<RewriteResponse>.Refuse(409, "Não há instante gravado antes deste fato.");
            }
            var opened = Jump(rewrite.FactMs - 1, enter, name, "admin", voyager: null, rewrite);
            return !opened.Ok ? Outcome<RewriteResponse>.Refuse(opened.Status, opened.Error)
                : new RewriteResponse(opened.Value!.Universe!, opened.Value.AtMs, rewrite.FactId, rewrite.FactKind, rewrite.FactMs);
        }
    }

    /// <summary>As linhas que nasceram de um fato reescrito, da mais nova para a mais velha.</summary>
    public IReadOnlyList<RewriteView> Rewrites()
    {
        lock (_library.Gate)
        {
            return [.. (Registry()?.Universes ?? []).Where(u => u.Rewrite is not null).OrderByDescending(u => u.Rewrite!.OrderedAtMs).ThenBy(u => u.Id)
                .Select(u => new RewriteView(u.Id, u.ParentId, u.Name, u.DivergeMs, u.Rewrite!.Actor, u.Rewrite.OrderedAtMs, u.Rewrite.FactId, u.Rewrite.FactKind, u.Rewrite.FactMs))];
        }
    }
}
