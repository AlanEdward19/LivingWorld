using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#147: as necessidades de dentro (segurança, pertencer, estima, propósito, descanso, lazer: o que o catálogo do cenário declarar).
/// O nível é acertado no despertar que a pessoa já teria, pelo que ela fez e onde desde o último; os estados (medo, despensa, ofício) são lidos
/// a cada <see cref="ReviewDays"/> dias dela, ou no despertar seguinte ao que ela viveu. Nada por tick, nenhum despertar novo, nenhum sorteio. Sem catálogo, quem chama nem entra aqui.</summary>
public static partial class InnerNeeds
{
    /// <summary>As tabelas do catálogo do mundo, ou nulo sem necessidade de dentro.</summary>
    public static NeedTables? TablesOf(NeedsRules rules) => rules.Catalog is { Tables: { Count: > 0 } tables } ? tables : null;

    /// <summary>Acerta os níveis até <paramref name="nowMs"/>: a ação e o lugar são os que valeram desde o último acerto (chamado antes de a ação
    /// acabar e a pessoa sair de onde está).</summary>
    internal static void Settle(WorldState world, NeedTables tables, Npc npc, long nowMs)
    {
        var state = npc.InnerNeeds;
        if (state is null || state.Count != tables.Count)
        {
            if (npc.AgeYears(world.CurrentDate) < world.NeedsRules.Catalog!.MinAgeYears) return;
            state = Begin(tables, nowMs);
            npc.SetInnerNeeds(state);
        }
        long elapsed = nowMs - state.SettledMs;
        long day = nowMs / WorldMillis.PerHour / world.Calendar.HoursPerDay;
        bool review = state.ReviewedDay == NeedLevels.Unreviewed || day - state.ReviewedDay >= ReviewDays;
        if (elapsed <= 0 && !review) return;

        var action = npc.CurrentAction ?? ActionType.Idle;
        var rates = tables.Rates(action, tables.PlaceMatters(action) ? PlaceOf(world, npc, action) : NeedPlace.Elsewhere);
        var level = state.Levels();
        var stateRate = state.StateRates();
        int[] line = tables.Low;
        int low = 0;
        long hours = elapsed / WorldMillis.PerHour;
        bool whole = hours * WorldMillis.PerHour == elapsed; // de hora em hora a conta não precisa da divisão por necessidade
        for (int i = 0; i < rates.Length; i++)
        {
            long rate = rates[i] + stateRate[i];
            long next = level[i] + (whole ? rate * hours : rate * elapsed / WorldMillis.PerHour);
            int value = (int)Math.Clamp(next, 0, NeedLevels.Full);
            level[i] = value;
            if (value < line[i]) low |= 1 << i;
        }
        state.Low = low;
        state.SettledMs = nowMs;
        if (review)
        {
            // a primeira revisão marca o dia da pessoa: o mundo inteiro não revê no mesmo dia
            state.ReviewedDay = state.ReviewedDay == NeedLevels.Unreviewed ? day - npc.Id.Value % ReviewDays : day;
            Review(world, tables, npc, state, nowMs / WorldMillis.PerHour);
        }
        npc.InnerNeedsSettled();
    }

    /// <summary>De quantos em quantos dias os estados (despensa, ofício, amigos, medo) são lidos de novo. O que a pessoa vive (<see cref="Lived"/>) antecipa.</summary>
    internal const int ReviewDays = 4;

    /// <summary>Ela viveu algo que se lembra (um furto, uma perda): os estados são relidos no próximo despertar.</summary>
    internal static void Lived(Npc npc)
    {
        if (npc.InnerNeeds is { } state) state.ReviewedDay = NeedLevels.Unreviewed;
    }

    private static NeedLevels Begin(NeedTables tables, long nowMs)
    {
        var values = new int[tables.Count * 2];
        for (int i = 0; i < tables.Count; i++) values[i] = NeedTables.Milli(tables.Inner[i].Initial);
        return new NeedLevels(values, nowMs, reviewedDay: NeedLevels.Unreviewed);
    }

