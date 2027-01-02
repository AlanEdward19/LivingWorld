using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: um pedido de socorro que esta pessoa percebe agora: o que é, a que distância (m), para que lado (graus, 0 = norte, no sentido do relógio), a que altura e quando acaba.</summary>
public sealed record EmergencyAlert(long Id, string Kind, string Text, double Meters, double FromDeg, double HeightM, long EndMs, double X, double Y);

/// <summary>#1369: o que quem joga percebe e pode fazer numa emergência. Os golpes, os poderes e o colo de sempre também valem: a cena só confere se quem ameaça ainda está de pé.</summary>
public static class EmergencyOffers
{
    public const string Kind = "emergency";
    private const double EarM = 60, SkyM = 900, FaceCells = 12;

    /// <summary>O que esta pessoa ouve ou vê de onde está. Quem tem o ouvido aguçado por um poder ouve de muito mais longe, tantas vezes quanto o dado diz.</summary>
    public static IReadOnlyList<EmergencyAlert>? Alerts(WorldState world, Npc npc)
    {
        if (world.Emergencies is not { Scenes.Count: > 0 } ledger) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var (x, y) = PlayerCombat.Where(world, npc);
        double ear = EarM * Math.Max(1, world.Extraordinary.Enabled ? AttributeMechanic.PerceptionRadius(world, npc) : 1);
        List<EmergencyAlert>? heard = null;
        foreach (var scene in ledger.Scenes)
        {
            if (scene.Stage != EmergencyScene.On || scene.Kind == EmergencyScene.Flight || scene.Who == npc.Id.Value) continue;
            var (sx, sy, h) = scene.At(now);
            double dx = sx - x, dy = sy - y, meters = Math.Sqrt(dx * dx + dy * dy) * WorldScale.CellMeters;
            if (meters > (scene.Aircraft ? Math.Max(SkyM, ear) : ear)) continue;
            (heard ??= []).Add(new EmergencyAlert(scene.Id, scene.Kind, Text(world, scene), Math.Round(meters), Math.Round(CosmosMath.Atan2Turns(dx, -dy) * 360) % 360, Math.Round(h), scene.EndMs, sx, sy));
        }
        return heard?.OrderBy(a => a.Meters).ThenBy(a => a.Id).ToList();
    }

    /// <summary>Como acabou a última cena perto desta pessoa, por alguns minutos: a frase que ela ouve na rua.</summary>
    public static EmergencyEnd? NewsOf(WorldState world, Npc npc)
    {
        if (world.Emergencies is not { Ends: [.., var last] } || world.CurrentDate.TotalMilliseconds - last.AtMs > 180_000) return null;
        var (x, y) = PlayerCombat.Where(world, npc);
        double dx = last.X - x, dy = last.Y - y;
        return Math.Sqrt(dx * dx + dy * dy) * WorldScale.CellMeters <= SkyM ? last : null;
    }

    private static string Name(WorldState world, long id) => world.FindNpc(new NpcId(id))?.Name ?? "alguém";

    private static string Text(WorldState world, EmergencyScene scene) => scene.Kind switch
    {
        EmergencyScene.Holdup => $"Assalto: {Name(world, scene.Held is [var first, ..] ? first : -1)} está sob ameaça",
        EmergencyScene.Robbery => $"Roubo a caixa, com {scene.Held?.Count ?? 0} dentro",
        EmergencyScene.Ledge => $"{Name(world, scene.Who)} está no alto de um prédio e precisa de alguém",
        EmergencyScene.Fall => $"{Name(world, scene.Who)} está caindo",
        _ => scene.Helper >= 0 ? "Pouse o avião num lugar aberto" : $"{world.EmergencyRules?.Flights?.FirstOrDefault(f => f.Id == scene.Line)?.Name ?? "Um avião"} está caindo",
    };

    /// <summary>A cena em que esta pessoa está no alto de um prédio, ou nulo.</summary>
    public static EmergencyScene? LedgeOf(WorldState world, NpcId id)
    {
        if (world.Emergencies is not { Scenes.Count: > 0 } ledger) return null;
        foreach (var scene in ledger.Scenes) if (scene.Who == id.Value && scene is { Kind: EmergencyScene.Ledge, Stage: EmergencyScene.On }) return scene;
        return null;
    }

