using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1166: quem está perto de uma passagem. A luz se vê (acordado, sem parede no caminho), o som se ouve de dentro de casa, o tremor acorda quem
/// dorme; quem percebe reage pelo temperamento e pelo laço com quem atravessa: foge, corre para impedir, corre para ir junto, ou só guarda na lembrança.
/// Correr é correr: célula a célula, no tempo das pernas, e quem não chega a tempo não impede nem vai.</summary>
internal static class PassageWitnesses
{
    /// <summary>Quantas células corre quem foge, e até quantos metros alguém corre até a passagem.</summary>
    private const int FleeCells = 10;
    internal const int RunToM = 40;

    /// <summary>Cada pessoa percebe uma vez a mesma travessia, no primeiro sinal que a alcança.</summary>
    internal static void Notice(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, PassageStage stage, long atMs)
    {
        if (stage.ReachM <= 0) return;
        var here = PlayerGround.PoseOf(world, npc);
        long? inside = PlayerGround.InsideBuilding(world, npc);
        int reach = Cells(world, stage.ReachM), light = Cells(world, stage.LightM);
        bool through = SeeThroughMechanic.Exists(world);
        var known = (crossing.Witnesses ?? []).Select(w => w.Npc.Value).ToHashSet();
        var noticed = new List<(Npc Who, PassageSense How, double Closeness, bool Feared)>();
        foreach (var other in PowerWitness.Around(world, here, reach).DistinctBy(n => n.Id.Value).OrderBy(n => n.Id.Value))
        {
            if (other.Id == npc.Id || !other.IsAlive || known.Contains(other.Id.Value) || world.Multiverse!.OngoingOf(other.Id) is not null
                || world.Careers is not null && Careers.CareerWork.IsAway(world, other)) continue;
            double meters = PlayerCombat.MetersBetween(world, other, npc);
            bool awake = other.CurrentAction != ActionType.Sleep && !Objects.Fainting.Down(other);
            PassageSense? sense = awake && meters <= stage.LightM && PowerWitness.InView(world, other, npc, here, inside, light, through) ? PassageSense.Light
                : awake && meters <= stage.SoundM ? PassageSense.Sound
                : meters <= stage.TremorM ? PassageSense.Tremor : null;
            if (sense is { } how) noticed.Add((other, how, 1 - meters / (2 * stage.ReachM), KnowledgeMechanic.DangerAt(world, other, crossing.Cell, ctx.CurrentTick) > 0));
        }
        if (noticed.Count == 0) return;
        // só depois de ler o medo de todos: cada lembrança gravada desfaz o índice que essa leitura usa
        var fresh = noticed.ConvertAll(n => Feel(world, ctx, npc, crossing, n.Who, n.How, n.Closeness, n.Feared));
        world.TouchMultiverse().Put(world.Multiverse!.OngoingOf(npc.Id)! with
        {
            Witnesses = [.. crossing.Witnesses ?? [], .. fresh],
            RunMs = crossing.RunMs ?? (fresh.Any(w => w.Moves > 0) ? atMs + StrideMs(world) : null),
        });
    }

    /// <summary>Quanto leva uma célula correndo.</summary>
    internal static long StrideMs(WorldState world) => Math.Max(50, (long)Math.Round(world.Players.CellM / world.Players.RunMaxMps * 1000));

    private static int Cells(WorldState world, double meters) => (int)Math.Ceiling(meters / world.Players.CellM);

