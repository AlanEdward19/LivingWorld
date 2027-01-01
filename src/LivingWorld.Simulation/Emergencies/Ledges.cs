using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: alguém de luto fundo sobe ao alto de um prédio e fica lá, sem saber o que fazer. Quem gosta dela vai até lá; qualquer um pode conversar. Ser ouvida acalma, e calma ela desce. Se
/// ninguém chega, quase sempre desce sozinha; às vezes perde o equilíbrio, e quem alcança a segura no ar. Quem passou por isso sai menos só do que subiu.</summary>
internal static class Ledges
{
    private const int CalmToHand = 60, CalmToDown = 100;
    private const double SlipChance = 0.3, ReachCells = 4, HearCells = 14, CatchCells = 10, FlyerCells = 250;
    internal const long TalkEveryMs = 15_000;

    private static int Floors(Building building) => Cities.BuildingLayoutCache.Of(building).Layout.Floors;

    internal static void Start(WorldState world, TickContext ctx, EmergencyRules rules, Npc npc, string cause, long now)
    {
        var here = PlayerGround.PoseOf(world, npc);
        Building? best = null;
        double worth = 0;
        foreach (var building in world.Buildings)
        {
            if (building.City != npc.City || building.Position is not { } lot || building.UnderWork is not null || Floors(building) < rules.LedgeFloors) continue;
            double w = Math.Min(Floors(building), 12) / (1 + Scenes.Cells(here, lot) / 100);
            if (w > worth) (best, worth) = (building, w);
        }
        if (best is null || PlayerGround.DoorOf(best) is not { } door) return;
        long id = world.Emergencies!.NextId;
        var scene = new EmergencyScene(id, EmergencyScene.Ledge, npc.Id.Value, door.Door.X, door.Door.Y, now, 0, cause) { Building = best.Id.Value };
        world.SetEmergencies(world.Emergencies.Put(scene));
        long up = Scenes.Send(world, ctx, npc, Scenes.Author, id, door.Door, now) + Floors(best) * 12_000L;
        ctx.ScheduleEventAtMs(up, EmergencySystem.SystemName, $"{EmergencySystem.Arrive}|{id}");
    }

    internal static void Up(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, long now)
    {
        if (world.FindNpc(new NpcId(scene.Who)) is not { IsAlive: true } npc || Scenes.Stopped(world, npc) || world.FindBuilding(new BuildingId(scene.Building)) is not { } building)
        {
            Close(world, scene);
            return;
        }
        var at = new CellCoord(scene.X, scene.Y);
        Scenes.Stand(world, ctx, npc, at);
        var on = scene with { Stage = EmergencyScene.On, StartMs = now, EndMs = now + rules.LedgeMinutes * 60_000L, HeightM = PowerMobility.HeightM(building) };
        Scenes.Keep(npc, Scenes.Author, scene.Id, at, now, on.EndMs + WorldMillis.PerHour);
        world.SetEmergencies(world.Emergencies!.Put(on));
        Helpers.Call(world, ctx, rules, on, now);
        Scenes.Next(ctx, on, now + 30 * Scenes.BeatMs);
    }

    private static void Close(WorldState world, EmergencyScene scene)
    {
        world.SetEmergencies(world.Emergencies!.Close(scene, null));
        Scenes.Release(world, scene.Who);
        Scenes.Release(world, scene.Helper);
    }

    /// <summary>Continua lá em cima e dona de si: quem foi levada, presa ou tem quem a jogue já não está nesta cena.</summary>
    private static bool Still(WorldState world, EmergencyScene scene, Npc npc) =>
        npc.ControllerId is null && !Scenes.Stopped(world, npc) && Scenes.Cells(PlayerGround.PoseOf(world, npc), new CellCoord(scene.X, scene.Y)) <= ReachCells;

