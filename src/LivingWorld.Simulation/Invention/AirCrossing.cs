using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>Atravessar a água pelo ar (#178), pelo mesmo caminho da embarcação: a peça que ergue a pessoa a leva com o vento, se ele sopra para o
/// lado certo e não é forte demais; a que só ergue a linha a põe na outra margem, e o vau guiado por ela custa menos. Vale o vento
/// da saída, da partida à chegada: se o dia vira no caminho, quem foi a pé segue a pé e quem voou voou.</summary>
internal static class AirCrossing
{
    /// <summary>Como esta travessia sai pelo ar: o custo extra do trajeto (a unidade de <see cref="WaterCrossing.ExtraCost"/>), se a pessoa vai a
    /// bordo e com que peça.</summary>
    internal readonly record struct Passage(double ExtraCost, bool Aboard, int DesignId, long ItemId, short QualityPm);

    internal static int Metres(WorldState world, int waterCells) =>
        (int)Math.Min(int.MaxValue, Math.Ceiling(waterCells * world.Map.Cost.Base * 3600 * world.InventionRules!.WalkPaceMmS / 1000.0));

    /// <summary>O custo extra da água com a melhor saída: a de sempre (<paramref name="extra"/>, a pé ou na embarcação) ou pelo ar.</summary>
    internal static double Cheaper(WorldState world, Npc? npc, long householdId, int water, CellCoord from, CellCoord to, double extra) =>
        Of(world, npc, householdId, water, from, to) is { } air && air.ExtraCost < extra ? air.ExtraCost : extra;

    /// <summary>A saída: guarda o vento desta hora com a viagem de quem tem em casa uma peça que voa.</summary>
    internal static void OnDeparture(WorldState world, Npc npc)
    {
        if (world.Invention is not { AirDesigns: not null } ledger || world.InventionRules!.Air is null) return;
        if (npc.Household is not { } h || !ledger.HasFlyer(h.Value)) { ledger.ForgetAirTrip(npc.Id.Value); return; }
        var from = npc.TravelOrigin;
        var row = WeatherNow.RowAt(world, from);
        ledger.PutAirTrip(new AirTrip(npc.Id.Value, npc.ActionStartedAtMs, from.X, from.Y, row?.WindDecims ?? -1, row?.WindFromDeg ?? 0, ledger.NextItemId));
    }

    /// <summary>A travessia pelo ar mais barata: para quem está a caminho, com o vento da saída e o que levou; para os outros (e para quem está de
    /// saída, <paramref name="leaving"/>), com o vento de agora e as peças à mão. Nulo se nenhuma serve.</summary>
    internal static Passage? Of(WorldState world, Npc? npc, long householdId, int water, CellCoord from, CellCoord to, bool leaving = false, AirTrip? paid = null)
    {
        var rules = world.InventionRules!;
        if (water <= 0 || rules.Air is not { } air || world.Invention!.FlyersAt(householdId) is not { } flyers) return null;
        AirTrip? trip = paid;
        if (trip is null && !leaving && npc is { CurrentAction: ActionType.Travel } && from == npc.TravelOrigin)
        {
            if (world.Invention.AirTripOf(npc.Id.Value) is not { } left || left.StartMs != npc.ActionStartedAtMs) return null; // saiu sem peça que voa
            if (left.FromX == from.X && left.FromY == from.Y) trip = left; // senão já chegou, e pensa na próxima ida
        }
        var row = trip is null ? WeatherNow.RowAt(world, from) : null;
        int decims = trip?.WindDecims ?? row?.WindDecims ?? -1;
        int wind = decims < 0 ? air.WindMmS : decims * 100;
        int? windFrom = decims < 0 ? null : trip?.WindFromDeg ?? row!.WindFromDeg;
        double cell = world.Map.Cost.Base;
        long metres = Metres(world, water);
        long riderG = (npc is null ? rules.ReferenceRiderKg : InventionSystem.RiderKg(npc, rules)) * 1000L;
        bool atHome = trip is null && npc is not null && (rules.Cargo is null || world.FindHousehold(new HouseholdId(householdId)) is { } home && Gear.IsHome(world, npc, home));
        Passage? best = null;
        foreach (var (item, design) in flyers)
        {
            if (item.Id >= (trip?.NextItemId ?? long.MaxValue) || !world.Invention.FlyerServes(item, rules.Cargo is null ? null : npc?.Id.Value, atHome)) continue;
            var f = world.Invention.FlightOf(design, rules);
            if (Aboard(rules, f, metres, riderG, wind, windFrom, from, to, item.QualityPm) is { } speed)
                Consider(cell * Math.Max(0, water * ((double)rules.WalkPaceMmS / speed - 1)) + air.LaunchMinutes / 60.0, true, item);
            if (f.LineG(air, wind) * item.QualityPm / 1000 >= metres * air.LineGramsPerM)
                Consider(WaterCrossing.ExtraCost(world.Map, rules, water, 0) * air.LinePm / 1000 + air.LineMinutes / 60.0, false, item);
        }
        return best;

        void Consider(double cost, bool aboard, CraftedItem item)
        {
            if (best is not { } b || cost < b.ExtraCost) best = new Passage(cost, aboard, item.DesignId, item.Id, item.QualityPm);
        }
    }

    /// <summary>A ida que saiu em <paramref name="startMs"/> foi pelo ar? A ida inteira, com o vento da saída, mesmo que se pague só o trecho andado:
    /// quem vira no meio não muda o que fez até ali. Com a água dela e as horas que poupou.</summary>
    internal static (Passage How, int Water, double SavedHours)? Flown(WorldState world, Npc npc, long householdId, int craft, CellCoord from, CellCoord heading, long startMs)
    {
        if (world.Invention!.AirTripOf(npc.Id.Value) is not { } trip || trip.StartMs != startMs || trip.FromX != from.X || trip.FromY != from.Y) return null;
        int water = LivingWorld.Simulation.Cities.Streets.StreetRoutes.WaterCells(world, from, heading);
        if (water <= 0 || Of(world, npc, householdId, water, from, heading, paid: trip) is not { } how) return null;
        var (foot, byCraft) = WaterCrossing.Hours(world, water, craft);
        double usual = Math.Min(foot, byCraft);
        return how.ExtraCost < usual ? (how, water, usual - how.ExtraCost) : null;
    }

    /// <summary>A velocidade (mm/s) com que a peça leva esta pessoa hoje; nulo se não a ergue, se o vento é forte demais ou sopra para outro lado.</summary>
    private static int? Aboard(InventionRules rules, in Flight f, long metres, long riderG, int wind, int? windFrom, CellCoord from, CellCoord to, short qualityPm)
    {
        var air = rules.Air!;
        if (wind > air.SafeWindMmS) return null;
        long seconds = AirInvention.SecondsOver(metres, wind);
        bool own = f.ByOwnForce(air, seconds);
        if (f.FreeG(air, seconds) * qualityPm / 1000 < riderG) return null;
        if (own) return f.OwnSpeedMmS > 0 ? f.OwnSpeedMmS : null;
        return wind > 0 && BlowsTowards(windFrom, from, to) ? wind : null;
    }

    /// <summary>O vento sopra para onde se vai, até 45° para cada lado (norte = −y; <c>WindFromDeg</c> é de onde ele vem).</summary>
    internal static bool BlowsTowards(int? windFrom, CellCoord from, CellCoord to)
    {
        if (windFrom is not { } degrees) return true;
        double turns = degrees / 360.0;
        double x = -DeterministicMath.SinTurns(turns), y = DeterministicMath.CosTurns(turns);
        double dx = to.X - from.X, dy = to.Y - from.Y, along = x * dx + y * dy;
        return along > 0 && 2 * along * along >= dx * dx + dy * dy;
    }

    /// <summary>A chegada de quem foi pelo ar: conta a viagem, mostra a peça a quem está perto e, a bordo, arrisca a queda (agendada para a hora
    /// seguinte: ninguém morre no meio da decisão dos outros).</summary>
    internal static void OnArrived(WorldState world, Scheduling.TickContext? ctx, Npc npc, CellCoord destination, in Passage passage, double savedHours)
    {
        var tally = world.InventionTally;
        if (passage.Aboard) tally.AirAboardTrips++; else tally.AirLineTrips++;
        tally.HoursSavedX10 += (long)Math.Round(10 * savedHours);
        InventionIntake.Sighted(world, npc, destination, passage.DesignId);
        if (!passage.Aboard || ctx is null) return;
        var air = world.InventionRules!.Air!;
        var rng = ctx.OneShot($"flight-{npc.Id.Value}-{ctx.CurrentTick}");
        if (rng.NextDouble() * 1000 >= air.MishapPm * 1000.0 / Math.Max(1, (int)passage.QualityPm)) return;
        int height = 1 + (int)(rng.NextDouble() * air.FlightHeightMm);
        ctx.ScheduleEvent(ctx.CurrentTick + 1, InventionSystem.SystemName, $"F|{npc.Id.Value}|{passage.DesignId}|{height}");
    }
}
