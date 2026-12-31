using System.Globalization;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1167: quem cai de uma passagem em outro tempo não sabe que dia é. Descobre no mundo: conversando com quem é dali, lendo o jornal ou, sem
/// nada disso, vivendo um dia inteiro no lugar. Ao descobrir, guarda a lembrança; a tela de quem joga só diz a data depois disso.</summary>
public static class LostInTime
{
    internal const string OverheardEvent = "date";

    public static bool Is(WorldState world, NpcId npc) => world.Multiverse?.Undated is { } undated && undated.Contains(npc);

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    /// <summary>Chegou: já não sabe que dia é se passou por onde o relógio salta um dia ou mais, ou se já não sabia quando saiu de lá.</summary>
    internal static void Lose(WorldState world, TickContext ctx, Npc npc, TravelerCapsule capsule)
    {
        if (capsule.Undated != true && (capsule.Passage is null || Math.Abs(world.CurrentDate.TotalMilliseconds - capsule.LeftAtMs) < DayMs(world))) return;
        world.TouchMultiverse().LostTrack(npc.Id);
        LiveADay(world, ctx, npc);
    }

    /// <summary>Quem não sabe que dia é, chegando ou voltando ao mundo depois de estar fora dele: um dia inteiro aqui basta.</summary>
    internal static void LiveADay(WorldState world, TickContext ctx, Npc npc)
    {
        if (Is(world, npc.Id)) ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + DayMs(world), PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{OverheardEvent}|{npc.Id.Value}"));
    }

    /// <summary>O dia inteiro passou. Quem está fora do mundo agora não o viveu: conta de novo quando voltar.</summary>
    internal static void Lived(WorldState world, NpcId id)
    {
        var npc = world.FindNpc(id);
        if (npc is { IsAlive: true }) Learn(world, npc, "vivendo no lugar");
        else if (npc is not { IsAway: true, DeathDate: null }) Forget(world, id);
    }

    /// <summary>Morreu, ou foi para outro universo: aqui já não há quem descubra.</summary>
    internal static void Forget(WorldState world, NpcId id)
    {
        if (Is(world, id)) world.TouchMultiverse().FoundDate(id);
    }

    /// <summary>Dois conversaram: quem sabe que dia é conta ao outro. Dois perdidos não se ajudam.</summary>
    internal static void Talked(WorldState world, Npc one, Npc other)
    {
        Signatures.Talked(world, one, other); // #1172
        if (world.Multiverse?.Meetings is not null) SelfMeetings.Talked(world, new TickContext(world, world.Rng, world.Scheduler), one, other); // #1453
        if (world.Multiverse?.Undated is null || Is(world, one.Id) == Is(world, other.Id)) return;
        var (lost, knows) = Is(world, one.Id) ? (one, other) : (other, one);
        Learn(world, lost, $"conversando com {knows.Name}", [knows.Id]);
    }

    internal static void Learn(WorldState world, Npc npc, string how, IReadOnlyList<NpcId>? from = null)
    {
        if (!Is(world, npc.Id)) return;
        world.TouchMultiverse().FoundDate(npc.Id);
        var date = world.CurrentDate;
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, string.Create(CultureInfo.InvariantCulture,
            $"{npc.Name} descobriu, {how}, que era o dia {date.Day} do mês {date.Month} do ano {date.Year}"), 60, date.TotalHours, from ?? [],
            PlayerGround.PoseOf(world, npc), LlmRules.Default.CanonicalMemoryImportanceThreshold);
    }
}
