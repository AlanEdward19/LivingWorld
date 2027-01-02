using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o repórter vai ao lugar. Sai da redação no meio do turno, anda até lá, ouve quem viu e volta; na rua ele está trabalhando.</summary>
internal static class PressTrips
{
    internal const string Action = "press";

    private const long StayMs = 40 * 60_000L;

    internal static bool OnCall(Npc npc) => npc.BodyTask is { Action: Action };

    internal static void Plan(WorldState world, TickContext ctx, PressOutlet outlet, PressLead lead, Npc reporter, long day, int order)
    {
        long dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        ctx.ScheduleEventAtMs(day * dayMs + dayMs / 24 * 10 + order * 35 * 60_000L, PressSystem.SystemName, $"{PressSystem.Trip}|{outlet.Id}|{lead.Id}|{reporter.Id.Value}");
        PressSystem.Tell(world, ctx, reporter, $"Pauta do dia: {PressWords.Default.Topics[lead.Topic].Title.Pt.Replace("{quem}", "alguém", StringComparison.Ordinal).Replace("{cidade}", "a cidade", StringComparison.Ordinal)
            .Replace("{coisa}", "alguém", StringComparison.Ordinal).Replace("{vitima}", "uma pessoa", StringComparison.Ordinal)}. Vá ao lugar e ouça quem viu.");
    }

    internal static void Step(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressLead lead, Npc npc, string step, long now)
    {
        var to = new CellCoord(lead.X, lead.Y);
        switch (step)
        {
            case PressSystem.Trip:
                if (!world.Map.TryGetCell(to, out _)) return; // #1504: o avião caiu fora do mapa: a matéria sai por telefone
                if (npc.ControllerId is not null || !OnShift(world, outlet, npc) || !Scenes.Free(world, npc) || Scenes.Cells(PlayerGround.PoseOf(world, npc), to) > rules.WalkCells) return;
                long arrives = Scenes.Send(world, ctx, npc, "report", lead.Id, Beside(world, lead), now, action: Action);
                ctx.ScheduleEventAtMs(arrives, PressSystem.SystemName, $"{PressSystem.There}|{outlet.Id}|{lead.Id}|{npc.Id.Value}");
                break;
            case PressSystem.There when OnCall(npc):
                Scenes.Stand(world, ctx, npc, Beside(world, lead));
                Cover(world, ctx, rules, outlet, lead, npc);
                ctx.ScheduleEventAtMs(now + StayMs, PressSystem.SystemName, $"{PressSystem.Back}|{outlet.Id}|{lead.Id}|{npc.Id.Value}");
                break;
            case PressSystem.Back:
                Release(world, npc);
                break;
        }
    }

    /// <summary>Está no lugar: ouve mais gente, e melhor do que por telefone.</summary>
    internal static void Cover(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressLead lead, Npc npc)
    {
        if (lead.Known.Find(k => k.Outlet == outlet.Id) is not { There: false } known) return;
        known.Reporter = npc.Id.Value;
        bool printed = known.Stage == PressKnown.Printed;
        PressTalk.Interview(world, ctx, rules, outlet, lead, known, npc, there: true);
        // o que já saiu só volta à página se ele trouxe mais do que se sabia
        if (printed) known.Stage = world.Press!.DeskOf(outlet.Id)?.StoryOf(lead.Actor) is { } story && known.Level > story.LastLevel ? PressKnown.Reported : PressKnown.Printed;
    }

    internal static void Release(WorldState world, Npc npc)
    {
        if (OnCall(npc)) FireCrew.Free(world, npc);
    }

    /// <summary>No turno (o cargo com horário) ou, no jornal feito por um morador, a qualquer hora do dia.</summary>
    private static bool OnShift(WorldState world, PressOutlet outlet, Npc npc) => outlet.Voice || world.Careers?.JobOf(npc.Id.Value) is { ArriveMs: > 0 };

    /// <summary>Ao lado de onde aconteceu, fora de prédio.</summary>
    private static CellCoord Beside(WorldState world, PressLead lead)
    {
        var at = new CellCoord(lead.X, lead.Y);
        return Cities.BuildingGroundIndex.Covering(world, at) is { } building && PlayerGround.DoorOf(building) is { } door ? door.Doorstep : at;
    }
}
