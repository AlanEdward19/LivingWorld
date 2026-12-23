using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

// Parte de Crossing: um povo que foge do mundo que acaba (#691). Cada um atravessa como qualquer viajante; o que muda é que a família chega junta.
public static partial class Crossing
{
    /// <summary>Quem mora junto (ou o sem-casa sozinho), do mais novo ao mais velho: a criança parte antes do adulto que cuida dela.</summary>
    public static IReadOnlyList<IReadOnlyList<Npc>> Families(WorldState world, TickContext ctx)
    {
        foreach (var city in world.Cities.OrderBy(c => c.Id.Value).ToList()) // quem é só número na conta da cidade vira gente antes de alguém decidir a sorte dele
            while (city.PoolNpcIds.Count > 0 && MaterializationSystem.MaterializeOne(world, ctx, city.Id).IsSuccess) { }
        return [.. world.AliveNpcIndex.Alive.GroupBy(n => (n.Household is null, n.Household?.Value ?? n.Id.Value)).OrderBy(g => g.Key.Item1).ThenBy(g => g.Key.Item2)
            .Select(g => (IReadOnlyList<Npc>)[.. g.OrderByDescending(n => n.BirthDate.TotalMilliseconds).ThenBy(n => n.Id.Value)])];
    }

    /// <summary>As famílias chegam: cada corpo pela travessia comum; depois a casa (ainda sem teto), o casamento e o que sentem uns pelos outros voltam a valer entre
    /// os que vieram. Repetir não duplica ninguém. Devolve o corpo de cada travessia.</summary>
    public static IReadOnlyDictionary<string, NpcId> ArriveTogether(WorldState world, TickContext ctx, IReadOnlyList<IReadOnlyList<TravelerCapsule>> families)
    {
        var bodies = new Dictionary<string, NpcId>(StringComparer.Ordinal);
        var moved = new Dictionary<NpcId, NpcId>(); // o corpo de lá e o daqui
        var fresh = new List<(TravelerCapsule Capsule, Npc Body)>();
        foreach (var family in families)
        {
            var strangers = new List<Npc>();
            foreach (var capsule in family)
            {
                var known = Here(world, capsule);
                var body = known is { } id ? world.FindNpc(id)! : Arrive(world, ctx, capsule);
                bodies[capsule.CrossingId] = body.Id;
                moved[capsule.FromBody] = body.Id;
                if (known is not null) continue;
                fresh.Add((capsule, body));
                if (body.Household is null) strangers.Add(body);
            }
            if (strangers.Count > 0) Lodge(world, ctx, strangers);
        }
        foreach (var (capsule, body) in fresh)
        {
            foreach (var bond in capsule.Bonds)
                if (moved.TryGetValue(bond.To, out var to) && to != body.Id) world.ImportRelationship(new RelationshipKey(body.Id, to), Moved(bond.Feeling, world, capsule));
            if (body.Spouse is null && capsule.Body[nameof(Npc.Spouse)]?["Value"] is { } wed && moved.TryGetValue(new NpcId(wed.GetValue<long>()), out var spouse)
                && spouse != body.Id && world.FindNpc(spouse) is { } other && (other.Spouse is not { } taken || taken == body.Id))
            {
                body.Marry(spouse);
                other.Marry(body.Id); // quem partiu por último já não constava como casado na própria cápsula
            }
        }
        return bodies;
    }

    private static void Lodge(WorldState world, TickContext ctx, List<Npc> family)
    {
        var head = family.OrderBy(n => n.BirthDate.TotalMilliseconds).ThenBy(n => n.Id.Value).First();
        var home = new Household(world.NextHouseholdIdAndAdvance(), head.CurrentLocation, head.Id, [.. family.Select(n => n.Id)], city: head.City);
        world.AddHousehold(home);
        foreach (var npc in family) npc.JoinHousehold(home.Id);
        home.Evict(ctx.CurrentTick); // chegam sem teto: a cidade os abriga pelo caminho de sempre
    }
}
