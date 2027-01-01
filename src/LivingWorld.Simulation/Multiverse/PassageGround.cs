using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1166: o que uma passagem faz ao chão dos dois lados. A marca facilita a próxima travessia dali enquanto não some; o que estava caído em volta
/// vai junto e cai do outro lado, sem que uma unidade se perca ou se duplique nas contas de nenhum dos dois mundos.</summary>
internal static class PassageGround
{
    internal const string FadeEvent = "fade";

    /// <summary>Quanto a marca mais forte sob os pés de <paramref name="npc"/> tira da dificuldade.</summary>
    internal static int EaseAt(WorldState world, Npc npc)
    {
        if (world.Multiverse?.Marks is not { } marks) return 0;
        var here = PlayerGround.PoseOf(world, npc);
        long now = world.CurrentDate.TotalMilliseconds;
        int ease = 0;
        foreach (var mark in marks)
            if (mark.UntilMs > now && Within(world, mark.Cell, here, mark.RadiusM)) ease = Math.Max(ease, mark.Ease);
        return ease;
    }

    private static bool Within(WorldState world, CellCoord a, CellCoord b, double meters)
    {
        double dx = (a.X - b.X) * world.Players.CellM, dy = (a.Y - b.Y) * world.Players.CellM;
        return dx * dx + dy * dy <= meters * meters;
    }

    private static void Mark(WorldState world, TickContext ctx, PassageRules rules, CellCoord cell)
    {
        if (rules.Mark is not { } mark) return;
        long now = world.CurrentDate.TotalMilliseconds, until = now + mark.Days * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        world.TouchMultiverse().Marked(new GroundMark(cell, mark.RadiusM, mark.Ease, now, until));
        ctx.ScheduleEventAtMs(until, PassageSystem.SystemName, FadeEvent);
    }

    /// <summary>A passagem se fecha atrás de <paramref name="npc"/>: o que vai com ele. Só quem a abriu marca e arrasta.</summary>
    internal static CapsulePassage? Depart(WorldState world, TickContext ctx, Npc npc, CrossingRequest? request, ulong toSeed)
    {
        var portal = request?.Portal is { } number ? world.Multiverse!.PortalOf(number) : null;
        if (request?.Passage is not { } id || (portal?.Rules ?? Passages.RulesOf(world, id)) is not { } rules) return null;
        var cell = PlayerGround.PoseOf(world, npc);
        if (request.Npc != npc.Id) return new CapsulePassage(rules, cell);
        var end = portal is null ? null : Portals.Left(world, ctx, portal.Number, toSeed);
        Mark(world, ctx, rules, cell);
        return new CapsulePassage(rules, cell, request.Crooked, Leads: true, Drag(world, rules, cell), end);
    }

    /// <summary>Recolhe do chão, do mais perto para o mais longe, o que cabe; o recipiente fica (é peça da casa, não carga).</summary>
    private static List<DraggedThing>? Drag(WorldState world, PassageRules rules, CellCoord cell)
    {
        if (rules.Drag is not { } drag || !world.InventionOn || world.Invention!.Leavings is not { Count: > 0 } piles) return null;
        var taken = new List<DraggedThing>();
        int room = drag.MaxUnits;
        foreach (var pile in piles.Where(p => p.CarrierId < 0 && Within(world, new CellCoord(p.X, p.Y), cell, drag.RadiusM))
            .OrderBy(p => (long)(p.X - cell.X) * (p.X - cell.X) + (long)(p.Y - cell.Y) * (p.Y - cell.Y)).ThenBy(p => p.Id).ToArray())
        {
            foreach (var load in (world.Invention.LeftLoads ?? []).Where(l => l.LeavingId == pile.Id).ToArray())
            {
                int quantity = Math.Min(room, load.Quantity);
                if (quantity <= 0) break;
                world.Invention.Leave(pile.Id, load.ResourceId, -quantity);
                world.RecordResourceConsumed(new ResourceType(load.ResourceId), quantity);
                taken.Add(new DraggedThing(load.ResourceId, quantity, pile.HouseholdId, pile.HeirHouseholdId, pile.DeadId));
                room -= quantity;
            }
            Leavings.DropIfEmpty(world, pile.Id);
        }
        return taken.Count == 0 ? null : taken;
    }

