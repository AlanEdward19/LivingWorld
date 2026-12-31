using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Simulation.Emergence;

/// <summary>Um design que a cultura tem ou perdeu (#175). Sem nome (ADR-0013): o id identifica e <c>GET /designs/{id}</c> dá a forma.
/// <c>Function</c> como em <see cref="DesignListing"/>, vazia na lápide; <c>Works</c> é a sonda. <c>Knowers</c>, <c>Cities</c> e <c>Items</c> são
/// de agora; <c>LostTick</c> só existe quando ninguém mais, em lugar nenhum, sabe fazê-lo nem o tem.</summary>
public sealed record CultureDesignView(
    int DesignId, string Function, bool Works, string Origin, long InventorId, int ParentId, long DiscoveredAtTick,
    int Knowers, int Cities, int Items, bool Lost, long? LostTick);

/// <summary>O que uma cultura sabe fazer e tem, e o que já perdeu: derivado de quem sabe e das peças que existem (<see cref="DesignAdoption"/>),
/// a partir de <c>fromTick</c>.</summary>
public static class CultureTechnologyQuery
{
    public const string UnknownCulture = "Culture: não existe";

    public static Result<IReadOnlyList<CultureDesignView>> Of(WorldState world, CultureId culture, long fromTick)
    {
        if (!world.Npcs.Any(n => n.Culture == culture)) return Result<IReadOnlyList<CultureDesignView>>.Fail(UnknownCulture);
        var views = new List<CultureDesignView>();
        if (world.Invention is { } ledger && world.InventionRules is { } rules)
        {
            foreach (var (id, hold) in DesignAdoption.OfCulture(world, culture))
                if (ledger.FindDesign(id) is { } d && d.Tick >= fromTick)
                    views.Add(new CultureDesignView(id, DesignQuery.FunctionName(ledger.FunctionOf(id)), DesignQuery.Works(ledger, d, rules), d.Origin.ToString(),
                        d.InventorId, d.ParentId, d.Tick, hold.Knowers, hold.Cities, hold.Items, false, null));
            foreach (var t in ledger.Tombstones)
                if (t.InventedTick >= fromTick && (t.Culture ?? world.FindNpc(new NpcId(t.InventorId))?.Culture.Id) == culture.Id)
                    views.Add(new CultureDesignView(t.DesignId, "", false, "", t.InventorId, 0, t.InventedTick, 0, 0, 0, true, t.LostTick));
        }
        return Result<IReadOnlyList<CultureDesignView>>.Ok(views.OrderBy(v => v.DiscoveredAtTick).ThenBy(v => v.DesignId).ToList());
    }
}
