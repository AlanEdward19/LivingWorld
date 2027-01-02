using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Emergencies;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: o assalto na rua e o roubo a caixa. Quem assalta vai a pé até lá, rende quem está ali e só leva a moeda se ninguém o parar até o fim: caído, preso, carregado ou convencido a se
/// entregar, o assalto acaba. A moeda só muda de mão; o crime é o de sempre (testemunha, processo, cadeia).</summary>
internal static class Holdups
{
    private const double SightCells = 60, TouchCells = 3, LostCells = 8;
    internal const long MaskedMs = 20 * 60_000;

    /// <summary>O caixa mais cheio da cidade que não é dele nem de onde trabalha.</summary>
    internal static Workplace? Till(WorldState world, EmergencyRules rules, Npc npc)
    {
        Workplace? best = null;
        foreach (var shop in world.Workplaces)
            if (shop.City == npc.City && shop.Owner != npc.Id && !shop.Employees.Contains(npc.Id) && shop.Treasury.Amount >= rules.RobberyTill
                && (best is null || shop.Treasury.Amount > best.Treasury.Amount) && shop.Building is { } at && world.FindBuilding(at)?.Position is not null) best = shop;
        return best;
    }

    private static Npc? Mark(WorldState world, EmergencyRules rules, Npc npc)
    {
        var here = PlayerGround.PoseOf(world, npc);
        Npc? best = null;
        double near = SightCells;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == npc.Id || other.City != npc.City || other.Wallet.Amount < rules.HoldupPurse || other.Interior is not null || other.AgeYears(world.CurrentDate) < 18
                || other.Household is { } home && home == npc.Household || other.ControllerId is null && !Scenes.Free(world, other)) continue;
            double far = Scenes.Cells(here, PlayerGround.PoseOf(world, other));
            if (far >= near || PlayerGround.InsideBuilding(world, other) is not null || world.Relationships.TryGetValue(new RelationshipKey(npc.Id, other.Id), out var tie) && tie.Affection >= 20) continue;
            (best, near) = (other, far);
        }
        return best;
    }

    internal static void Start(WorldState world, TickContext ctx, EmergencyRules rules, Npc npc, string kind, string cause, long now)
    {
        long id = world.Emergencies!.NextId;
        CellCoord to;
        EmergencyScene scene;
        if (kind == EmergencyScene.Robbery)
        {
            if (Till(world, rules, npc) is not { } shop || shop.Building is not { } housed || world.FindBuilding(housed) is not { } building || PlayerGround.DoorOf(building) is not { } door) return;
            to = door.Door;
            scene = new EmergencyScene(id, kind, npc.Id.Value, to.X, to.Y, now, 0, cause) { Building = building.Id.Value, Held = [] };
        }
        else
        {
            if (Mark(world, rules, npc) is not { } victim) return;
            to = PlayerGround.PoseOf(world, victim);
            scene = new EmergencyScene(id, kind, npc.Id.Value, to.X, to.Y, now, 0, cause) { Held = [victim.Id.Value] };
        }
        world.SetEmergencies(world.Emergencies.Put(scene));
        ctx.ScheduleEventAtMs(Scenes.Send(world, ctx, npc, Scenes.Author, id, to, now), EmergencySystem.SystemName, $"{EmergencySystem.Arrive}|{id}");
    }

    /// <summary>Chegou ao alvo. A vítima andou? Vai atrás, no máximo duas vezes; de longe, desiste.</summary>
    internal static void Begin(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, long now)
    {
        var npc = world.FindNpc(new NpcId(scene.Who));
        if (npc is null || Scenes.Stopped(world, npc)) { Quit(world, scene); return; }
        var at = new CellCoord(scene.X, scene.Y);
        Scenes.Stand(world, ctx, npc, at);
        List<Npc> held;
        if (scene.Kind == EmergencyScene.Robbery)
        {
            held = [.. world.AliveNpcIndex.Alive.Where(o => o.Id != npc.Id && PlayerGround.InsideBuilding(world, o) == scene.Building && o.AgeYears(world.CurrentDate) >= 18 && (o.ControllerId is not null || Scenes.Free(world, o))).OrderBy(o => o.Id.Value).Take(12)];
            if (held.Count == 0) { Quit(world, scene); return; } // fechado e vazio: seria um furto, e o furto tem o caminho dele
        }
        else
        {
            var victim = world.FindNpc(new NpcId(scene.Held![0]));
            var there = victim is null ? at : PlayerGround.PoseOf(world, victim);
            if (victim is not { IsAlive: true } || PlayerGround.InsideBuilding(world, victim) is not null || scene.Calm >= 2 && Scenes.Cells(at, there) > TouchCells || Scenes.Cells(at, there) > SightCells) { Quit(world, scene); return; }
            if (Scenes.Cells(at, there) > TouchCells)
            {
                world.SetEmergencies(world.Emergencies!.Put(scene with { X = there.X, Y = there.Y, Calm = scene.Calm + 1 }));
                ctx.ScheduleEventAtMs(Scenes.Send(world, ctx, npc, Scenes.Author, scene.Id, there, now, runs: true), EmergencySystem.SystemName, $"{EmergencySystem.Arrive}|{scene.Id}");
                return;
            }
            held = [victim];
        }
        long end = now + (scene.Kind == EmergencyScene.Robbery ? rules.RobberyMinutes * 60_000L : rules.HoldupSeconds * 1000L);
        Scenes.Keep(npc, Scenes.Author, scene.Id, at, now, end + WorldMillis.PerHour);
        if (npc.ControllerId is null && world.DoubleLives is not null && world.DoubleLifeOf(npc.Id.Value) is not null && !DoubleLife.Masked(world, npc)) // #1505: quem tem uma máscara assalta com ela, e a tira longe dali
        {
            DoubleLife.Disguise(world, ctx, npc, true);
            ctx.ScheduleEventAtMs(end + MaskedMs, EmergencySystem.SystemName, $"{EmergencySystem.Unmask}|{npc.Id.Value}");
        }

        foreach (var other in held)
        {
            PsycheMechanic.Experience(world, other, LifeEventKind.Violence, npc.Id.Value, ctx.CurrentTick, 0.6);
            if (other.ControllerId is not null) continue; // o corpo de quem joga ninguém prende: ele decide
            var where = PlayerGround.PoseOf(world, other);
            if (other.CurrentAction == ActionType.Travel) Scenes.Stand(world, ctx, other, where);
            else other.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
            Scenes.Keep(other, Scenes.Held, scene.Id, where, now, end + WorldMillis.PerHour);
        }
        var on = scene with { Stage = EmergencyScene.On, StartMs = now, EndMs = end, Held = [.. held.Select(h => h.Id.Value)], Calm = 0 };
        world.SetEmergencies(world.Emergencies!.Put(on));
        Helpers.Call(world, ctx, rules, on, now);
        Scenes.Next(ctx, on, now + Scenes.BeatMs);
    }

    private static void Quit(WorldState world, EmergencyScene scene)
    {
        world.SetEmergencies(world.Emergencies!.Close(scene, null));
        Scenes.Release(world, scene.Who);
        Scenes.Release(world, scene.Helper);
    }

    internal static void Step(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, long now)
    {
        if (scene.Stage != EmergencyScene.On) return;
        var npc = world.FindNpc(new NpcId(scene.Who));
        var victims = (scene.Held ?? []).Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().Where(v => v.IsAlive).ToList();
        if (npc is null || Scenes.Stopped(world, npc)) { Foil(world, ctx, scene, npc, Stopper(world, scene, npc), now); return; }
        var at = new CellCoord(scene.X, scene.Y);
        if (npc.ControllerId is not null || Scenes.Cells(at, PlayerGround.PoseOf(world, npc)) > LostCells)
        {
            Scenes.End(world, ctx, scene, "Quem assaltava largou tudo e foi embora", true, now, victims.FirstOrDefault());
            return;
        }
        if (scene.Kind == EmergencyScene.Holdup && (victims.Count == 0 || Scenes.Cells(at, PlayerGround.PoseOf(world, victims[0])) > LostCells))
        {
            Scenes.End(world, ctx, scene, victims.Count == 0 ? "Quem assaltava fugiu do lugar do assalto" : $"{victims[0].Name} escapou de um assalto", victims.Count > 0, now, npc, victims.FirstOrDefault());
            return;
        }
        if (now < scene.EndMs) { Scenes.Next(ctx, scene, Math.Min(scene.EndMs, now + Scenes.BeatMs)); return; }
        Take(world, ctx, rules, scene, npc, victims);

        void Take(WorldState world, TickContext ctx, EmergencyRules rules, EmergencyScene scene, Npc npc, List<Npc> victims)
        {
            long coin = 0;
            var victim = victims.FirstOrDefault();
            long owner = victim?.Id.Value ?? -1;
            string from = victim?.Name ?? "ninguém";
            if (scene.Kind == EmergencyScene.Robbery)
            {
                if (world.Workplaces.FirstOrDefault(w => w.Building?.Value == scene.Building) is { } shop)
                {
                    coin = (long)(shop.Treasury.Amount * rules.RobberyShare);
                    if (coin <= 0 || !shop.TryDebitTreasury(new Money(coin)).IsSuccess) coin = 0;
                    owner = shop.Owner?.Value ?? -1;
                    victim = shop.Owner is { } boss ? world.FindNpc(boss) : null;
                }
                from = "o caixa";
            }
            else if (victim is not null)
            {
                coin = Math.Max(1, victim.Wallet.Amount * 7 / 10);
                if (!victim.TryDebitWallet(new Money(coin)).IsSuccess) coin = 0;
                if (coin > 0) PsycheMechanic.Experience(world, victim, LifeEventKind.Robbed, npc.Id.Value, ctx.CurrentTick);
            }
            if (coin > 0) npc.CreditWallet(new Money(coin));
            Judge(world, ctx, scene, npc, victim, owner, coin, caught: false);
            // a rua sabe o que houve; quem foi e por quê, só quem viveu
            Scenes.End(world, ctx, scene with { Taken = coin }, scene.Kind == EmergencyScene.Robbery ? $"Um assaltante levou {coin} do caixa" : $"Um assaltante levou {coin} de {from}", false, now, [.. victims]);
            Scenes.Remember(world, ctx, npc, $"Tomei {coin} de {from}. O que me levou a isso: {scene.Cause}", victims);
        }
    }

    /// <summary>Quem o parou: quem o segura ou o leva, quem o derrubou, ou quem veio acudir.</summary>
    private static Npc? Stopper(WorldState world, EmergencyScene scene, Npc? npc)
    {
        long id = npc?.CarriedBy ?? (npc?.Combat is { HeldBy: > 0 } c && c.HeldBy != npc.Id.Value ? c.HeldBy : npc?.Combat?.Thrown?.By ?? scene.Helper);
        return id == npc?.Id.Value ? null : world.FindNpc(new NpcId(id));
    }

    /// <summary>O assalto acabou antes de levar: quem assaltava é pego no ato, e quem foi salvo sabe a quem deve.</summary>
    internal static void Foil(WorldState world, TickContext ctx, EmergencyScene scene, Npc? npc, Npc? hero, long now)
    {
        var victims = (scene.Held ?? []).Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().Where(v => v.IsAlive).ToList();
        if (npc is { IsAlive: true }) Judge(world, ctx, scene, npc, victims.FirstOrDefault(), victims.FirstOrDefault()?.Id.Value ?? -1, 0, caught: true);
        string what = scene.Kind == EmergencyScene.Robbery ? "o roubo ao caixa" : victims.Count > 0 ? $"o assalto a {victims[0].Name}" : "um assalto";
        if (hero is not null) foreach (var saved in victims) if (saved.Id != hero.Id) Scenes.Thank(world, ctx, saved, hero);
        Scenes.End(world, ctx, scene, hero is null ? $"Não deu certo {what}" : $"{Scenes.Called(world, hero)} impediu {what}", true, now, [npc, hero, .. victims]);
    }

    private static void Judge(WorldState world, TickContext ctx, EmergencyScene scene, Npc npc, Npc? victim, long owner, long coin, bool caught)
    {
        if (!world.CrimeOn || !world.CrimeRules!.Justice.Enabled) return;
        Justice.OnCrime(world, ctx, CrimeKind.Theft, npc, victim, owner, new CellCoord(scene.X, scene.Y), Math.Max(1, coin), "moeda", scene.Kind == EmergencyScene.Robbery ? "roubo a caixa" : "assalto", caught,
            ctx.OneShot($"emergency-law-{scene.Id}"));
    }
}
