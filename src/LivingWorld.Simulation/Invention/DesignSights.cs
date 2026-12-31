using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>A peça vista e lembrada (#176, com <see cref="Domain.Invention.CargoRules"/>): quem chega ao mercado vê as expostas, quem chega à
/// beira d'água vê quem pesca. A lembrança aponta para o design (<c>Other</c> = −id: nunca o id de uma pessoa); quando o problema aperta,
/// é dela que vem a cópia, e quando o design se perde ela conta como relato.</summary>
internal static class DesignSights
{
    /// <summary>A chegada a uma célula: o que se vê dali. Evento, não varredura.</summary>
    internal static void OnArrived(WorldState world, Npc npc, CellCoord at)
    {
        var ledger = world.Invention!;
        if (ledger.Items.Count == 0) return;
        var items = ledger.Items;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not { MarketId: { } market } item || item.City != npc.City || item.HouseholdId == npc.Household?.Value) continue;
            if (world.FindWorkplace(new WorkplaceId(market))?.Location == at) Saw(world, npc, item.DesignId);
        }
        if (ledger.Fishers is not { Count: > 0 } fishers) return;
        int reach = world.InventionRules!.Cargo!.ShoreSightCells;
        for (int i = 0; i < fishers.Count; i++)
        {
            if (Math.Abs(fishers[i].X - at.X) > reach || Math.Abs(fishers[i].Y - at.Y) > reach || world.FindNpc(new NpcId(fishers[i].NpcId)) is not { IsAlive: true } other
                || other.Household == npc.Household || other.City != npc.City || !FishingOuting.AtShore(world, other)) continue;
            if (Gear.CraftOf(world, other, fishers[i].HouseholdId) is { DesignId: > 0 } craft) Saw(world, npc, craft.DesignId);
        }
    }

    /// <summary>Alguém viu o design em uso ou exposto: lembra dele e, se já tem o problema que ele resolve, guarda-o para copiar.</summary>
    internal static void Saw(WorldState world, Npc npc, int designId)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        if (designId <= 0 || npc.AgeYears(world.CurrentDate) < rules.MinInventorAgeYears) return;
        int salience = rules.Cargo!.SightSalience;
        if (salience <= 0) return; // a vista não marca ninguém: nem lembrança, nem design guardado para copiar
        long now = world.CurrentDate.TotalHours;
        // vista de novo há pouco: a lembrança ainda está fresca, nada a gravar
        if (PsycheMechanic.Strongest(world, npc, LifeEventKind.SawDesign, now, -designId) < salience / 2.0)
        {
            PsycheMechanic.Remember(world, npc, LifeEventKind.SawDesign, -designId, now, salience);
            world.InventionTally.SightsRemembered++;
        }
        if (ledger.FunctionOf(designId) is 0 or AirInvention.Function) // #178: o que voa também resolve a travessia
        {
            if (ledger.MindIndex(npc.Id.Value) is >= 0 and var m && ledger.Minds[m].SeenDesignId == 0) ledger.PutMind(ledger.Minds[m] with { SeenDesignId = designId });
            else return;
        }
        else if (ledger.CarryMindIndex(npc.Id.Value) is >= 0 and var c && ledger.CarryMinds[c].SeenDesignId == 0)
            ledger.PutCarryMind(ledger.CarryMinds[c] with { SeenDesignId = designId });
        else return;
        world.InventionTally.Sightings++;
    }

    /// <summary>O design que a pessoa tem na cabeça para copiar: o que guardou ao ver ou, sem ele, o que mais lembra entre os que servem para
    /// atravessar (<paramref name="carry"/> falso) ou para levar; nulo se nenhum ou se já se perdeu.</summary>
    internal static Domain.Invention.Design? InMind(WorldState world, Npc npc, int seenDesignId, bool carry)
    {
        var ledger = world.Invention!;
        if (seenDesignId > 0 && ledger.FindDesign(seenDesignId) is { } seen) return seen;
        if (world.InventionRules!.Cargo is null || npc.Psyche is not { Memories.Count: > 0 } psyche) return null;
        var rules = world.NeedsRules.Psyche;
        long now = world.CurrentDate.TotalHours;
        Domain.Invention.Design? best = null;
        double top = rules.ForgetBelow;
        for (int i = 0; i < psyche.Memories.Count; i++)
        {
            var memory = psyche.Memories[i];
            if (memory.Kind != LifeEventKind.SawDesign || ledger.FindDesign((int)-memory.Other) is not { } design || CarryInvention.IsCarryFamily(ledger.FunctionOf(design.Id)) != carry) continue;
            double strength = PsycheMechanic.StrengthOf(rules, memory, now, world.Calendar.HoursPerDay);
            if (strength > top) (top, best) = (strength, design);
        }
        return best;
    }

    /// <summary>Quantas pessoas vivas ainda lembram do design.</summary>
    internal static int Rememberers(WorldState world, int designId)
    {
        if (world.InventionRules?.Cargo is null) return 0;
        int count = 0;
        long now = world.CurrentDate.TotalHours;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive && PsycheMechanic.Strongest(world, npc, LifeEventKind.SawDesign, now, -designId) >= world.NeedsRules.Psyche.ForgetBelow) count++;
        return count;
    }
}
