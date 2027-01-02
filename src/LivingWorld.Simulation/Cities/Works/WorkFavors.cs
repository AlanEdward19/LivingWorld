using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>#206: horas de ajuda numa obra ainda sem volta, de uma casa para outra.</summary>
public sealed class WorkFavor
{
    /// <summary>A casa que ajudou e a que recebeu.</summary>
    public long From { get; set; }
    public long To { get; set; }
    public long Hours { get; set; }
    /// <summary>A última vez em que a ajuda aconteceu (a carência conta daqui).</summary>
    public long LastTick { get; set; }
    /// <summary>Horas trabalhadas desde a última refeição servida.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long SinceMeal { get; set; }
}

/// <summary>#206 (<see cref="WorkFavorRules"/>): a ajuda na obra de outra casa é um favor. Quem recebeu fica devendo (a dívida da relação, que o
/// empréstimo e a ajuda já leem) e, quando a casa que ajudou constrói, quer ajudar de volta; ajudar de volta paga. O favor sem volta esfria quem o
/// fez. Quem recebe dá de comer e beber da despensa, se ela tem de sobra, e a mesa conta para quem decide ir.</summary>
public static class WorkFavors
{
    /// <summary>As horas de um ajudante de outra casa: pagam o que a casa dele devia a esta, o resto vira favor; e ele come da despensa de quem recebe.</summary>
    internal static void Helped(WorldState world, BuildWork work, Npc helper, long hours, long now)
    {
        if (world.StreetRules.Favors is not { } rules || hours <= 0 || helper.Household is not { } home || home.Value == work.Household) return;
        if (world.FindHousehold(new HouseholdId(work.Household)) is not { IsEmpty: false } host) return;
        var favors = world.Ground!.Favors ??= [];
        long left = hours;
        if (Row(favors, work.Household, home.Value) is { } owed) // a casa dele devia: a ajuda é a volta
        {
            long paid = Math.Min(left, owed.Hours);
            owed.Hours -= paid;
            left -= paid;
            if (HeadOf(world, host) is { } creditor)
                world.GetOrCreateRelationship(new RelationshipKey(helper.Id, creditor.Id), now).Shift(RelationshipAxis.Debt, -paid * rules.DebtPerHour);
            if (owed.Hours <= 0) favors.Remove(owed);
        }
        var row = Row(favors, home.Value, work.Household);
        if (left > 0)
        {
            if (row is null) favors.Add(row = new WorkFavor { From = home.Value, To = work.Household });
            row.Hours += left;
            row.LastTick = now;
            foreach (var id in host.Members)
                if (world.FindNpc(id) is { IsAlive: true } member && BuildWorks.IsAdult(world, member))
                    world.GetOrCreateRelationship(new RelationshipKey(member.Id, helper.Id), now).Shift(RelationshipAxis.Debt, left * rules.DebtPerHour);
        }
        if (row is not null) Feed(world, rules, host, helper, row, hours, now);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>A mesa de quem recebe: a cada <see cref="WorkFavorRules.HoursPerMeal"/> horas, uma porção de comida e uma de água da despensa da casa.</summary>
    private static void Feed(WorldState world, WorkFavorRules rules, Household host, Npc helper, WorkFavor row, long hours, long now)
    {
        if (rules.HoursPerMeal <= 0 || !world.EconomyRules.Enabled) return;
        row.SinceMeal += hours;
        if (row.SinceMeal < rules.HoursPerMeal) return;
        row.SinceMeal %= rules.HoursPerMeal;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        if (host.Stock.GetValueOrDefault(food) > host.Members.Count && host.Withdraw(food, 1).IsSuccess)
        {
            helper.SetHunger(Math.Max(helper.HungerAt(now), Objects.ObjectUse.ConsumeLevel(world, food, LivingWorld.Domain.Objects.ObjectEffectTargets.Hunger)), now);
            world.RecordResourceConsumed(food, 1);
        }
        if (host.Stock.GetValueOrDefault(water) > host.Members.Count && host.Withdraw(water, 1).IsSuccess)
        {
            helper.SetThirst(Math.Max(helper.ThirstAt(now), Objects.ObjectUse.ConsumeLevel(world, water, LivingWorld.Domain.Objects.ObjectEffectTargets.Thirst)), now);
            world.RecordResourceConsumed(water, 1);
        }
    }

    private static WorkFavor? Row(List<WorkFavor> favors, long from, long to)
    {
        foreach (var f in favors) if (f.From == from && f.To == to) return f;
        return null;
    }

    /// <summary>Horas de ajuda que a casa <paramref name="debtor"/> ainda deve à casa <paramref name="creditor"/>.</summary>
    public static long Owed(WorldState world, long debtor, long creditor) =>
        world.Ground?.Favors is { } favors && Row(favors, creditor, debtor) is { } row ? row.Hours : 0;

    /// <summary>O que o favor devido soma ao vínculo de quem decide ajudar (0 a <see cref="WorkFavorRules.DebtWeight"/>).</summary>
    internal static double Pull(WorldState world, Npc npc, BuildWork work) =>
        world.StreetRules.Favors is { } rules && npc.Household is { } h
            ? rules.DebtWeight * Math.Min(1, Owed(world, h.Value, work.Household) * rules.DebtPerHour / 100.0) : 0;

    /// <summary>As casas que devem favor à que constrói agora, em ordem.</summary>
    internal static IEnumerable<long> Debtors(WorldState world, long household) =>
        world.Ground?.Favors is { } favors ? favors.Where(f => f.From == household && f.Hours > 0).Select(f => f.To).OrderBy(x => x) : [];

    /// <summary>A casa que recebe tem comida de sobra (além da de cada um dela no dia) para dar a quem ajuda.</summary>
    internal static bool CanFeed(WorldState world, BuildWork work) =>
        world.StreetRules.Favors is { HoursPerMeal: > 0 } && world.EconomyRules.Enabled
        && world.FindHousehold(new HouseholdId(work.Household)) is { } host
        && host.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) > host.Members.Count;

