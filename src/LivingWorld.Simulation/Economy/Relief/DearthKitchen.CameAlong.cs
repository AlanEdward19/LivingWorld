using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Relief;

internal static partial class DearthKitchen
{
    /// <summary>#1358: a criança (ou o doente) que veio junto e não pode ir sozinha come da panela antes de quem a trouxe. Sem isto ela não contava como quem espera em
    /// casa nem como quem está na fila: passava semanas sem comer ao lado de quem comia. Só com o cuidado do dia a dia ligado.</summary>
    private static bool ServesWhoCameAlong(WorldState world, Npc npc, Household? home, DearthLedger book, int at, Workplace kitchen, long now)
    {
        if (world.NeedsRules.SelfCare is null || home is null) return false;
        bool served = false;
        foreach (var id in home.Members)
        {
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true } m || m.CurrentLocation != npc.CurrentLocation || CanGo(world, m)
                || 100 - m.HungerAt(now) < Waiting(world) || !Called(world, m) || !Dish(world, book, at, kitchen)) continue;
            Feed(world, m, now);
            book.Ate(m.Id.Value, now);
            (world.DearthMeals ??= new()).Served++;
            served = true;
        }

        return served;
    }
}