    private static PassageWitness Feel(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, Npc other, PassageSense sense, double closeness, bool feared)
    {
        var rules = Passages.RulesOf(world, crossing).Reactions;
        var reaction = other.ControllerId is not null ? PassageReaction.Remember // quem o jogador conduz decide por si
            : Decide(world, ctx, npc, crossing, other, sense, closeness, rules);
        double nerves = closeness * (1.5 - other.Personality.EmotionalStability / 100.0);
        // a primeira vez marca para sempre; quem já viu coisa assim fica com a memória emocional, que tem limite, e só guarda outra se passou a temer mais um lugar
        bool used = other.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower) == true;
        PsycheMechanic.Experience(world, other, LifeEventKind.SawPower, sense == PassageSense.Light ? npc.Id.Value : 0, ctx.CurrentTick, nerves,
            reaction == PassageReaction.Follow ? new LifeEventImpact(60, Fear: 0.1, Joy: 0.3) : new LifeEventImpact(60, Fear: reaction == PassageReaction.Flee ? 0.6 : 0.3));
        bool saw = sense == PassageSense.Light, arrived = crossing.Step == PassageStep.Arrive;
        bool scared = reaction == PassageReaction.Flee && !feared;
        if (!used || scared)
            world.AddNpcMemory(other.Id, MemoryCategory.Episodic, saw
                    ? arrived ? $"{other.Name} viu {npc.Name} surgir do nada" : $"{other.Name} viu {npc.Name} abrir uma passagem no ar"
                    : sense == PassageSense.Sound ? $"{other.Name} ouviu um estrondo que não soube explicar" : $"{other.Name} sentiu o chão tremer sem saber por quê",
                saw && !used ? 70 : 40, ctx.CurrentTick, saw ? [npc.Id] : [], crossing.Cell, LlmRules.Default.CanonicalMemoryImportanceThreshold,
                scared ? KnowledgeKind.Danger : KnowledgeKind.None, saw ? npc.Id : null);
        if (sense == PassageSense.Tremor) PlayerCommands.WakeNow(world, other);
        if (reaction != PassageReaction.Remember)
            ctx.LogEvent(WorldEventKind.PassageWitnessed, string.Create(CultureInfo.InvariantCulture,
                $"{other.Id.Value}|{npc.Id.Value}|{sense}|{reaction}|{crossing.Step}"), sourceSystem: Crossing.SourceSystem);
        int moves = reaction switch
        {
            PassageReaction.Remember => 0,
            // no passo de uma hora ninguém vê a corrida, e a hora seguinte já é outra: fica o susto, sem percorrer a rua
            PassageReaction.Flee => world.FineTime && other.Interior is null && Free(world, other) ? FleeCells : 0,
            _ => Cells(world, RunToM) * 2, // a volta por fora de um prédio também conta
        };
        return new PassageWitness(other.Id, sense, reaction, moves);
    }

    /// <summary>O que faz: o maior entre o que o temperamento, o medo e o laço pedem, com um sorteio pequeno só desta pessoa e desta travessia.</summary>
    private static PassageReaction Decide(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, Npc other, PassageSense sense, double closeness, PassageReactions rules)
    {
        var p = other.Personality;
        double fear = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.AffectOf(world, other, ctx.CurrentTick).Fear : 0;
        double courage = Math.Clamp(((100 - p.RiskAversion) * 0.6 + p.EmotionalStability * 0.4) / 100.0 - 0.3 * fear, 0, 1);
        double care = PossessionWill.CareFor(world, other, npc) / 100.0;
        var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"passage-witness-{other.Id.Value}-{npc.Id.Value}-{crossing.Number}"));
        double Noise() => (rng.NextDouble() - 0.5) * 0.1;
        double remember = 0.4 + Noise();
        double flee = rules.Flee * (0.65 * (1 - courage) + 0.2 * closeness) + Noise();
        double stop = 0, follow = 0;
        if (sense == PassageSense.Light && crossing.Step != PassageStep.Arrive && Reaches(world, npc, other)
            && world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) != LifeStage.Child)
        {
            stop = rules.Stop * (0.5 * care + 0.25 * courage) + Noise();
            follow = rules.Follow * (0.3 * care + 0.35 * p.Openness / 100.0 + 0.2 * courage) + Noise();
        }
        double most = Math.Max(remember, Math.Max(flee, Math.Max(stop, follow)));
        return most == remember ? PassageReaction.Remember : most == flee ? PassageReaction.Flee : most == stop ? PassageReaction.Stop : PassageReaction.Follow;
    }

    /// <summary>Dá para correr até lá: no mesmo chão, a uma corrida de distância e livre para ir.</summary>
    internal static bool Reaches(WorldState world, Npc npc, Npc other) =>
        Free(world, other) && RoofOf(world, other) == RoofOf(world, npc) && PlayerGround.FloorOf(other) == PlayerGround.FloorOf(npc)
        && PlayerCombat.MetersBetween(world, other, npc) <= RunToM;

    /// <summary>O prédio em que o corpo está agora; nulo na rua. Quem viaja guarda a origem como lugar até chegar: o que vale é o ponto da rota.</summary>
    internal static long? RoofOf(WorldState world, Npc npc) =>
        npc.Interior is null && npc.CurrentAction == ActionType.Travel && world.FineTime && PowerMobility.AirOf(world, npc) is null
            ? PlayerGround.BuildingIdAt(world, PlayerGround.PoseOf(world, npc)) : PlayerGround.InsideBuilding(world, npc);

    /// <summary>Dono do próprio corpo e do próprio tempo, de pé, e neste mapa: quem está no turno, na loja de fora ou de cama não vê nem acode, nem quem leva alguém nos braços.</summary>
    internal static bool Free(WorldState world, Npc npc) =>
        Impacts.CanBeMoved(world, npc) && Incursions.IncursionSystem.Walks(world, npc) && npc.ControllerId is null && npc.ControlledAction is null && npc.BodyTask is null && npc.CurrentAction != ActionType.Sleep
        && PowerMobility.AirOf(world, npc) is null
        && !Objects.Visits.Holds(world, npc) && !Objects.HomeHaulTrip.Holds(world, npc);

    /// <summary>Livre e sem passagem nenhuma a tratar: quem atravessa, ou corre por causa de quem atravessa, não acode nem vai buscar ninguém.</summary>
    internal static bool Unbound(WorldState world, Npc npc) => Free(world, npc) && !(world.Multiverse?.Ongoing is not null && Passages.Holds(world, npc.Id));

    /// <summary>Um passo de cada um que corre por causa da passagem, na ordem em que a perceberam. A lista se grava uma vez por passo, não por pessoa.</summary>
    internal static void Run(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, long atMs)
    {
        var witnesses = crossing.Witnesses!.ToArray();
        void Keep() => world.TouchMultiverse().Put(crossing with { Witnesses = witnesses, RunMs = witnesses.Any(w => w.Moves > 0) ? atMs + StrideMs(world) : null });
        for (int i = 0; i < witnesses.Length; i++)
        {
            if (witnesses[i].Moves == 0) continue;
            witnesses[i] = Moved(world, ctx, npc, crossing, witnesses[i], atMs);
            if (witnesses[i] is not { Moves: 0, Reaction: PassageReaction.Stop } || world.FindNpc(witnesses[i].Npc) is not { } other || !IsBeside(world, npc, other)) continue;
            Keep();
            if (Seize(world, ctx, npc, other, crossing)) return; // quem a alcança pode acabar com ela
        }
        Keep();
    }

    private static PassageWitness Moved(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, PassageWitness witness, long atMs)
    {
        var gaveUp = witness with { Reaction = PassageReaction.Remember, Moves = 0 };
        if (world.FindNpc(witness.Npc) is not { } other || !Free(world, other) || crossing.Step == PassageStep.Arrive && witness.Reaction != PassageReaction.Flee) return gaveUp;
        if (witness.Reaction == PassageReaction.Flee) PlayerCombat.StepAway(world, ctx, other, npc, 1);
        else if (IsBeside(world, npc, other)) return witness with { Moves = 0, BesideMs = atMs }; // chegou: quem vai junto espera ali
        else if (witness.Moves == 1 || !StepToward(world, ctx, other, crossing.Cell)) return gaveUp;
        return witness with { Moves = witness.Moves - 1 };
    }

    /// <summary>Um passo a caminho de <paramref name="to"/>, de onde o corpo está. Dentro de um prédio ele anda na planta; quem estava no posto do
    /// campo, ou passa da porta, fica na rua (#615: só o lugar mudava, e quem tinha posto ou cama não saía dele).</summary>
    /// <param name="around">#1361: se a linha reta esbarra em algo (um carro parado, uma casa), dá a volta pela rota.</param>
    /// <returns>Falso sem caminho.</returns>
    internal static bool StepToward(WorldState world, TickContext ctx, Npc who, CellCoord to, bool around = true)
    {
        var from = PlayerGround.PoseOf(world, who);
        if (around && !Straight(world, who, from, to))
        {
            int floor = PlayerGround.FloorOf(who);
            if (PlayerWalk.Route(world, who, floor, from, to, cell => PlayerGround.At(world, cell, floor)) is { } route)
            {
                if (route.Count == 0) return false; // já está ao lado do carro que tapa o lugar
                StepOnto(world, ctx, who, route[0]);
                return true;
            }
        }
        if (PlayerGround.OpenNeighbour(world, who, from, to) is not { } next || Distance(next, to) >= Distance(from, to)) return false; // sem caminho reto
        StepOnto(world, ctx, who, next);
        return true;
    }

    /// <summary>Indo sempre à vizinha mais perto se chega a <paramref name="to"/>? Pergunta-se a linha toda: quem desvia não volta atrás no passo seguinte.</summary>
    private static bool Straight(WorldState world, Npc who, CellCoord from, CellCoord to)
    {
        for (var at = from; at != to;)
        {
            if (PlayerGround.OpenNeighbour(world, who, at, to) is not { } next || Distance(next, to) >= Distance(at, to)) return false;
            at = next;
        }
        return true;
    }

    /// <summary>Um passo pelos cômodos do andar em que está, pelas portas de dentro: a linha reta pára na parede do quarto.</summary>
    /// <returns>Falso se não há passagem na planta.</returns>
    internal static bool StepIndoors(WorldState world, TickContext ctx, Npc who, CellCoord to)
    {
        int floor = PlayerGround.FloorOf(who);
        if (PlayerWalk.Route(world, who, floor, PlayerGround.PoseOf(world, who), to, cell => PlayerGround.At(world, cell, floor), blocked: null, hops: false) is not { Count: > 0 } route) return false;
        StepOnto(world, ctx, who, route[0]);
        return true;
    }

    internal static void StepOnto(WorldState world, TickContext ctx, Npc who, CellCoord next)
    {
        var road = Behavior.Decision.BehaviorDecisionSystem.RoadOf(world, who);
        if (who.CurrentAction == ActionType.Travel) who.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        if (who.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: { } origin }
            && PlayerGround.InsideBuilding(world, who) is { } here && (inside.Floor.Value > 0 || PlayerGround.BuildingIdAt(world, next) == here))
        {
            who.MoveWithinBuilding(new CellCoord(next.X - origin.X, next.Y - origin.Y));
            return;
        }
        if (who.Interior is not null) who.ExitBuilding();
        var left = who.CurrentLocation;
        who.MoveTo(next, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, who, left, ctx.CurrentTick); // #201
        Behavior.Decision.BehaviorDecisionSystem.PayRoad(world, ctx, who, road); // quem largou a viagem paga o que andou
    }

    private static long Distance(CellCoord a, CellCoord b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);

    internal static bool IsBeside(WorldState world, Npc npc, Npc other) =>
        PlayerGround.SameLevel(npc, other) && PlayerGround.PoseOf(world, npc) is var a && PlayerGround.PoseOf(world, other) is var b
        && Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1;

    /// <summary>Tenta segurar: quase sempre consegue com a mesma força, e cada vez menos contra alguém mais forte.</summary>
    /// <returns>Se isso acabou com a travessia.</returns>
    private static bool Seize(WorldState world, TickContext ctx, Npc npc, Npc other, OngoingCrossing crossing)
    {
        double grip = PowerCombat.Grip(world, other, npc);
        var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"passage-seize-{other.Id.Value}-{npc.Id.Value}-{crossing.Number}"));
        if (rng.NextDouble() >= Math.Clamp(grip, 0.25, 0.95)) return false;
        long until = world.CurrentDate.TotalMilliseconds + Math.Max(1, (long)Math.Round(Passages.RulesOf(world, crossing).Reactions.HoldMs * grip));
        npc.SetCombat((npc.Combat ?? new CombatState()) with { HeldUntilMs = until, HeldBy = other.Id.Value });
        return Passages.OnHeld(world, ctx, npc);
    }

    /// <summary>Quem está ao lado e quis ir junto, na ordem em que chegou; os que chegaram juntos, na ordem em que perceberam.</summary>
    internal static IReadOnlyList<NpcId> Beside(WorldState world, Npc npc, OngoingCrossing crossing) =>
        [.. (crossing.Witnesses ?? []).Where(w => w.Reaction == PassageReaction.Follow && world.FindNpc(w.Npc) is { } other && Free(world, other) && IsBeside(world, npc, other))
            .OrderBy(w => w.BesideMs ?? (w.Moves > 0 ? long.MaxValue : 0)).Take(Passages.RulesOf(world, crossing).Reactions.MaxFollowers).Select(w => w.Npc)];
}
