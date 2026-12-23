using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: a cidade diante de um poder à vista. Quem está acordado e enxerga reage conforme a regra da própria cultura
/// (<see cref="ExtraordinaryCulturalResponseRule.Reaction"/>) e o próprio temperamento: o medo e a admiração viram emoção e lembrança, a
/// hostilidade vira mágoa e má fama, que a justiça, as brigas e a conduta do portador já leem. Sem regra com reação, nada acontece.</summary>
public static class PowerWitness
{
    private const int SightCells = 20;

    /// <summary>Há no cenário alguma cultura que reage?</summary>
    public static bool Reacts(WorldState world)
    {
        var rules = world.Extraordinary.CulturalResponses;
        for (int i = 0; i < rules.Count; i++)
            if (rules[i].Reaction is not null) return true;
        return false;
    }

    /// <summary>Quem vê o portador agora: acordado, perto, no mesmo lugar (rua ou o mesmo prédio) e de outra casa.</summary>
    internal static bool Sees(WorldState world, Npc observer, Npc npc) =>
        Sees(world, observer, npc, PlayerGround.PoseOf(world, npc), PlayerGround.InsideBuilding(world, npc));

    /// <summary>O mesmo, com o lugar do portador já lido (quem varre os vivos o lê uma vez).</summary>
    private static bool Sees(WorldState world, Npc observer, Npc npc, CellCoord here, long? inside)
    {
        if (observer.Id == npc.Id || !observer.IsAlive || observer.City != npc.City || observer.CurrentAction == ActionType.Sleep
            || observer.Household is { } home && npc.Household == home
            || observer.Interior is { } within && (inside is { } building ? within.Building.Value != building : within.Floor.Value > 0)) return false;
        var from = PlayerGround.PoseOf(world, observer);
        if (Math.Abs(from.X - here.X) > SightCells || Math.Abs(from.Y - here.Y) > SightCells) return false;
        // da rua não se vê quem está dentro de casa: o índice do chão responde sem buscar a planta do prédio de cada um
        if (inside is null && observer.Interior is { } at && BuildingGroundIndex.Covering(world, from)?.Id == at.Building) return false;
        return PlayerGround.InsideBuilding(world, observer) == inside;
    }

