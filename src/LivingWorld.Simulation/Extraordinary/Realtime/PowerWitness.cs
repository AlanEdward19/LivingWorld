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
using LivingWorld.Simulation.Extraordinary.Mechanics;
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

    /// <summary>Até quantas células se enxerga na rua.</summary>
    private static int Sight(WorldState world) =>
        world.Extraordinary.Conduct?.SightM is { } meters ? Math.Max(1, (int)(meters / world.Players.CellM)) : SightCells;

    /// <summary>Há no cenário alguma cultura que reage?</summary>
    public static bool Reacts(WorldState world)
    {
        var rules = world.Extraordinary.CulturalResponses;
        for (int i = 0; i < rules.Count; i++)
            if (rules[i].Reaction is not null) return true;
        return false;
    }

    /// <summary>Enxerga <paramref name="npc"/> agora, seja ele quem for (até alguém da própria casa).</summary>
    internal static bool InView(WorldState world, Npc observer, Npc npc) =>
        InView(world, observer, npc, PlayerGround.PoseOf(world, npc), PlayerGround.InsideBuilding(world, npc), Sight(world), SeeThroughMechanic.Exists(world));

    /// <summary>Enxerga o chão de <paramref name="cell"/> agora: acordado, perto e sem parede no meio.</summary>
    internal static bool SeesGround(WorldState world, Npc observer, CellCoord cell)
    {
        if (!observer.IsAlive || observer.CurrentAction == ActionType.Sleep) return false;
        var from = PlayerGround.PoseOf(world, observer);
        int sight = Sight(world);
        return Math.Abs(from.X - cell.X) <= sight && Math.Abs(from.Y - cell.Y) <= sight
            && SamePlace(world, observer, from, BuildingGroundIndex.Covering(world, cell)?.Id.Value);
    }

    /// <summary>Quem vê o portador agora: acordado, perto, no mesmo lugar (rua ou o mesmo prédio) e de outra casa.</summary>
    internal static bool Sees(WorldState world, Npc observer, Npc npc) =>
        !SameHome(observer, npc) && InView(world, observer, npc, PlayerGround.PoseOf(world, npc), PlayerGround.InsideBuilding(world, npc), Sight(world), SeeThroughMechanic.Exists(world));

    private static bool SameHome(Npc observer, Npc npc) => observer.Household is { } home && npc.Household == home;

    /// <summary>Enxerga <paramref name="npc"/>, seja quem for. O que vale para todos vem já lido (quem varre os vivos o lê uma vez): onde ele está, o alcance
    /// da vista e se há no cenário quem veja através de parede.</summary>
    internal static bool InView(WorldState world, Npc observer, Npc npc, CellCoord here, long? inside, int sight, bool through)
    {
        if (observer.Id == npc.Id || !observer.IsAlive || observer.City != npc.City || observer.CurrentAction == ActionType.Sleep) return false;
        if (!through && observer.Interior is { } within && (inside is { } building ? within.Building.Value != building : within.Floor.Value > 0)) return false;
        if (observer.Harms is not null) sight = sight * observer.Left(BodyHarm.Sight) / 100; // #1158
        var from = PlayerGround.PoseOf(world, observer);
        if (Math.Abs(from.X - here.X) > sight || Math.Abs(from.Y - here.Y) > sight) return false;
        return SamePlace(world, observer, from, inside) || through && SeeThroughMechanic.Reaches(world, observer, from, here);
    }

    /// <summary>Nenhuma parede entre os dois: na rua, ou no mesmo prédio.</summary>
    private static bool SamePlace(WorldState world, Npc observer, CellCoord from, long? inside)
    {
        if (observer.Interior is { } within && (inside is { } building ? within.Building.Value != building : within.Floor.Value > 0)) return false;
        // da rua não se vê quem está dentro de casa: o índice do chão responde sem buscar a planta do prédio de cada um
        if (inside is null && observer.Interior is { } at && BuildingGroundIndex.Covering(world, from)?.Id == at.Building) return false;
        return PlayerGround.InsideBuilding(world, observer) == inside;
    }

    /// <summary>#1397: alguém de fora da casa dele enxerga este chão agora? Quem viaja por poder fica de fora: onde ele está sai da corrida dele, que pode estar perguntando por este.</summary>
    internal static bool AnyoneAt(WorldState world, Npc npc, CellCoord cell)
    {
        foreach (var other in Around(world, cell, Sight(world)))
            if (other.Id != npc.Id && !SameHome(other, npc) && !(other.CurrentAction == ActionType.Travel && world.CarrierOf(other.Id) is not null) && SeesGround(world, other, cell)) return true;
        return false;
    }

    internal static bool AnyoneSees(WorldState world, Npc npc, NpcId? besides = null)
    {
        var here = PlayerGround.PoseOf(world, npc);
        long? inside = PlayerGround.InsideBuilding(world, npc);
        int sight = Sight(world);
        bool through = SeeThroughMechanic.Exists(world);
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.Id != besides && !SameHome(other, npc) && InView(world, other, npc, here, inside, sight, through)) return true;
        return false;
    }

    /// <summary>#1155: quem está acordado e o vê agora, em ordem de id.</summary>
    internal static List<Npc> Watching(WorldState world, Npc npc)
    {
        var here = PlayerGround.PoseOf(world, npc);
        long? inside = PlayerGround.InsideBuilding(world, npc);
        int sight = Sight(world);
        bool through = SeeThroughMechanic.Exists(world);
        return Around(world, here, sight).Where(n => InView(world, n, npc, here, inside, sight, through)).DistinctBy(n => n.Id).OrderBy(n => n.Id.Value).ToList();
    }

    /// <summary>#825: quem pode testemunhar um crime em <paramref name="where"/>, em ordem de id: quem está na célula e, se o crime foi com poder e o cenário
    /// pede (<see cref="PowerConductRules.SeenStrikes"/>), todos que enxergam o autor.</summary>
    internal static List<Npc> Of(WorldState world, Npc offender, CellCoord where, string motive)
    {
        var present = world.AliveNpcIndex.At(where).Where(n => n.Id != offender.Id);
        if (motive == PowerCombat.Motive && world.Extraordinary.Conduct is { SeenStrikes: true })
        {
            var here = PlayerGround.PoseOf(world, offender);
            long? inside = PlayerGround.InsideBuilding(world, offender);
            int sight = Sight(world);
            bool through = SeeThroughMechanic.Exists(world);
            present = present.Union(Around(world, here, sight).Where(n => InView(world, n, offender, here, inside, sight, through)));
        }
        if (world.Players.Fast is not null) present = present.Where(n => HighSpeed.Recognizes(world, n, offender)); // #1163: quem só viu um rastro não sabe quem foi
        return present.OrderBy(n => n.Id.Value).ToList();
    }

    /// <summary>Quem pode estar a até <paramref name="sight"/> células de <paramref name="here"/>, com sobra e repetição, sem percorrer os vivos do mundo: quem está
    /// parado sai do índice por bloco; quem viaja e quem está dentro de prédio têm a pose noutra célula, e vêm das listas deles.</summary>
    internal static IEnumerable<Npc> Around(WorldState world, CellCoord here, int sight)
    {
        var index = world.AliveNpcIndex;
        int x0 = AliveNpcIndex.BlockOf(here.X - sight), x1 = AliveNpcIndex.BlockOf(here.X + sight);
        int y0 = AliveNpcIndex.BlockOf(here.Y - sight), y1 = AliveNpcIndex.BlockOf(here.Y + sight);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > index.Alive.Count) return index.Alive;
        var near = new List<Npc>();
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                foreach (var cell in index.OccupiedInBlock(x, y)) near.AddRange(cell.Bucket);
        if (world.FineTime) near.AddRange(index.Travellers());
        foreach (var group in index.InteriorGroups())
        {
            if (world.FindBuilding(new BuildingId(group.Building)) is not { Position: { } origin }) continue;
            foreach (var npc in group.People)
                if (npc.Interior is { } inside && Math.Abs(origin.X + inside.LocalCell.X - here.X) <= sight && Math.Abs(origin.Y + inside.LocalCell.Y - here.Y) <= sight) near.Add(npc);
        }
        return near;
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
        int sight = Sight(world);
        bool through = SeeThroughMechanic.Exists(world);
        List<(Npc Observer, ExtraordinaryCulturalResponseRule Rule, PowerReaction Reaction)>? fresh = null;
        int next = 0;
        int? culture = null;
        (ExtraordinaryCulturalResponseRule Rule, PowerReaction Reaction)? found = null; // a regra da última cultura vista: a vila costuma ter uma só
        foreach (var observer in world.AliveNpcIndex.Alive)
        {
            while (before is not null && next < before.Count && before[next] < observer.Id.Value) next++;
            if (before is not null && next < before.Count && before[next] == observer.Id.Value) continue;
            if (culture != observer.Culture.Id) (culture, found) = (observer.Culture.Id, RuleFor(world, observer.Culture.Id, power));
            if (found is not { } rule || SameHome(observer, npc) || !InView(world, observer, npc, here, inside, sight, through) || !HighSpeed.Recognizes(world, observer, npc)) continue;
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

    /// <summary>#1453: viu a mesma pessoa em dois lugares: sente como a cultura dele sente o que é de outro mundo, e a hostilidade vira má fama que a justiça lê. Sem regra, só o susto.</summary>
    internal static void Uncanny(WorldState world, TickContext ctx, Npc observer, Npc npc)
    {
        (ExtraordinaryCulturalResponseRule Rule, PowerReaction Reaction)? strongest = null;
        foreach (string id in world.CarrierOf(npc.Id)?.PowerIds ?? [])
            if (PowerEffects.Find(world, id) is { } power && RuleFor(world, observer.Culture.Id, power) is { } rule && (strongest is null || rule.Reaction.Strength > strongest.Value.Reaction.Strength)) strongest = rule;
        if (strongest is not { } felt)
        {
            PsycheMechanic.Experience(world, observer, LifeEventKind.SawPower, npc.Id.Value, ctx.CurrentTick, 1.5 - observer.Personality.EmotionalStability / 100.0, new LifeEventImpact(50, Fear: 0.25));
            return;
        }
        if (Feel(world, ctx, observer, npc, felt.Reaction) == PowerReactionKind.Hostility && world.CrimeOn) Justice.AddInfamy(world, npc.Id.Value, 1, violent: false, ctx.CurrentTick);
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
