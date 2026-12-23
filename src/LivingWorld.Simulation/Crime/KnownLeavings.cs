using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#164 (acréscimo do AD-168): o espólio no chão de que alguém sabe, por ter visto ou ouvido falar, é alvo de quem planeja furtar. Quem não
/// sabe dele só o acha de passagem, como antes. Só existe conversa enquanto há espólio: sem nenhum, custo zero.</summary>
internal static class KnownLeavings
{
    /// <summary>Teto de pessoas que sabem de um mesmo espólio.</summary>
    private const int MaxKnowers = 60;

    private static JourneyRules? Rules(WorldState world) =>
        world.Crime is not null && world.CrimeRules?.JourneyOn is { KnownLeavings: true } rules ? rules : null;

    /// <summary>Quem estava acordado por perto viu o que ficou no chão.</summary>
    public static void Witnessed(WorldState world, long leavingId, CellCoord at)
    {
        if (Rules(world) is not { } rules || world.Invention!.LeavingIndex(leavingId) < 0) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.CurrentAction != ActionType.Sleep
                && Math.Max(Math.Abs(npc.CurrentLocation.X - at.X), Math.Abs(npc.CurrentLocation.Y - at.Y)) <= rules.SightCells)
                Learn(world, leavingId, npc.Id.Value);
    }

    public static void Learn(WorldState world, long leavingId, long npc)
    {
        if (Rules(world) is null) return;
        var talks = world.Crime!.LeavingTalks ??= [];
        var talk = talks.Find(t => t.LeavingId == leavingId);
        if (talk is null) talks.Add(talk = new LeavingTalk { LeavingId = leavingId });
        if (talk.Knowers.Count < MaxKnowers && !talk.Knowers.Contains(npc)) talk.Knowers.Add(npc);
    }

    /// <summary>O dia da conversa: quem sabe pode contar a um conhecido; o espólio que saiu do chão sai da conversa.</summary>
    public static void Daily(WorldState world, TickContext ctx, long day)
    {
        if (world.Crime!.LeavingTalks is not { } talks) return;
        talks.RemoveAll(t => world.Invention is null || world.Invention.LeavingIndex(t.LeavingId) < 0);
        if (talks.Count == 0) { world.Crime.LeavingTalks = null; return; }
        if (Rules(world) is not { LeavingRumorPerDay: > 0 } rules) return;
        foreach (var talk in talks.ToList())
        {
            var rng = ctx.OneShot($"leaving-talk-{talk.LeavingId}-{day}");
            foreach (long teller in talk.Knowers.ToList())
            {
                if (rng.NextDouble() >= rules.LeavingRumorPerDay) continue;
                if (world.FindNpc(new NpcId(teller)) is not { IsAlive: true } who) continue;
                var contacts = world.RelationshipTargetsOf(who.Id);
                if (contacts.Count == 0) continue;
                if (world.FindNpc(contacts[(int)(rng.NextDouble() * contacts.Count)]) is { IsAlive: true } listener && listener.City == who.City)
                    Learn(world, talk.LeavingId, listener.Id.Value);
            }
        }
    }

    /// <summary>O espólio conhecido mais perto com <paramref name="resourceId"/> (-1 = qualquer coisa) que ele consegue levar; nulo sem nenhum.</summary>
    public static TheftTarget? Target(WorldState world, Npc thief, int resourceId = -1)
    {
        if (world.Crime?.LeavingTalks is not { } talks || Rules(world) is null) return null;
        TheftTarget? best = null;
        int nearest = int.MaxValue;
        foreach (var talk in talks)
        {
            if (!talk.Knowers.Contains(thief.Id.Value) || At(world, thief, talk.LeavingId, resourceId) is not { } target) continue;
            int d = Math.Abs(thief.CurrentLocation.X - target.Where.X) + Math.Abs(thief.CurrentLocation.Y - target.Where.Y);
            if (d >= nearest) continue;
            (best, nearest) = (target, d);
        }
        return best;
    }

    /// <summary>O espólio como alvo de furto agora: no chão, com o que se quer, e cabendo na carga de quem vai. O da própria casa não é alvo: a casa vai buscar.</summary>
    public static TheftTarget? At(WorldState world, Npc thief, long leavingId, int resourceId)
    {
        if (world.Invention is not { } ledger || ledger.LeavingIndex(leavingId) is not (>= 0 and var index)) return null;
        var leaving = ledger.Leavings![index];
        if (leaving.CarrierId >= 0 || Leavings.ClaimKind(world, leaving, thief) is "casa" or "herdeiro" || !Leavings.CanTakeSomething(world, thief, leaving)) return null;
        int units = 0, main = resourceId > 0 ? resourceId : 0;
        foreach (var load in ledger.LeftLoads ?? [])
        {
            if (load.LeavingId != leavingId) continue;
            if (main == 0) main = load.ResourceId;
            units += load.Quantity;
        }
        if (resourceId > 0 && ledger.LeftQuantity(leavingId, resourceId) < 1) return null;
        if (units == 0 && leaving.ItemId == 0) return null;
        long owner = Leavings.ClaimantHousehold(world, leaving);
        var house = owner >= 0 ? world.FindHousehold(new HouseholdId(owner)) : null;
        var victim = house is not null && world.FindNpc(house.Head) is { IsAlive: true } head ? head : null;
        long value = main == 0 ? 1 : Math.Max(1, units * Theft.PriceOf(world, thief.City, main));
        return new TheftTarget(TheftTargetKind.Ground, victim, house, null, main, units, 0, value, new CellCoord(leaving.X, leaving.Y), leavingId);
    }
}