    internal static bool AnyoneSees(WorldState world, Npc npc, NpcId? besides = null)
    {
        var here = PlayerGround.PoseOf(world, npc);
        long? inside = PlayerGround.InsideBuilding(world, npc);
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.Id != besides && Sees(world, other, npc, here, inside)) return true;
        return false;
    }

    /// <summary>O poder apareceu (uso ou forma): cada pessoa que vê reage uma vez por dia ao mesmo portador.</summary>
    internal static void Shown(WorldState world, TickContext ctx, Npc npc, PowerDescriptor power)
    {
        if (power.Manifestations.Count == 0 || !Reacts(world) || world.CarrierOf(npc.Id) is not { } carrier) return;
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        var runtime = carrier.Runtime ?? new PowerRuntime();
        var before = runtime.WitnessDay == day ? runtime.Witnesses : null; // em ordem de id, como os vivos
        var here = PlayerGround.PoseOf(world, npc);
        long? inside = PlayerGround.InsideBuilding(world, npc);
        List<(Npc Observer, ExtraordinaryCulturalResponseRule Rule, PowerReaction Reaction)>? fresh = null;
        int next = 0;
        int? culture = null;
        (ExtraordinaryCulturalResponseRule Rule, PowerReaction Reaction)? found = null; // a regra da última cultura vista: a vila costuma ter uma só
        foreach (var observer in world.AliveNpcIndex.Alive)
        {
            while (before is not null && next < before.Count && before[next] < observer.Id.Value) next++;
            if (before is not null && next < before.Count && before[next] == observer.Id.Value) continue;
            if (culture != observer.Culture.Id) (culture, found) = (observer.Culture.Id, RuleFor(world, observer.Culture.Id, power));
            if (found is not { } rule || !Sees(world, observer, npc, here, inside)) continue;
            (fresh ??= []).Add((observer, rule.Rule, rule.Reaction));
        }
        if (fresh is null) return;

        var seen = before?.ToList() ?? new List<long>(fresh.Count);
        var told = new SortedSet<(int Culture, string Manifestation, string Response)>();
        int hostile = 0;
        foreach (var (observer, rule, reaction) in fresh)
        {
            seen.Add(observer.Id.Value);
            told.Add((rule.CultureId, rule.Manifestation, rule.Response));
            if (Feel(world, ctx, observer, npc, reaction) == PowerReactionKind.Hostility) hostile++;
        }
        seen.Sort();
        world.UpsertExtraordinaryCarrier(carrier with { Runtime = runtime with { WitnessDay = day, Witnesses = seen } });
        if (hostile > 0 && world.CrimeOn) Justice.AddInfamy(world, npc.Id.Value, Math.Min(5, hostile), violent: false, ctx.CurrentTick);
        foreach (var (people, manifestation, response) in told)
            ctx.LogEvent(WorldEventKind.ExtraordinaryCulturalReaction, $"{npc.Id.Value}|{people}|{manifestation}|{response}", PowerRealtimeSystem.SystemName);
    }

    /// <summary>A regra mais forte da cultura para o que o poder mostra (a primeira do dado no empate).</summary>
    internal static (ExtraordinaryCulturalResponseRule Rule, PowerReaction Reaction)? RuleFor(WorldState world, int culture, PowerDescriptor power)
    {
        (ExtraordinaryCulturalResponseRule, PowerReaction)? best = null;
        int strongest = 0;
        foreach (var rule in world.Extraordinary.CulturalResponses)
        {
            if (rule.CultureId != culture || rule.Reaction is not { } token || !power.Manifestations.Contains(rule.Manifestation, StringComparer.Ordinal)
                || PowerFormTokens.Reaction(token) is not { IsSuccess: true, Value: var reaction } || reaction.Strength <= strongest) continue;
            best = (rule, reaction);
            strongest = reaction.Strength;
        }
        return best;
    }

    private static PowerReactionKind Feel(WorldState world, TickContext ctx, Npc observer, Npc npc, PowerReaction reaction)
    {
        var p = observer.Personality;
        double strength = reaction.Strength / 100.0;
        long now = ctx.CurrentTick;
        switch (reaction.Kind)
        {
            case PowerReactionKind.Fear:
                PsycheMechanic.Experience(world, observer, LifeEventKind.SawPower, npc.Id.Value, now, strength * (1.5 - p.EmotionalStability / 100.0),
                    new LifeEventImpact(60, Fear: 0.6));
                break;
            case PowerReactionKind.Awe:
                PsycheMechanic.Experience(world, observer, LifeEventKind.SawPower, npc.Id.Value, now, strength * (0.5 + p.Openness / 100.0) * FaithMechanic.AweOf(world, observer, ctx.CurrentMs), // #305: quem crê se admira mais
                    new LifeEventImpact(60, Joy: 0.4));
                FaithMechanic.Practiced(world, observer, Domain.Objects.FaithRules.Witness, ctx.CurrentMs);
                Bond(RelationshipEventType.Help);
                break;
            default:
                PsycheMechanic.Experience(world, observer, LifeEventKind.SawPower, npc.Id.Value, now, strength * (1.5 - p.Agreeableness / 100.0),
                    new LifeEventImpact(60, Fear: 0.2, Anger: 0.5));
                Bond(RelationshipEventType.Betrayal);
                Violence.AddGrudge(world, observer.Id.Value, npc.Id.Value, "medo_de_poder", reaction.Strength / 2, now);
                break;
        }
        return reaction.Kind;

        void Bond(RelationshipEventType what)
        {
            var bond = world.GetOrCreateRelationship(new RelationshipKey(observer.Id, npc.Id), now);
            bond.ApplyEvent(what, world.FamilyRules);
            bond.MarkContact(now);
        }
    }
}
