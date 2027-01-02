using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: o que a passagem de quem corre faz com quem a viu. Cada um reage pelo que percebeu (a distância, o vento, se deu para saber quem era), pelo temperamento e pelo costume:
/// quem já viu isso muitas vezes mal olha. O susto, o medo e a admiração viram emoção e lembrança; o primeiro espanto vira fato, que corre de boca em boca pela conversa de sempre.</summary>
public static partial class HighSpeed
{
    /// <summary>Até quantos metros se reconhece quem arranca ou para.</summary>
    private const double FaceM = 8;

    /// <summary>Até quantos metros o vento da passagem alcança, e até quantos se fala com quem está ao lado.</summary>
    private const double GustM = 4, BesideM = 3;

    /// <summary>A lembrança que ainda está viva: quem a tem não se espanta de novo.</summary>
    private const double UsedTo = 30;

    /// <summary>Quem viu passar, e o ponto do caminho que ficou mais perto dele.</summary>
    private readonly record struct Onlooker(Npc Who, CellCoord At, double Meters, bool Face);

    /// <summary>Passou, arrancou ou parou à vista de alguém. <paramref name="shown"/>: parado, dá para ver quem é.</summary>
    private static void Astonish(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<CellCoord> cells, double mps, bool shown)
    {
        long now = world.CurrentDate.TotalMilliseconds, tick = ctx.CurrentTick;
        var seen = Onlookers(world, npc, cells, shown);
        if (seen.Count == 0) return;
        var ids = seen.Select(s => s.Who.Id.Value).ToHashSet();
        var tellers = new List<(Npc Who, bool Knows, CellCoord At, NoticeKind Kind, double Weight)>();
        foreach (var (other, at, meters, face) in seen)
        {
            bool knows = face || Follows(world, other, mps);
            long suspect = knows ? npc.Id.Value : Suspect(world, other, npc);
            var memories = other.Psyche?.Memories;
            bool first = memories?.Any(m => m.Kind == LifeEventKind.SawPower) != true;
            bool named = suspect >= 0 && memories?.Any(m => m.Kind == LifeEventKind.SawPower && m.Other == suspect) != true;
            bool again = !first && memories!.Any(m => m.Kind == LifeEventKind.SawPower && m.RehearsedTick == tick);
            if (again && !(knows && named)) continue; // já reagiu nesta hora, e não soube nada de novo
            double used = first ? 0 : PsycheMechanic.Strongest(world, other, LifeEventKind.SawPower, tick) / 100;
            double gust = shown ? 0 : Math.Max(0, 1 - meters / GustM) * Math.Min(1.5, mps / 30);
            var (kind, weight) = Moved(world, other, meters, gust, used);
            bool marked = first || named || used * 100 < UsedTo;
            var beside = kind == NoticeKind.Startle || other.ControllerId is not null ? null : Beside(world, other);
            world.Notice(other, new Noticed(kind, at, now, gust >= 0.35, beside is not null));
            if (marked)
            {
                PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, suspect >= 0 ? suspect : Knowledge.Nobody, tick, 0.4 + 0.4 * weight, FeltOf(kind));
                Keep(world, other, npc, suspect, knows, at, tick);
                ctx.LogEvent(WorldEventKind.StreakSeen, string.Create(CultureInfo.InvariantCulture,
                    $"{other.Id.Value}|{(knows ? npc.Id.Value : -1)}|{at.X}|{at.Y}|{(int)Math.Round(mps)}|{kind}"), ImpactSystem.SystemName);
                tellers.Add((other, knows, at, kind, first && !Gossip.HeardOf(other, WorldEventKind.RunnerSeen) ? 1 + weight : 0));
            }
            if (kind == NoticeKind.Startle) Flinch(world, ctx, other, at);
            if (beside is not null && other.ControllerId is null && !ids.Contains(beside.Id.Value)) Gossip.Converse(world, other, beside, tick, ctx); // "você viu aquilo?"
        }
        if (world.Press is not null) LivingWorld.Simulation.Press.PressIntake.Ran(world, ctx, npc, seen.ConvertAll(s => (s.Who, s.Face || Follows(world, s.Who, mps))), shown); // #1566
        if (tellers.Count == 0 || tellers.MaxBy(t => t.Weight) is not { Weight: > 0 } most) return;
        ctx.LogEvent(WorldEventKind.RunnerSeen, string.Create(CultureInfo.InvariantCulture,
            $"{(most.Knows ? npc.Id.Value : -1)}|{most.Who.Id.Value}|{most.At.X}|{most.At.Y}|{(int)Math.Round(mps)}|{most.Kind}"), ImpactSystem.SystemName);
        Gossip.LearnSight(world, WorldEventKind.RunnerSeen, tellers.ConvertAll(t => (t.Who, t.Knows ? npc.Id.Value : Knowledge.Nobody)));
    }

    /// <summary>Freou, caiu ou bateu à vista de alguém: ali o rastro vira gente.</summary>
    private static void Unmasked(WorldState world, TickContext ctx, Npc npc, double mps)
    {
        if (world.Players.Fast is not { RampS: > 0 } fast || mps < fast.BlurMps || !world.NeedsRules.Psyche.Enabled || !npc.IsAlive) return;
        Astonish(world, ctx, npc, [PlayerGround.PoseOf(world, npc)], mps, shown: true);
    }

    /// <summary>Quem viu, em ordem de id. De longe a face só se vê nas duas pontas do caminho, onde ele ainda não é um rastro.</summary>
    private static List<Onlooker> Onlookers(WorldState world, Npc npc, IReadOnlyList<CellCoord> cells, bool shown)
    {
        const int every = 8, sight = 20;
        double cellM = world.Players.CellM;
        var found = new SortedDictionary<long, Npc>();
        for (int i = 0; i < cells.Count + every - 1; i += every)
        {
            var cell = cells[Math.Min(i, cells.Count - 1)];
            foreach (var other in PowerWitness.Around(world, cell, sight))
                if (other.Id != npc.Id && !found.ContainsKey(other.Id.Value) && PowerWitness.SeesGround(world, other, cell)) found[other.Id.Value] = other;
        }
        var seen = new List<Onlooker>(found.Count);
        foreach (var other in found.Values)
        {
            var from = PlayerGround.PoseOf(world, other);
            double Far(CellCoord c) => Math.Sqrt((double)(c.X - from.X) * (c.X - from.X) + (double)(c.Y - from.Y) * (c.Y - from.Y)) * cellM;
            var near = cells[0];
            double least = Far(near);
            for (int i = 1; i < cells.Count; i++)
                if (Far(cells[i]) is var far && far < least) (near, least) = (cells[i], far);
            bool face = shown ? least <= FaceM : cells.Count > 1 && (FaceAt(cells[0]) || FaceAt(cells[^1]));
            if (!shown || face) seen.Add(new Onlooker(other, near, least, face));
            bool FaceAt(CellCoord end) => Far(end) <= FaceM && PowerWitness.SeesGround(world, other, end);
        }
        return seen;
    }

    /// <summary>Quem ele acha que era: o nome que lhe contaram, certo ou trocado, se não está vendo essa pessoa parada ali; -1 = não faz ideia.</summary>
    private static long Suspect(WorldState world, Npc observer, Npc runner)
    {
        long who = Gossip.NameIn(observer, WorldEventKind.RunnerSeen);
        return who >= 0 && who != observer.Id.Value && world.FindNpc(new NpcId(who)) is { IsAlive: true } named
            && (named.Id == runner.Id || !PowerWitness.InView(world, observer, named)) ? who : -1;
    }

    /// <summary>O que a passagem faz com ele: o vento perto assusta quem é nervoso; de longe, quem teme o risco tem medo e quem é aberto se admira. O costume apaga os três.</summary>
    private static (NoticeKind Kind, double Weight) Moved(WorldState world, Npc other, double meters, double gust, double used)
    {
        var p = other.Personality;
        double close = 0.5 + 0.5 * Math.Max(0, 1 - meters / (20 * world.Players.CellM)), nerves = 1.5 - p.EmotionalStability / 100.0, fresh = 1 - used;
        double startle = gust * nerves * (0.3 + 0.7 * fresh);
        double fear = (0.2 + 0.5 * p.RiskAversion / 100.0) * nerves * close * fresh, awe = (0.25 + 0.6 * p.Openness / 100.0) * close * fresh;
        return startle >= 0.5 ? (NoticeKind.Startle, Math.Min(1, startle)) : Math.Max(fear, awe) < 0.2 ? (NoticeKind.Look, Math.Max(fear, awe))
            : fear > awe ? (NoticeKind.Fear, Math.Min(1, fear)) : (NoticeKind.Awe, Math.Min(1, awe));
    }

    private static LifeEventImpact FeltOf(NoticeKind kind) => kind switch
    {
        NoticeKind.Startle => new LifeEventImpact(60, Fear: 0.5),
        NoticeKind.Fear => new LifeEventImpact(60, Fear: 0.4),
        NoticeKind.Awe => new LifeEventImpact(60, Fear: 0.05, Joy: 0.35),
        _ => new LifeEventImpact(50, Fear: 0.1, Joy: 0.1),
    };

    private static void Keep(WorldState world, Npc other, Npc npc, long suspect, bool knows, CellCoord at, long tick)
    {
        var who = suspect >= 0 ? world.FindNpc(new NpcId(suspect)) : null;
        string text = knows ? $"{other.Name} viu {npc.Name} correr como ninguém corre"
            : who is not null ? $"{other.Name} viu um rastro passar e achou que era {who.Name}" : $"{other.Name} viu um rastro passar e sentiu o vento, sem ver quem era";
        world.AddNpcMemory(other.Id, MemoryCategory.Episodic, text, 55, tick, who is null ? [] : [who.Id], at, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, who?.Id);
    }

    /// <summary>Quem está acordado bem ao lado dele, para comentar; nulo se está só.</summary>
    private static Npc? Beside(WorldState world, Npc other)
    {
        var here = PlayerGround.PoseOf(world, other);
        int cells = (int)Math.Ceiling(BesideM / world.Players.CellM);
        Npc? best = null;
        foreach (var near in PowerWitness.Around(world, here, cells))
            if (near.Id != other.Id && (best is null || near.Id.Value < best.Id.Value) && near.ControllerId is null && PowerWitness.SeesGround(world, near, here)
                && PlayerCombat.MetersBetween(world, near, other) <= BesideM) best = near;
        return best;
    }

    /// <summary>O susto: um passo para longe de onde ele passou. Quem está ocupado, ou é conduzido, fica onde está.</summary>
    private static void Flinch(WorldState world, TickContext ctx, Npc other, CellCoord at)
    {
        if (!world.FineTime || other.Interior is not null || other.CurrentAction != ActionType.Idle || !PassageWitnesses.Free(world, other)) return;
        var here = PlayerGround.PoseOf(world, other);
        var away = new CellCoord(here.X + Math.Sign(here.X - at.X), here.Y + Math.Sign(here.Y - at.Y));
        if (away != here) PassageWitnesses.StepToward(world, ctx, other, away, around: false);
    }
}
