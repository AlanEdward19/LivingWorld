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

    /// <summary>Chegou: se o relógio daqui está a um dia ou mais do que ele deixou, já não sabe que dia é.</summary>
    internal static void Lose(WorldState world, TickContext ctx, Npc npc, long leftAtMs)
    {
        long now = world.CurrentDate.TotalMilliseconds, day = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        if (Math.Abs(now - leftAtMs) < day) return;
        world.TouchMultiverse().LostTrack(npc.Id);
        ctx.ScheduleEventAtMs(now + day, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{OverheardEvent}|{npc.Id.Value}"));
    }

    /// <summary>Dois conversaram: quem sabe que dia é conta ao outro. Dois perdidos não se ajudam.</summary>
    internal static void Talked(WorldState world, TickContext ctx, Npc one, Npc other)
    {
        if (world.Multiverse?.Undated is null || Is(world, one.Id) == Is(world, other.Id)) return;
        var (lost, knows) = Is(world, one.Id) ? (one, other) : (other, one);
        Learn(world, ctx, lost, $"conversando com {knows.Name}", [knows.Id]);
    }

    internal static void Learn(WorldState world, TickContext ctx, Npc npc, string how, IReadOnlyList<NpcId>? from = null)
    {
        if (!Is(world, npc.Id)) return;
        world.TouchMultiverse().FoundDate(npc.Id);
        var date = world.CurrentDate;
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, string.Create(CultureInfo.InvariantCulture,
            $"{npc.Name} descobriu, {how}, que era o dia {date.Day} do mês {date.Month} do ano {date.Year}"), 60, ctx.CurrentTick, from ?? [],
            PlayerGround.PoseOf(world, npc), LlmRules.Default.CanonicalMemoryImportanceThreshold);
    }
}