    /// <summary>O que se vê no corpo de quem está numa cena (a caminho dela, nada).</summary>
    public static Objects.BodyView? BodyOf(WorldState world, Npc npc)
    {
        if (npc.BodyTask is not { Action: Scenes.Action } task || npc.CurrentAction == Domain.Behavior.ActionType.Travel || world.Emergencies?.Find(task.Units) is not { Stage: EmergencyScene.On } scene) return null;
        return (scene.Kind, task.Use) switch
        {
            (EmergencyScene.Ledge, Scenes.Author) => new Objects.BodyView("ledge", "Precisa de alguém", "ledge", null),
            (EmergencyScene.Ledge, _) => new Objects.BodyView("talking", "Vim te ouvir", "watch", scene.Who),
            (_, Scenes.Author) => new Objects.BodyView("threatening", "É um assalto!", "threaten", scene.Held is [var first, ..] ? first : null),
            (_, Scenes.Held) => new Objects.BodyView("surrendered", "Socorro!", "handsup", scene.Who),
            _ => null,
        };
    }

    internal static void Offers(WorldState world, Npc npc, List<InteractionOffer> offers)
    {
        if (world.Emergencies is not { Scenes.Count: > 0 } ledger) return;
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var scene in ledger.Scenes)
        {
            if (scene.Stage != EmergencyScene.On || scene.Who == npc.Id.Value) continue;
            var uses = Uses(world, npc, scene, now).ToList();
            if (uses.Count > 0) offers.Add(new InteractionOffer(Kind, scene.Id, Text(world, scene), [.. uses.Select(u => u.Id)], scene.X, scene.Y, []) { Uses = uses });
        }
    }

    private static IEnumerable<OfferUse> Uses(WorldState world, Npc npc, EmergencyScene scene, long now)
    {
        switch (scene.Kind)
        {
            case EmergencyScene.Ledge:
                return Ledges.Uses(world, npc, scene, now);
            case EmergencyScene.Fall when world.FindNpc(new NpcId(scene.Who)) is { } falling && Ledges.Catches(world, npc, scene, falling):
                return [new OfferUse("catch", $"Segurar {falling.Name} no ar", 0, null, false)];
            case EmergencyScene.Plane when scene.Helper < 0 && world.EmergencyRules!.Flights!.FirstOrDefault(f => f.Id == scene.Line) is { } line && Flights.Holds(world, npc, scene, line, now):
                return [new OfferUse("hold", "Segurar o avião", 0, null, false)];
            case EmergencyScene.Holdup or EmergencyScene.Robbery when Scenes.Cells(PlayerGround.PoseOf(world, npc), new CellCoord(scene.X, scene.Y)) <= FaceCells && scene.TalkedMs == 0:
                bool mine = scene.Held?.Contains(npc.Id.Value) == true;
                return mine && scene.Kind == EmergencyScene.Holdup ? [new OfferUse("face", "Encarar quem assalta", 0, null, false), new OfferUse("give", "Entregar o dinheiro", 0, null, false)]
                    : [new OfferUse("face", "Mandar largar a arma", 0, null, false)];
            default:
                return [];
        }
    }

    internal static Result<string> Apply(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (world.Emergencies?.Find(id) is not { } scene || Uses(world, npc, scene, now).All(u => u.Id != verb)) return Result<string>.Fail($"{PlayerCommands.Conflict} interact: já não dá");
        switch (verb)
        {
            case "talk":
                return Result<string>.Ok(Ledges.Talk(world, ctx, scene, npc, now));
            case "hand":
                Ledges.Down(world, ctx, scene, npc, now);
                return Result<string>.Ok("Vocês desceram juntos");
            case "catch":
                Ledges.Catch(world, ctx, scene, npc, now);
                return Result<string>.Ok("Você segurou a queda");
            case "hold":
                Flights.Hold(world, ctx, scene, npc, now);
                return Result<string>.Ok("O avião está nas suas mãos: pouse num lugar aberto");
            case "give":
                world.SetEmergencies(world.Emergencies.Put(scene with { EndMs = now }));
                Holdups.Step(world, ctx, world.EmergencyRules!, scene with { EndMs = now }, now);
                return Result<string>.Ok("Você entregou o dinheiro");
            default:
                var robber = world.FindNpc(new NpcId(scene.Who))!;
                if (ctx.OneShot($"emergency-face-{scene.Id}-{npc.Id.Value}").NextDouble() < Helpers.Nerve(world, npc, robber))
                {
                    Holdups.Foil(world, ctx, scene, robber, npc, now);
                    return Result<string>.Ok($"{robber.Name} largou a arma");
                }
                world.SetEmergencies(world.Emergencies.Put(scene with { TalkedMs = now })); // só se tenta uma vez: agora é com o corpo
                Crime.Violence.Fight(world, ctx, robber, npc, "assalto", ctx.OneShot($"emergency-fight-{scene.Id}"), held: LivingWorld.Simulation.Crime.Violence.Held(world, robber, npc));
                return Result<string>.Ok($"{robber.Name} não largou e veio para cima de você");
        }
    }
}