    /// <summary>A travessia não chegou: o que ela tinha arrastado volta ao chão de onde saiu.</summary>
    internal static void PutBack(WorldState world, TickContext ctx, TravelerCapsule capsule)
    {
        foreach (var thing in capsule.Passage?.Dragged ?? []) Drop(world, ctx, capsule.Passage!.Cell, thing.Resource, thing);
    }

    private static void Drop(WorldState world, TickContext ctx, CellCoord cell, int resource, DraggedThing thing)
    {
        var ledger = world.Invention!;
        long id = ++ledger.LastLeavingId;
        ledger.PutLeaving(new Leaving(id, cell.X, cell.Y, thing.House, thing.Heir, thing.Dead, ctx.CurrentTick, 0));
        ledger.Leave(id, resource, thing.Quantity);
        world.RecordResourceProduced(new ResourceType(resource), thing.Quantity);
    }

    /// <summary>Quem chega por uma passagem surge onde ela estava, se os dois mundos têm o mesmo chão; o que foi levado à força, longe dali.</summary>
    internal static CellCoord SpotFor(WorldState world, TickContext ctx, Npc body, TravelerCapsule capsule, ArrivalSpot.StreetCrowd? crowd = null)
    {
        var usual = ArrivalSpot.For(world, body, crowd).Cell;
        if (capsule.Passage is not { } passage) return usual;
        var aim = TravelerBody.SameMap(world, capsule) ? passage.Cell : usual;
        if (passage.Crooked)
        {
            var rng = ctx.OneShot($"passage-crooked-{capsule.CrossingId}");
            int Off() => (8 + (int)(rng.NextDouble() * 8)) * (rng.NextDouble() < 0.5 ? -1 : 1);
            aim = new CellCoord(aim.X + Off(), aim.Y + Off());
        }
        return ArrivalSpot.Roomy(world, body, aim) ?? ArrivalSpot.Near(world, body, aim) ?? usual;
    }

    /// <summary>#1453: quem volta para casa pela passagem volta aonde estava; se na rua alguém parou ali enquanto isso, surge ao lado, com folga.</summary>
    internal static void MakeRoom(WorldState world, TickContext ctx, Npc body)
    {
        var at = PlayerGround.PoseOf(world, body);
        if (body.Interior is not null || PlayerGround.BuildingIdAt(world, at) is not null) return;
        if (ArrivalSpot.Roomy(world, body, at) is { } free && free != at) body.MoveTo(free, ctx.CurrentTick);
    }

    /// <summary>Do outro lado: a marca e o que veio junto. O que aqui não existe ficou para trás (<paramref name="lost"/>).</summary>
    internal static void Arrive(WorldState world, TickContext ctx, Npc body, TravelerCapsule capsule, List<LeftBehind> lost)
    {
        if (capsule.Passage is not { } passage) return;
        var cell = PlayerGround.PoseOf(world, body);
        if (passage.Leads) Mark(world, ctx, passage.Rules, cell);
        var words = TravelerBody.SameWords(world, capsule) ? null : WordTranslation.Between(capsule, world.Multiverse!.Rules.Words);
        foreach (var thing in passage.Dragged ?? [])
        {
            int? here = !world.InventionOn ? null : TravelerBody.SameWords(world, capsule) ? thing.Resource
                : words is null ? null : TravelerBody.ResourceHere(words, world, thing.Resource, thing.Quantity, lost);
            if (here is { } resource) Drop(world, ctx, cell, resource, thing with { House = -1, Heir = -1, Dead = -1 });
            else if (words is null || !world.InventionOn) lost.Add(new LeftBehind(LeftBehind.Resource, thing.Resource, words?.NameOfResource(thing.Resource), thing.Quantity));
        }
    }
}