    /// <summary>Onde a pessoa está, para as fontes de lugar.</summary>
    internal static NeedPlace PlaceOf(WorldState world, Npc npc, ActionType action)
    {
        if (action == ActionType.Work) return NeedPlace.Work;
        if (action == ActionType.Travel) return NeedPlace.Elsewhere;
        var here = npc.CurrentLocation;
        if (npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home
            && Near(home.Location, here, HomeRadiusCells))
            return home.Members.Count > 1 ? NeedPlace.FamilyHome : NeedPlace.Home;
        if (VenueNear(world, here, PlaceRadiusCells) is not null) return NeedPlace.Venue;
        if (world.FindCity(npc.City) is { } city && Near(city.Location, here, PlaceRadiusCells)) return NeedPlace.Square;
        if (action == ActionType.Buy) return NeedPlace.Market;
        return NeedPlace.Elsewhere;
    }

    /// <summary>A casa e o quintal dela (9 m da cama): perguntar pela planta do prédio a cada acerto custava mais que o acerto.</summary>
    private const int HomeRadiusCells = 6;

    /// <summary>Quem está no largo passeia por ele (o passo à toa): até 12 m do centro ainda é o largo.</summary>
    internal const int PlaceRadiusCells = 8;

    private static bool Near(CellCoord a, CellCoord b, int cells) => Math.Abs(a.X - b.X) <= cells && Math.Abs(a.Y - b.Y) <= cells;

    /// <summary>O lugar de lazer declarado (tipo de local do cenário) mais perto de <paramref name="from"/>, até <paramref name="cells"/> células;
    /// empate pelo menor id. Nulo quando o cenário não declara nenhum.</summary>
    internal static CellCoord? VenueNear(WorldState world, CellCoord from, int cells)
    {
        if (world.NeedsRules.Catalog is not { VenueLocationTypeIds: { Count: > 0 } types }) return null;
        CellCoord? best = null;
        int bestDistance = int.MaxValue;
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++)
        {
            var workplace = workplaces[i];
            if (!Declared(types, workplace.LocationType.Id)) continue;
            int distance = Math.Max(Math.Abs(workplace.Location.X - from.X), Math.Abs(workplace.Location.Y - from.Y));
            if (distance <= cells && distance < bestDistance) (best, bestDistance) = (workplace.Location, distance);
        }
        return best;
    }

    private static bool Declared(IReadOnlyList<int> types, int id)
    {
        for (int i = 0; i < types.Count; i++)
            if (types[i] == id) return true;
        return false;
    }

    /// <summary>A conversa alimenta as necessidades que a declaram (<see cref="NeedSource.Company"/>).</summary>
    internal static void OnCompany(WorldState world, Npc npc, Npc other, double affection)
    {
        if (TablesOf(world.NeedsRules) is not { HasCompany: true } tables || npc.InnerNeeds is not { } state || state.Count != tables.Count) return;
        bool own = affection > 0 || npc.Household is { } h && other.Household == h || LivingWorld.Simulation.Population.Family.RelationshipSystem.IsKin(npc, other);
        bool changed = false;
        for (int i = 0; i < tables.Count; i++)
        {
            var sources = tables.Inner[i].SatisfiedBy;
            for (int s = 0; s < sources.Count; s++)
                if (sources[s].Company is { } with && (with == NeedCompany.Anyone || own))
                {
                    state.Values[i] = Math.Clamp(state.Values[i] + NeedTables.Milli(sources[s].Amount), 0, NeedLevels.Full);
                    if (state.Values[i] >= tables.Low[i]) state.Low &= ~(1 << i);
                    changed = true;
                }
        }
        if (changed) npc.InnerNeedsSettled();
    }

    /// <summary>Quanto falta (0..peso) à necessidade <paramref name="need"/> abaixo da linha dela.</summary>
    internal static double Lack(NeedTables tables, NeedLevels state, int need) =>
        (tables.Low[need] - state.Values[need]) * tables.PerMissing[need];
}