    /// <summary>Uma conversa: quanto acalma sai de quem fala (afeto entre os dois, jeito de quem escuta). Devolve a frase.</summary>
    internal static string Talk(WorldState world, TickContext ctx, EmergencyScene scene, Npc by, long now)
    {
        var npc = world.FindNpc(new NpcId(scene.Who))!;
        double fond = world.Relationships.TryGetValue(new RelationshipKey(npc.Id, by.Id), out var tie) ? Math.Max(0, tie.Affection) : 0;
        int calm = Math.Min(CalmToDown, scene.Calm + (int)(14 + 0.12 * by.Personality.Agreeableness + 0.10 * by.Personality.Altruism + 0.35 * fond));
        var heard = scene with { Calm = calm, TalkedMs = now, EndMs = Math.Max(scene.EndMs, now + 5 * 60_000L) }; // quem está sendo ouvido espera
        world.SetEmergencies(world.Emergencies!.Put(heard));
        if (calm >= CalmToDown) { Down(world, ctx, heard, by, now); return $"{npc.Name} respira fundo e aceita descer com você"; }
        if (by.ControllerId is null) ctx.ScheduleEventAtMs(now + TalkEveryMs, EmergencySystem.SystemName, $"{EmergencySystem.Help}|{scene.Id}|{by.Id.Value}"); // continua ali, conversando
        return calm >= CalmToHand ? $"{npc.Name} olha para você. Já dá para estender a mão" : $"{npc.Name} escuta e fala de {scene.Cause}";
    }

