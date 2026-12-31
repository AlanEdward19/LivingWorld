using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Alguém que já olhou para um portal aberto e resolveu o que fazer. <paramref name="Moves"/>: os passos que ainda dá até ele; zero = fica onde está.</summary>
public sealed record PortalOnlooker(NpcId Npc, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Moves = 0);

/// <summary>#1453: um portal aberto não é só de quem o abriu. Quem anda por ali e pisa nele passa, criança também; quem o vê pode ir até ele, pelo que é e por quem já passou. Só se olha em volta
/// enquanto há um portal aberto, e só no passo fino, em que os corpos andam de verdade.</summary>
internal static class PortalCrowd
{
    internal const string LookEvent = "portal-look";
    private const long LookMs = 500;
    private const int OnlookersKept = 64;

    internal static void Watch(WorldState world, TickContext ctx, WorldPortal portal)
    {
        if (world.FineTime) Schedule(world, ctx, portal, LookMs);
    }

    private static void Schedule(WorldState world, TickContext ctx, WorldPortal portal, long inMs) =>
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + inMs, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{LookEvent}|{portal.Number}"));

    /// <summary>Está a caminho de um portal: a rotina espera.</summary>
    internal static bool Holds(WorldState world, NpcId npc)
    {
        foreach (var portal in world.Multiverse!.Portals ?? [])
            foreach (var one in portal.Onlookers ?? [])
                if (one.Npc == npc && one.Moves > 0) return true;
        return false;
    }

    internal static void Look(WorldState world, TickContext ctx, long number)
    {
        if (world.Multiverse!.PortalOf(number) is not { } portal || !world.FineTime) return;
        var known = portal.Onlookers?.ToList() ?? [];
        int reach = (int)Math.Ceiling(PassageWitnesses.RunToM / world.Players.CellM);
        Npc? through = null;
        bool changed = false;
        foreach (var other in PowerWitness.Around(world, portal.Cell, reach).DistinctBy(n => n.Id).OrderBy(n => n.Id.Value).ToArray())
        {
            if (other.ControllerId is not null || !Portals.CanEnter(world, other)) continue;
            if (PlayerGround.PoseOf(world, other) == portal.Cell && Portals.SamePlace(world, other, portal))
            {
                through ??= other; // um de cada vez: quem vem atrás passa na próxima olhada
                continue;
            }
            int at = known.FindIndex(o => o.Npc == other.Id);
            if (at < 0)
            {
                if (known.Count >= OnlookersKept || !PassageWitnesses.Free(world, other) || !PowerWitness.SeesGround(world, other, portal.Cell)) continue;
                known.Add(new PortalOnlooker(other.Id, Wants(world, ctx, portal, other) ? reach * 2 : 0));
                changed = true;
            }
            else if (known[at].Moves > 0)
            {
                bool walked = PassageWitnesses.Free(world, other) && PassageWitnesses.StepToward(world, ctx, other, portal.Cell);
                known[at] = known[at] with { Moves = walked ? known[at].Moves - 1 : 0 };
                if (known[at].Moves == 0) PlayerCommands.WakeNow(world, other);
                changed = true;
            }
        }
        if (changed)
        {
            portal = portal with { Onlookers = known };
            world.TouchMultiverse().Put(portal);
        }
        if (through is not null) Portals.Enter(world, ctx, portal, through.Id);
        Schedule(world, ctx, portal, known.Exists(o => o.Moves > 0) ? PassageWitnesses.StrideMs(world) : LookMs);
    }

    /// <summary>Vai? Quem o abriu e ainda não passou, vai: foi para isso que o abriu (numa linha nova, é o outro eu de quem viaja). Os demais pesam o medo contra a curiosidade e contra a falta de
    /// quem passou; a criança teme menos o que não conhece. O sorteio é pequeno, só desta pessoa e deste portal.</summary>
    private static bool Wants(WorldState world, TickContext ctx, WorldPortal portal, Npc other)
    {
        if (portal.Owner == other.Id && !portal.Used) return true;
        var p = other.Personality;
        bool child = world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) == LifeStage.Child;
        double fear = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.AffectOf(world, other, ctx.CurrentTick).Fear : 0;
        bool hunted = other.Combat is { HeldBy: > 0 } || KnowledgeMechanic.DangerAt(world, other, PlayerGround.PoseOf(world, other), ctx.CurrentTick) > 0; // o perigo daqui empurra, em vez de prender
        double courage = Math.Clamp(((100 - p.RiskAversion) * 0.6 + p.EmotionalStability * 0.4) / 100.0 + (child ? 0.15 : 0) - (hunted ? 0 : 0.3 * fear), 0, 1);
        double care = portal.Last is { } gone && world.FindNpc(gone) is { } dear && dear.Id != other.Id ? PossessionWill.CareFor(world, other, dear) / 100.0 : 0;
        double noise = (ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"portal-{portal.Link}-{other.Id.Value}")).NextDouble() - 0.5) * 0.1;
        return 0.45 * p.Openness / 100.0 + 0.35 * courage + 0.5 * care + (hunted ? 0.25 : 0) + noise > 0.8;
    }
}
