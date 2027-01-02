using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#147: as necessidades de dentro (segurança, pertencer, estima, propósito, descanso, lazer: o que o catálogo do cenário declarar).
/// O nível é acertado no despertar que a pessoa já teria, pelo que ela fez e onde desde o último; os estados (medo, despensa, ofício) são lidos
/// a cada <see cref="NeedCatalog.ReviewDays"/> dias dela, ou no despertar seguinte ao que ela viveu. Nada por tick, nenhum despertar novo, nenhum sorteio. Sem catálogo, quem chama nem entra aqui.</summary>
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
        int reviewDays = world.NeedsRules.Catalog!.ReviewDays;
        long day = nowMs / WorldMillis.PerHour / world.Calendar.HoursPerDay;
        bool review = state.ReviewedDay == NeedLevels.Unreviewed || day - state.ReviewedDay >= reviewDays;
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
            state.ReviewedDay = state.ReviewedDay == NeedLevels.Unreviewed ? day - npc.Id.Value % reviewDays : day;
            Review(world, tables, npc, state, nowMs);
        }
        npc.InnerNeedsSettled();
    }

    /// <summary>Ela viveu algo que se lembra (um furto, uma perda): os estados são relidos no próximo despertar.</summary>
    internal static void Lived(Npc npc)
    {
        if (npc.InnerNeeds is not { } state || state.ReviewedDay == NeedLevels.Unreviewed) return;
        state.ReviewedDay = NeedLevels.Unreviewed;
        npc.InnerNeedsSettled(); // o que se guarda dela mudou: sem o aviso, o save por diferença ficava com o dia velho
    }

    private static NeedLevels Begin(NeedTables tables, long nowMs)
    {
        var values = new int[tables.Count * 2];
        for (int i = 0; i < tables.Count; i++) values[i] = NeedTables.Milli(tables.Inner[i].Initial);
        return new NeedLevels(values, nowMs, reviewedDay: NeedLevels.Unreviewed, moodMs: nowMs);
    }

    /// <summary>Onde a pessoa está, para as fontes de lugar.</summary>
    internal static NeedPlace PlaceOf(WorldState world, Npc npc, ActionType action)
    {
        if (world.IsHeld(npc.Id)) return NeedPlace.Held;
        if (action == ActionType.Work) return NeedPlace.Work;
        if (action == ActionType.Travel) return NeedPlace.Elsewhere;
        var here = npc.CurrentLocation;
        if (npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home
            && Near(home.Location, here, HomeRadiusCells))
            return home.Members.Count > 1 ? NeedPlace.FamilyHome : NeedPlace.Home;
        if (VenueNear(world, here, PlaceRadiusCells) is not null || LivingWorld.Simulation.Cities.Houses.OpenHouses.TableAt(world, here, PlaceRadiusCells)) return NeedPlace.Venue; // #186: a mesa aberta também
        if (LivingWorld.Simulation.Extraordinary.Study.StudySquare.Of(world, npc) is { } square && Near(square, here, PlaceRadiusCells)) return NeedPlace.Square;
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
        bool visit = tables.HasVisit && npc.Household is { } hosts && other.Household != hosts
            && world.FindHousehold(hosts) is { IsHomeless: false } home && home.Location == npc.CurrentLocation;
        var gain = tables.CompanyGain(own, visit);
        var level = state.Levels();
        int low = state.Low;
        for (int i = 0; i < gain.Length; i++)
        {
            if (gain[i] == 0) continue;
            level[i] = Math.Clamp(level[i] + gain[i], 0, NeedLevels.Full);
            if (level[i] >= tables.Low[i]) low &= ~(1 << i);
        }
        state.Low = low;
        npc.InnerNeedsSettled();
    }

    /// <summary>Quanto falta (0..peso) à necessidade <paramref name="need"/> abaixo da linha dela.</summary>
    internal static double Lack(NeedTables tables, NeedLevels state, int need) =>
        (tables.Low[need] - state.Levels()[need]) * tables.PerMissing[need];
}