    /// <summary>Desceu em segurança, com alguém ou sozinha. O luto não some, mas pesa menos: alguém veio.</summary>
    internal static void Down(WorldState world, TickContext ctx, EmergencyScene scene, Npc? by, long now)
    {
        if (world.FindNpc(new NpcId(scene.Who)) is not { } npc || !Still(world, scene, npc)) { Close(world, scene); return; }
        Ground(world, ctx, scene, npc);
        if (by is not null)
        {
            Scenes.Thank(world, ctx, npc, by);
            PsycheMechanic.Experience(world, npc, LifeEventKind.AidReceived, by.Id.Value, ctx.CurrentTick, 1, new LifeEventImpact(80, Grief: -0.35, Joy: 0.25));
            PsycheMechanic.Experience(world, by, LifeEventKind.AidGiven, npc.Id.Value, ctx.CurrentTick);
        }
        else PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(60, Grief: -0.15));
        Scenes.End(world, ctx, scene, by is null ? $"{npc.Name} desceu do alto do prédio" : $"{Scenes.Called(world, by)} ouviu {npc.Name} no alto do prédio, e os dois desceram juntos", true, now, npc, by);
    }

    private static void Ground(WorldState world, TickContext ctx, EmergencyScene scene, Npc npc)
    {
        if (world.FindBuilding(new BuildingId(scene.Building)) is { } building && PlayerGround.DoorOf(building) is { } door) Scenes.Stand(world, ctx, npc, door.Doorstep);
    }

    internal static void Step(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, long now)
    {
        if (scene.Stage != EmergencyScene.On) return;
        if (world.FindNpc(new NpcId(scene.Who)) is not { IsAlive: true } npc || !Still(world, scene, npc)) { Close(world, scene); return; }
        if (now < scene.EndMs) { Scenes.Next(ctx, scene, Math.Min(scene.EndMs, now + 30 * Scenes.BeatMs)); return; }
        if (scene.Calm > 0 || world.Players.Impact is null || ctx.OneShot($"emergency-slip-{scene.Id}").NextDouble() >= SlipChance) { Down(world, ctx, scene, null, now); return; }

        // perdeu o equilíbrio: cai para a rua, com o tempo que a altura dá
        if (world.FindBuilding(new BuildingId(scene.Building)) is not { } building || PlayerGround.DoorOf(building) is not { } door) { Close(world, scene); return; }
        Scenes.Release(world, npc.Id.Value);
        Scenes.Stand(world, ctx, npc, door.Doorstep);
        double seconds = Math.Sqrt(2 * scene.HeightM / 9.81);
        var fall = scene with { Kind = EmergencyScene.Fall, X = door.Doorstep.X, Y = door.Doorstep.Y, StartMs = now, EndMs = now + (long)(seconds * 1000) + 200 };
        world.SetEmergencies(world.Emergencies!.Put(fall));
        Impacts.Push(world, ctx, npc, door.Doorstep.X - scene.X, door.Doorstep.Y - scene.Y, Impacts.MassKg(world, npc) * 1.2, "queda", null, defended: false,
            from: (door.Doorstep.X + 0.5, door.Doorstep.Y + 0.5, scene.HeightM));
        if (Flyer(world, npc) is { } hero) { Catch(world, ctx, fall, hero, now); return; }
        Scenes.Next(ctx, fall, fall.EndMs);
    }

    /// <summary>Alguém com asas ou pressa bastante, por perto e acordado, que ninguém joga: chega antes do chão.</summary>
    private static Npc? Flyer(WorldState world, Npc npc)
    {
        if (!world.Extraordinary.Enabled) return null;
        var at = PlayerGround.PoseOf(world, npc);
        foreach (var (state, hero) in world.LivingCarriers())
            if (state.IsManifested && hero.Id != npc.Id && hero.AgeYears(world.CurrentDate) >= 14 && hero.Personality.Altruism >= 40 && Scenes.Free(world, hero) && Scenes.Cells(at, PlayerGround.PoseOf(world, hero)) <= FlyerCells
                && PowerEffects.Powers(world, state).Any(p => p.Effects.Any(e => e.StartsWith("movement.ascend:", StringComparison.Ordinal) || e.StartsWith("movement.tether:", StringComparison.Ordinal)))) return hero;
        return null;
    }

    /// <summary>Dá para segurar quem cai? Só quem voa ou tem força de sobra, e está no caminho.</summary>
    internal static bool Catches(WorldState world, Npc hero, EmergencyScene scene, Npc npc) =>
        Impacts.Moving(world, npc) is { } falling && Scenes.Cells(PlayerGround.PoseOf(world, hero), new CellCoord((int)falling.X, (int)falling.Y)) <= CatchCells
        && (PowerMobility.HeightM(world, hero) > 0 || AttributeMechanic.StrengthMultiplier(world, hero) >= 2);

    internal static void Catch(WorldState world, TickContext ctx, EmergencyScene scene, Npc hero, long now)
    {
        var npc = world.FindNpc(new NpcId(scene.Who))!;
        npc.SetCombat((npc.Combat ?? new CombatState()) with { Thrown = null, HeldUntilMs = 0, HeldBy = 0 });
        Scenes.Stand(world, ctx, npc, new CellCoord(scene.X, scene.Y));
        world.ReplaceNpcWakeAtMs(npc.Id.Value, ctx.CurrentMs + 60_000);
        PsycheMechanic.Experience(world, npc, LifeEventKind.AidReceived, hero.Id.Value, ctx.CurrentTick, 1, new LifeEventImpact(90, Grief: -0.3, Joy: 0.3));
        Scenes.Thank(world, ctx, npc, hero);
        Scenes.End(world, ctx, scene, $"{Scenes.Called(world, hero)} segurou {npc.Name} no ar", true, now, npc, hero);
    }

    internal static void Fallen(WorldState world, TickContext ctx, EmergencyScene scene, long now)
    {
        var npc = world.FindNpc(new NpcId(scene.Who));
        Scenes.End(world, ctx, scene, npc is { IsAlive: true } ? $"{npc.Name} caiu do alto de um prédio e sobreviveu" : $"{npc?.Name ?? "Alguém"} caiu do alto de um prédio, e ninguém chegou a tempo", false, now, npc);
    }

    // --- quem joga ---

    /// <summary>O que quem joga pode fazer por quem está no alto: conversar (de perto ou da calçada) e, já calma, dar a mão.</summary>
    internal static IEnumerable<OfferUse> Uses(WorldState world, Npc npc, EmergencyScene scene, long now)
    {
        double far = Scenes.Cells(PlayerGround.PoseOf(world, npc), new CellCoord(scene.X, scene.Y)), up = Math.Abs(PowerMobility.HeightM(world, npc) - scene.HeightM);
        if (far > HearCells) yield break;
        if (now >= scene.TalkedMs + TalkEveryMs) yield return new OfferUse("talk", up <= 6 ? "Conversar com calma" : "Conversar da calçada", 0, null, false);
        if (scene.Calm >= CalmToHand && far <= ReachCells && up <= 6) yield return new OfferUse("hand", "Dar a mão e descer juntos", 0, null, false);
    }
}