    /// <summary>A obra acabou: cada casa que ajudou bastante guarda a lembrança de ter ajudado, e a que recebeu, a de ter sido ajudada.</summary>
    internal static void Remember(WorldState world, TickContext ctx, BuildWork work)
    {
        if (world.StreetRules.Favors is not { } rules || world.Ground!.Favors is not { } favors
            || world.FindHousehold(new HouseholdId(work.Household)) is not { } home || HeadOf(world, home) is not { } host) return;
        foreach (var f in favors.Where(f => f.To == work.Household && f.Hours >= rules.MinHours && f.LastTick >= work.StartTick).OrderBy(f => f.From).ToList())
            if (world.FindHousehold(new HouseholdId(f.From)) is { } from && HeadOf(world, from) is { } helper)
                ctx.LogEvent(WorldEventKind.AidGiven, $"{helper.Id.Value}|{host.Id.Value}|{f.Hours}|work", sourceSystem: BuildWorksSystem.SystemName, causeEventId: work.StartEventId > 0 ? work.StartEventId : null);
    }

    /// <summary>Todo mês: o favor sem volta além da carência tira afeto e confiança de quem o fez; passado o dobro dela, é esquecido (a mágoa fica).</summary>
    internal static void Monthly(WorldState world, long now)
    {
        if (world.StreetRules.Favors is not { } rules || world.Ground!.Favors is not { Count: > 0 } favors) return;
        long grace = (long)rules.GraceDays * world.Calendar.HoursPerDay;
        for (int i = favors.Count - 1; i >= 0; i--)
        {
            var f = favors[i];
            var from = world.FindHousehold(new HouseholdId(f.From));
            var to = world.FindHousehold(new HouseholdId(f.To));
            if (from is not { IsEmpty: false } || to is not { IsEmpty: false } || now - f.LastTick > 2 * grace) { favors.RemoveAt(i); continue; }
            if (f.Hours < rules.MinHours || now - f.LastTick <= grace) continue;
            foreach (var a in from.Members)
                foreach (var b in to.Members)
                {
                    if (!world.Relationships.TryGetValue(new RelationshipKey(a, b), out var bond)) continue;
                    bond.Shift(RelationshipAxis.Affection, -rules.CoolPerMonth);
                    bond.Shift(RelationshipAxis.Trust, -rules.CoolPerMonth);
                }
        }
        if (favors.Count == 0) world.Ground.Favors = null;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>O favor está sem volta há mais que a carência (o assunto entre as duas casas).</summary>
    public static bool Overdue(WorldState world, long debtor, long creditor) =>
        world.StreetRules.Favors is { } rules && world.Ground?.Favors is { } favors && Row(favors, creditor, debtor) is { } f
        && f.Hours >= rules.MinHours && world.CurrentDate.TotalHours - f.LastTick > (long)rules.GraceDays * world.Calendar.HoursPerDay;

    /// <summary>O dia da semana em que a cultura para: o descanso declarado nos turnos do cenário (o de quem trabalha com ele, senão o mais cedo
    /// entre os ofícios); nulo se nenhum ofício para.</summary>
    internal static int? RestDayOf(WorldState world, Npc npc)
    {
        if (world.StreetRules.Favors is not { RestDay: true } || world.ActionCatalog.Rhythm is not { } rhythm) return null;
        int? any = null;
        int? place = npc.Employer is { } e && world.FindWorkplace(e) is { } w ? w.LocationType.Id : null;
        foreach (var shift in rhythm.Shifts)
        {
            if (shift.RestWeekdays.Count == 0) continue;
            int day = shift.RestWeekdays.Min();
            if (shift.LocationTypeId == place) return day;
            if (any is null || day < any) any = day;
        }
        return any;
    }

    internal static Npc? HeadOf(WorldState world, Household home)
    {
        foreach (var id in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(id) is { IsAlive: true } npc && BuildWorks.IsAdult(world, npc)) return npc;
        return null;
    }
}
