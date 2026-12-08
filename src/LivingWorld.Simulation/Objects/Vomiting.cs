using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#322: vomitar com a náusea forte, em dado (<c>Symptoms.vomit</c>). Como o desmaio (<see cref="Fainting"/>), quem passa da linha sorteia uma vez por hora pelo RNG do mundo e,
/// sorteado, num instante da hora (evento agendado, que recheca) o corpo larga o que fazia — e acorda, se dormia. Em casa corre à peça que tem o uso do dado (o vaso), que tira água e higiene do
/// corpo pelo catálogo. Longe do vaso vomita onde está (<c>outMin</c>, com o mesmo efeito do uso) e reage: do turno fora do mapa volta mais cedo (paga só as horas feitas), da visita volta para
/// casa (quem recebe acode), na rua para e depois decide de novo (doente, a decisão o leva a deitar em casa). Vomitar alivia a náusea por um tempo (<c>relief</c>). É involuntário: vale para o
/// corpo do jogador e o do NPC.</summary>
public static class Vomiting
{
    private static bool CanGo(WorldState world, Npc npc) =>
        npc.IsAlive && !Fainting.Holds(npc) && !(npc.BodyTask is { Action: ObjectUsage.Action } t && t.Use == RulesOf(world)?.Use);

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

    /// <summary>O evento sorteado: a náusea ainda passa da linha? Em casa, vai ao vaso; longe dele, vomita onde está e reage.</summary>
    public static void At(WorldState world, TickContext ctx, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (BodySymptoms.RulesOf(world) is not { Vomit: { } vomit } rules || !CanGo(world, npc) || BodySymptoms.Intensity(world, rules, npc, vomit.From, now) <= vomit.Above) return;
        if (Toilet(world, ctx, npc, vomit, now)) return;
        Away(world, ctx, npc, vomit, now);
    }

    /// <summary>Em casa, com o vaso livre: larga tudo e vai a ele.</summary>
    private static bool Toilet(WorldState world, TickContext ctx, Npc npc, VomitRules vomit, long now)
    {
        if (CareerWork.IsAway(world, npc) || Visits.Holds(world, npc)) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || PlayerGround.InsideBuilding(world, npc) != home.Id.Value || world.ObjectCatalog is not { } catalog) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id)?.Uses?.Any(u => u.Id == vomit.Use) != true || ObjectUsage.OccupiedBy(world, home.Id.Value, i, npc) is not null) continue;
            Fainting.Drop(world, ctx, npc, now);
            npc.Step(now, 0, now); // acorda e fica livre já (quem dormia tinha o passo marcado para o fim do sono)
            if (!ObjectUsage.Begin(world, ctx, npc, home.Id.Value, i, vomit.Use).IsSuccess) return false;
            Relieve(world, npc, vomit, now);
            Tell(world, npc, vomit, "vomited", now);
            return true;
        }

        return false;
    }

    /// <summary>Longe do vaso: o corpo tira a água e a higiene do uso do dado, a náusea alivia e a reação é a do lugar.</summary>
    private static void Away(WorldState world, TickContext ctx, Npc npc, VomitRules vomit, long now)
    {
        if (vomit.OutMin <= 0) return; // sem outMin no dado, só se vomita no vaso (como antes)
        if (world.ObjectCatalog?.Objects.SelectMany(o => o.Uses ?? []).FirstOrDefault(u => u.Id == vomit.Use) is { } use)
            foreach (var effect in use.Effects) HomeLife.Add(world, npc, effect.Need, effect.PerHour * use.DurationMin / 60.0, now);
        Relieve(world, npc, vomit, now);
        if (CareerWork.LeaveSick(world, ctx, npc, now)) { Tell(world, npc, vomit, "work", now); return; } // no turno fora do mapa: volta mais cedo
        if (CareerWork.IsAway(world, npc)) { Tell(world, npc, vomit, "street", now); return; } // na loja, no posto: a ida já volta
        if (Visits.Holds(world, npc)) // na casa do vizinho (ou a caminho dela): quem está ali acode e a visita volta para casa
        {
            if (PlayerGround.InsideBuilding(world, npc) is { } building)
                foreach (var other in world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).ToList())
                    if (other.Id != npc.Id && CallingHelp.CanHelp(world, other) && !Visits.Holds(world, other) && PlayerGround.InsideBuilding(world, other) == building) { CallingHelp.Come(world, ctx, other, npc, now, now + vomit.OutMin * 60_000L); break; }
            Visits.GoHomeNow(world, ctx, npc);
            Tell(world, npc, vomit, "visit", now);
            return;
        }

        long until = now + vomit.OutMin * 60_000L; // na rua, no posto do bairro: para onde está; depois decide de novo (doente, a decisão o leva a deitar em casa)
        Fainting.Drop(world, ctx, npc, now);
        npc.SetBodyTask(new BodyTask(Fainting.RetchAction, now, until));
        npc.Step(until, 0, now);
        ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{now}|fh");
        Tell(world, npc, vomit, "street", now);
    }

    /// <summary>Vomitar alivia a náusea por um tempo (o episódio <c>relief</c> do dado, pico negativo).</summary>
    private static void Relieve(WorldState world, Npc npc, VomitRules vomit, long now)
    {
        if (vomit.Relief is { } relief) BodySymptoms.Start(world, npc, relief, now);
    }

    private static void Tell(WorldState world, Npc npc, VomitRules vomit, string key, long now)
    {
        if (vomit.Texts?.GetValueOrDefault(key) is not { } text || CareerWork.CatalogOf(world) is not { } careers) return;
        world.CareersLedger().Notify(now, npc.Id.Value, npc.Household?.Value ?? 0, key == "vomited" ? "vomited" : "vomited-" + key, text.Replace("{who}", npc.Name), 0, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
