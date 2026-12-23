using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>O que se perde por falta de tampa (#176, só com <see cref="Domain.Invention.CargoRules"/>): o líquido que derrama no caminho
/// (cresce com a distância, com o relevo, que já está no custo da rota, e com a parte dela sem calçamento) e o que estraga na despensa
/// fora do recipiente fechado. Nos dois casos o tempo perdido vira o problema de quem inventa.</summary>
internal static class Spill
{
    /// <summary>Parte (0..1) do líquido de um recipiente aberto que se perde nesta rota.</summary>
    internal static double OpenLoss(WorldState world, CellCoord from, CellCoord to)
    {
        var cargo = world.InventionRules!.Cargo!;
        if (from == to || cargo.OpenSpillPmPerKm == 0) return 0;
        double hours = Math.Max(0, world.StreetsOn ? StreetRoutes.Get(world, from, to).Cost : MovementCost.Between(world.Map, from, to));
        double km = hours * WorldScale.ReferenceWalkMps * 3.6; // quilômetros de chão leve que cansam o mesmo
        int soft = world.StreetsOn ? StreetRoutes.SoftPm(world, from, to) : 1000;
        double shake = 1 + (cargo.SoftGroundSpillPm - 1000) / 1000.0 * soft / 1000.0;
        return 1 - DeterministicMath.Exp(-cargo.OpenSpillPmPerKm / 1000.0 * km * shake);
    }

    /// <summary>A chegada: o que escorre e ia aberto perdeu parte no caminho; o que ia no recipiente fechado, quase nada.</summary>
    internal static void OnArrived(WorldState world, TickContext ctx, Npc npc, CellCoord from, CellCoord to)
    {
        var ledger = world.Invention!;
        if (ledger.Carried.Count == 0 || from == to) return;
        var rules = world.InventionRules!;
        long id = npc.Id.Value;
        double loss = -1;
        long closedMl = -1;
        for (int k = 0; k < rules.LiquidResourceIds.Count; k++)
        {
            int resource = rules.LiquidResourceIds[k];
            int units = ledger.CarriedQuantity(id, resource);
            if (units <= 0) continue;
            if (loss < 0) { loss = OpenLoss(world, from, to); closedMl = HeldClosedMl(world, npc); }
            if (loss <= 0) return;
            long closed = Math.Min(units, closedMl / rules.UnitMlOf(resource));
            closedMl -= closed * rules.UnitMlOf(resource);
            double losing = (units - closed) * loss + closed * loss * rules.Cargo!.ClosedSpillPm / 1000.0;
            int lost = (int)Math.Min(units, CropSystem.RoundStochastic(losing, ctx, "spill", id * 64 + resource, ctx.CurrentTick));
            if (lost <= 0) continue;
            ledger.Carry(id, resource, -lost);
            world.InventionTally.SpilledUnits += lost;
            ctx.LogEvent(WorldEventKind.ResourceLost, $"caminho-{id}|{resource}|{lost}", InventionSystem.SystemName);
            if (closed >= units || npc.AgeYears(world.CurrentDate) < rules.MinInventorAgeYears) continue;
            // o caminho andado para nada: a parte da ida e da volta que o que derramou custou
            long trip = 2 * LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, npc, from, to, 1.0) / 60_000;
            if (trip * lost / units is > 0 and var minutes)
                PersonalCarry.Frustrate(world, npc, (int)Math.Min(int.MaxValue / 4, minutes), units * rules.UnitMlOf(resource), liquid: true, closed: true);
        }
    }

    /// <summary>O jogador anda passo a passo, sem a chegada de uma viagem: ao guardar em casa, a água perdeu o que a rota da fonte da casa
    /// até ela derrama.</summary>
    internal static void OnPlayerStores(WorldState world, TickContext ctx, Npc npc, Household home)
    {
        if (!world.InventionOn || world.InventionRules!.Cargo is null || !WaterFetch.On(world)) return;
        if (WaterFetch.SourceFor(world, home.Location) is { } source) OnArrived(world, ctx, npc, source.Cell, home.Location);
    }

    /// <summary>O volume fechado do recipiente que a pessoa leva.</summary>
    private static long HeldClosedMl(WorldState world, Npc npc)
    {
        long item = world.Invention!.HeldBy(npc.Id.Value);
        if (item == 0 || npc.Household is not { } h) return 0;
        var carrier = world.Invention.CarrierFor(npc.Id.Value, h.Value, world.InventionRules!, out long id);
        return id == item ? carrier.ClosedMl : 0;
    }

    /// <summary>Para buscar água em <paramref name="source"/>, o recipiente fechado que a pessoa pode levar entrega mais água em casa que o
    /// cântaro simples, aberto? Perto, o cântaro maior ganha; longe, o que não derrama.</summary>
    internal static bool ClosedBeatsJar(WorldState world, Npc npc, Household home, CellCoord source)
    {
        var rules = world.InventionRules!;
        var carrier = world.Invention!.CarrierFor(npc.Id.Value, home.Id.Value, rules, out long item);
        if (item == 0 || carrier.ClosedMl <= 0) return false;
        double loss = OpenLoss(world, source, home.Location);
        var room = PersonalCarry.RoomOf(world, npc);
        double inClosed = Math.Min(room.WeightG, carrier.ClosedMl * rules.WaterDensityKgM3 / 1000) * (1 - loss * rules.Cargo!.ClosedSpillPm / 1000.0);
        double inJar = Math.Min(rules.FootCarryKg * 1000L, (long)world.NaturalWaterRules.Fetch.VesselMl * rules.WaterDensityKgM3 / 1000) * (1 - loss);
        return inClosed > inJar;
    }

    /// <summary>O estrago do mês na despensa com parte do estoque em recipiente fechado; o que se perdeu vira o problema de guardar de quem
    /// tem mais tempo na casa (as horas de trabalho que aquilo custa).</summary>
    internal static double PantryLoss(WorldState world, Household household, ResourceType resource, long amount, double ratePerDay, int days, double openLoss)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        int unitMl = rules.UnitMlOf(resource.Id);
        long closed = Math.Min(amount, ledger.ClosedAtHomeMl(household.Id.Value, rules) / unitMl);
        double losing = openLoss;
        if (closed > 0)
        {
            double slow = 1 - DeterministicMath.Exp(days * DeterministicMath.Log(1 - Math.Min(ratePerDay * rules.Cargo!.ClosedSpoilagePm / 1000.0, 0.999999)));
            losing = openLoss * (amount - closed) / amount + closed * slow;
            world.InventionTally.SpoiledSavedUnits += (long)(openLoss - losing);
        }
        if (closed < amount && losing >= 1 && Fishing.Freest(world, household, rules) is { } keeper)
        {
            double price = LivingWorld.Simulation.Crime.Theft.PriceOf(world, household.City, resource.Id);
            double wage = InventionMarket.HourlyWage(world, keeper);
            if (wage > 0 && price > 0)
                PersonalCarry.Frustrate(world, keeper, (int)Math.Min(int.MaxValue / 4, losing * price / wage * 60),
                    (int)Math.Min(rules.FootCarryKg * 1000L, (amount - closed) * unitMl), liquid: false, closed: true);
        }
        return losing;
    }
}
