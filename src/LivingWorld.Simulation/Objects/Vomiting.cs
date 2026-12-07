using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#322: vomitar com a náusea forte, em dado (<c>Symptoms.vomit</c>). Como o desmaio (<see cref="Fainting"/>), quem passa da linha sorteia uma vez por hora pelo RNG do mundo e,
/// sorteado, num instante da hora (evento agendado, que recheca) o corpo em casa larga o que fazia — e acorda, se dormia — e corre à peça que tem o uso do dado (o vaso), que tira água, comida
/// e higiene do corpo pelo catálogo. É involuntário: vale para o corpo do jogador e o do NPC. Longe de casa (na rua, no trabalho fora) nada acontece: ainda não há banheiro fora.</summary>
public static class Vomiting
{
    private static bool CanGo(WorldState world, Npc npc) =>
        npc.IsAlive && !Fainting.Holds(npc) && !CareerWork.IsAway(world, npc) && !Visits.Holds(world, npc) && !(npc.BodyTask is { Action: ObjectUsage.Action } t && t.Use == RulesOf(world)?.Use);

    private static VomitRules? RulesOf(WorldState world) => BodySymptoms.RulesOf(world)?.Vomit;

    /// <summary>De hora em hora: quem tem a náusea acima da linha sorteia e, sorteado, vomita num instante desta hora.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, Npc npc, SymptomRules rules, long ms)
    {
        if (rules.Vomit is not { } vomit || !CanGo(world, npc)) return;
        double level = BodySymptoms.Intensity(world, rules, npc, vomit.From, ms);
        if (level <= vomit.Above) return;
        var rng = ctx.OneShot($"vomit-{npc.Id.Value}-{ms / WorldMillis.PerHour}");
        if (rng.NextDouble() >= vomit.PerHour * (level - vomit.Above) / (100 - vomit.Above)) return;
        long at = ms + 1 + (long)(rng.NextDouble() * (WorldMillis.PerHour - 1));
        ctx.ScheduleEventAtMs(at, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{at}|vo");
    }

    /// <summary>O evento sorteado: a náusea ainda passa da linha e o corpo está em casa? Larga tudo e vai ao vaso.</summary>
    public static void At(WorldState world, TickContext ctx, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (BodySymptoms.RulesOf(world) is not { Vomit: { } vomit } rules || !CanGo(world, npc) || BodySymptoms.Intensity(world, rules, npc, vomit.From, now) <= vomit.Above) return;
        if (HomeLife.HomeOf(world, npc) is not { } home || PlayerGround.InsideBuilding(world, npc) != home.Id.Value || world.ObjectCatalog is not { } catalog) return;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id)?.Uses?.Any(u => u.Id == vomit.Use) != true || ObjectUsage.OccupiedBy(world, home.Id.Value, i, npc) is not null) continue;
            Fainting.Drop(world, ctx, npc, now);
            npc.Step(now, 0, now); // acorda e fica livre já (quem dormia tinha o passo marcado para o fim do sono)
            if (!ObjectUsage.Begin(world, ctx, npc, home.Id.Value, i, vomit.Use).IsSuccess) return;
            if (vomit.Texts?.GetValueOrDefault("vomited") is { } text && CareerWork.CatalogOf(world) is { } careers)
            {
                world.CareersLedger().Notify(now, npc.Id.Value, npc.Household?.Value ?? 0, "vomited", text.Replace("{who}", npc.Name), 0, null, careers.Rules.NoticeKeep);
                world.CareersChanged();
            }

            return;
        }
    }
}
