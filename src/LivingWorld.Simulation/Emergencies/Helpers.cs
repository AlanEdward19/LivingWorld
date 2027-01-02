using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: quem acode sem ser jogado por ninguém. No assalto, o vizinho de coragem que ouviu (ou quem tem poder e ouve de mais longe); no alto do prédio, quem gosta da pessoa. Um só por
/// cena, que vai a pé e chega quando chega.</summary>
internal static class Helpers
{
    private const double PowerEarCells = 200;
    private const int WellEnough = 75;

    internal static void Call(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, long now)
    {
        var at = new CellCoord(scene.X, scene.Y);
        var who = world.FindNpc(new NpcId(scene.Who));
        Npc? best = null;
        double most = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Id.Value == scene.Who || scene.Held?.Contains(npc.Id.Value) == true || npc.City != who?.City || npc.AgeYears(world.CurrentDate) is < 18 or > 65) continue;
            double far = Scenes.Cells(at, PlayerGround.PoseOf(world, npc));
            double worth;
            if (scene.Kind == EmergencyScene.Ledge)
            {
                if (!world.Relationships.TryGetValue(new RelationshipKey(npc.Id, who.Id), out var tie) || tie.Affection < 20) continue; // só vai quem gosta dele: o resto olha da calçada
                worth = tie.Affection / (1 + far / 100);
            }
            else
            {
                bool gifted = world.Extraordinary.Enabled && world.CarrierOf(npc.Id) is { IsManifested: true };
                if (far > (gifted ? PowerEarCells : rules.HelpCells) || Unmoved(world, npc, scene)) continue;
                if (npc.Health < WellEnough) continue; // quem ainda está machucado da última não se mete em outra
                double brave = (npc.Personality.Altruism + 100 - npc.Personality.RiskAversion) / 200.0;
                if (ctx.OneShot($"emergency-help-{scene.Id}-{npc.Id.Value}").NextDouble() >= brave * (gifted ? 0.9 : 0.35)) continue;
                worth = (gifted ? 3 : 1) * brave / (1 + far / 20);
            }
            if (worth <= most || !Scenes.Free(world, npc)) continue;
            (best, most) = (npc, worth);
        }
        if (best is null) return;
        world.SetEmergencies(world.Emergencies!.Put(scene with { HelperPlus = best.Id.Value + 1 }));
        long arrives = Scenes.Send(world, ctx, best, Scenes.Helper, scene.Id, at, now, runs: true);
        if (scene.Kind == EmergencyScene.Ledge) arrives += (long)(scene.HeightM * 1500); // a escada
        ctx.ScheduleEventAtMs(arrives, EmergencySystem.SystemName, $"{EmergencySystem.Help}|{scene.Id}|{best.Id.Value}");
    }

    /// <summary>#1566: quem escolheu viver fora da lei não acode um estranho num assalto; só quem ele quer bem.</summary>
    private static bool Unmoved(WorldState world, Npc npc, EmergencyScene scene)
    {
        if (world.Press is null || world.DoubleLives is null || world.DoubleLifeOf(npc.Id.Value) is not { Side: HiddenLife.Outlaw }) return false;
        foreach (long id in scene.Held ?? [])
            if (world.Relationships.TryGetValue(new RelationshipKey(npc.Id, new NpcId(id)), out var tie) && tie.Affection >= 20) return false;
        return true;
    }

    internal static void Arrived(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, Npc npc, long now)
    {
        if (scene.Helper != npc.Id.Value || !Scenes.Holds(npc)) return;
        Scenes.Stand(world, ctx, npc, new CellCoord(scene.X, scene.Y));
        if (scene.Kind == EmergencyScene.Ledge) { Ledges.Talk(world, ctx, scene, npc, now); return; }
        if (scene.Kind is not (EmergencyScene.Holdup or EmergencyScene.Robbery) || world.FindNpc(new NpcId(scene.Who)) is not { IsAlive: true } robber) return;
        if (PowerConduct.Answer(world, ctx, npc, robber, scene.Held is [var first, ..] ? first : 0)) return; // o poder já resolve: a cena confere a cada passo se quem assalta caiu
        double chance = Nerve(world, npc, robber);
        if (ctx.OneShot($"emergency-face-{scene.Id}-{npc.Id.Value}").NextDouble() < chance) Holdups.Foil(world, ctx, scene, robber, npc, now);
        else
        {
            LivingWorld.Simulation.Crime.Violence.Fight(world, ctx, robber, npc, "assalto", ctx.OneShot($"emergency-fight-{scene.Id}"), held: LivingWorld.Simulation.Crime.Violence.Held(world, robber, npc)); // reagiu contra quem se meteu
            Scenes.Release(world, npc.Id.Value);
        }
    }

    /// <summary>A chance de quem assalta largar tudo diante desta pessoa: a força dela contra a dele, o que ela mostra de poder e a fama da máscara.</summary>
    internal static double Nerve(WorldState world, Npc npc, Npc robber)
    {
        double mine = npc.MuscleMass * AttributeMechanic.StrengthMultiplier(world, npc), his = Math.Max(1, robber.MuscleMass * AttributeMechanic.StrengthMultiplier(world, robber));
        double chance = 0.45 * mine / his;
        if (PowerMobility.HeightM(world, npc) > 0) chance += 0.4; // veio do céu
        if (world.DoubleLifeOf(npc.Id.Value) is { Masked: true } life) chance += Math.Min(0.3, 0.05 * (life.Good + life.Bad));
        return Math.Clamp(chance, 0.1, 0.95);
    }
}
