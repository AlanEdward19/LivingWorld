using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1463: sempre há como voltar para casa. Quem perdeu o poder e o objeto que o trouxeram volta ao lugar onde chegou: a marca que ele deixou ali se abre outra vez, para a casa
/// dele e só para ela. É um portal como os outros: tem de ser atravessado, e quem não o atravessa o vê fechar.</summary>
public static class WayHome
{
    private const string Passage = "marca";

    /// <summary>Onde está a marca e desde quando se abre; nulo = está em casa, ou tem com que voltar.</summary>
    public static (CellCoord Cell, long FromMs)? Of(WorldState world, Npc npc)
    {
        if (world.Multiverse is not { } state || state.LinkOf(npc.Id) is not { } link || link.HomeSeed == world.Seed || npc.IsAway) return null;
        if (CrossingMeans.Of(world, npc, jump: false, home: true) is not null) return null;
        var rules = state.Rules.WayHome ?? WayHomeRules.Default;
        return (link.Spot ?? ArrivalSpot.For(world, npc).Cell, link.ArrivedAtMs + rules.AfterDays * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour);
    }

    /// <summary>Ele acabou de dar um passo.</summary>
    internal static void Stepped(WorldState world, TickContext ctx, Npc npc, CellCoord cell)
    {
        if (world.Multiverse is not { Travelers.Count: > 0 } state || state.LinkOf(npc.Id) is not { } link || link.HomeSeed == world.Seed) return;
        if (link.Spot is null) // mundo de antes da marca: ela fica onde se apontou no primeiro passo, e não muda mais com a casa nem com quem está na rua
        {
            link = link with { Spot = ArrivalSpot.For(world, npc).Cell };
            world.TouchMultiverse().Arrived(link);
        }
        var rules = state.Rules.WayHome ?? WayHomeRules.Default;
        if (link.Spot is { } spot && !Near(world, rules, spot, cell)) return; // o caso de quase todo passo: longe dela
        long now = world.CurrentDate.TotalMilliseconds;
        if (Of(world, npc) is not { } mark || mark.FromMs > now || !Near(world, rules, mark.Cell, cell) || npc.Interior is not null
            || state.OngoingOf(npc.Id) is not null || Portals.Waiting(world, npc.Id) is not null) return;
        Portals.OpenHome(world, ctx, npc, link.HomeSeed, new PassageRules { Id = Passage, Portal = new PassagePortal { StaysMs = rules.StaysMs, MasteryMs = 0, AfterMs = 0 } });
    }

    private static bool Near(WorldState world, WayHomeRules rules, CellCoord mark, CellCoord cell)
    {
        double x = (mark.X - cell.X) * world.Players.CellM, y = (mark.Y - cell.Y) * world.Players.CellM;
        return x * x + y * y <= rules.NearM * rules.NearM;
    }
}
