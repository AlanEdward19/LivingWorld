using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: o que toda cena tem: pôr gente a caminho, segurar quem está nela, soltar no fim e contar como acabou.</summary>
internal static class Scenes
{
    internal const string Action = "emergency", Author = "author", Held = "held", Helper = "helper";
    internal const long BeatMs = 1000;

    /// <summary>De que velocidade se anda para lá (m/s): apressado, sem correr.</summary>
    private const double WalkMps = 1.8, RunMps = 3.5;

    internal static bool Holds(Npc npc) => npc.BodyTask is { Action: Action };

    /// <summary>Dona do próprio corpo agora: acordada, sem tarefa, sem dono, solta e de pé.</summary>
    internal static bool Free(WorldState world, Npc npc) =>
        npc is { IsAlive: true, ControllerId: null, BodyTask: null, CarriedBy: null, Arms: null, Health: > 40 } && npc.CurrentAction != ActionType.Sleep && !world.IsHeld(npc.Id)
        && !Impacts.Down(world, npc) && !PowerCombat.IsHeld(world, npc) && Aftershock.Of(world, npc) is null && !Burials.Serves(world, npc.Id.Value) // #1460, #1461: abalado, ou levando um morto
        && world.Emergencies?.Scenes.Any(s => s.Who == npc.Id.Value || s.Held?.Contains(npc.Id.Value) == true) != true;

    /// <summary>Fora de combate: caído, preso por alguém, nos braços de alguém, detido ou morto.</summary>
    internal static bool Stopped(WorldState world, Npc? npc) =>
        npc is not { IsAlive: true } || Impacts.Down(world, npc) || PowerCombat.IsHeld(world, npc) || npc.CarriedBy is not null || world.IsHeld(npc.Id);

    internal static double Cells(CellCoord a, CellCoord b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Sai de onde está e vai a pé até lá, pela porta e pela rua. Devolve quando chega.</summary>
    internal static long Send(WorldState world, TickContext ctx, Npc npc, string use, long scene, CellCoord to, long now, bool runs = false, string action = Action)
    {
        var from = PlayerGround.PoseOf(world, npc);
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.SetFine(null);
        npc.MoveTo(from, ctx.CurrentTick);
        long arrives = now + 1 + (from == to ? 0 : (long)(Cities.Streets.Escape.Steps(world, FireExit.Path(world, npc, from, to)) * WorldScale.CellMeters / (runs ? RunMps : WalkMps) * 1000));
        Keep(npc, use, scene, to, ctx.CurrentMs, arrives + 6 * WorldMillis.PerHour, action);
        if (from != to)
        {
            npc.SetCurrentActionAtMs(ActionType.Travel, ctx.CurrentMs);
            npc.SetTravelLeg(to, Math.Max(ctx.CurrentMs + 1, arrives));
        }
        return arrives;
    }

    internal static void Keep(Npc npc, string use, long scene, CellCoord at, long now, long until, string action = Action)
    {
        npc.SetBodyTask(new BodyTask(action, now, until) { Use = use, Units = scene, CellX = at.X, CellY = at.Y });
        npc.Step(until, 0, now);
    }

    /// <summary>Chegou: está lá, parado.</summary>
    internal static void Stand(WorldState world, TickContext ctx, Npc npc, CellCoord at)
    {
        FireCrew.Shift(world, npc, at, ctx.CurrentTick);
        npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
    }

    internal static void Release(WorldState world, long? id)
    {
        if (id is not { } who || world.FindNpc(new NpcId(who)) is not { IsAlive: true } npc || !Holds(npc)) return;
        FireCrew.Free(world, npc);
    }

    /// <summary>O próximo passo da cena. Num avanço de uma hora de uma vez ninguém pode intervir no meio dela: em vez de um passo por segundo, vai direto ao que já passou (o fim, ou agora).</summary>
    internal static void Next(TickContext ctx, EmergencyScene scene, long at) => ctx.ScheduleEventAtMs(Math.Max(at, scene.Aircraft && scene.Helper >= 0 ? ctx.CurrentMs : Math.Min(scene.EndMs, ctx.CurrentMs)), EmergencySystem.SystemName, $"{EmergencySystem.Beat}|{scene.Id}");

    /// <summary>Acabou: solta todo mundo, guarda a frase e põe na lembrança de quem viveu.</summary>
    internal static void End(WorldState world, TickContext ctx, EmergencyScene scene, string text, bool good, long now, params Npc?[] lived)
    {
        var (x, y, _) = scene.At(now);
        world.SetEmergencies(world.Emergencies!.Close(scene, new EmergencyEnd(scene.Id, scene.Kind, now, (int)x, (int)y, text, good)));
        if (world.Press is not null) LivingWorld.Simulation.Press.PressIntake.Ended(world, ctx, scene, good, now, lived); // #1566: antes de soltar: a cena ainda está de pé
        Release(world, scene.Who);
        foreach (long id in scene.Held ?? []) Release(world, id);
        Release(world, scene.Helper);
        foreach (var npc in lived.OfType<Npc>().Where(n => n.IsAlive).DistinctBy(n => n.Id.Value))
            world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, text, 75, ctx.CurrentTick, [.. lived.OfType<Npc>().Where(o => o.Id != npc.Id).Select(o => o.Id)], new CellCoord((int)x, (int)y),
                LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, null);
    }

    /// <summary>O que só esta pessoa guarda da cena.</summary>
    internal static void Remember(WorldState world, TickContext ctx, Npc npc, string text, IEnumerable<Npc> others) =>
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, text, 75, ctx.CurrentTick, [.. others.Select(o => o.Id)], PlayerGround.PoseOf(world, npc), LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, null);

    /// <summary>A gratidão de quem foi salvo por quem o salvou, e a fama da máscara, se ele usa uma.</summary>
    internal static void Thank(WorldState world, TickContext ctx, Npc saved, Npc hero)
    {
        DoubleLife.Deed(world, hero, good: true);
        if (saved.Id == hero.Id || DoubleLife.Fools(world, saved, hero)) return; // quem ele agradece é o mascarado, não a pessoa
        var tie = world.GetOrCreateRelationship(new RelationshipKey(saved.Id, hero.Id), ctx.CurrentTick);
        tie.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        tie.MarkContact(ctx.CurrentTick);
    }

    /// <summary>Como quem viu chama esta pessoa: pelo nome da máscara, se ela está com uma.</summary>
    internal static string Called(WorldState world, Npc npc) => DoubleLife.Masked(world, npc) ? DoubleLife.NameOf(world, npc)! : npc.Name;
}
