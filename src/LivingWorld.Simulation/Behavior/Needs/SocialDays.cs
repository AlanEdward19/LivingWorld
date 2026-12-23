using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#149: o que o calendário social diz do dia de uma pessoa. Conta pura do dado e do dia; a lista do dia de hoje é só memória por thread.</summary>
internal static class SocialDays
{
    /// <summary>Os pesos somados dos dias que valem agora para o tempo livre.</summary>
    internal readonly record struct Pull(double Square, double Market, double Friend, double Home)
    {
        public bool Any => Square > 0 || Market > 0 || Friend > 0 || Home > 0;
        public bool Out => Square > 0 || Market > 0 || Friend > 0;
    }

    [ThreadStatic] private static (SocialCalendar? Rules, WorldCalendar? Calendar, long Day, List<SocialDay>? Days) _today;

    private static List<SocialDay> Today(WorldState world, SocialCalendar rules)
    {
        var calendar = world.Calendar;
        long day = world.CurrentDate.TotalHours / calendar.HoursPerDay;
        if (ReferenceEquals(_today.Rules, rules) && ReferenceEquals(_today.Calendar, calendar) && _today.Day == day) return _today.Days!;
        var days = new List<SocialDay>();
        for (int i = 0; i < rules.Days.Count; i++) if (rules.Days[i].FallsOn(calendar, day)) days.Add(rules.Days[i]);
        _today = (rules, calendar, day, days);
        return days;
    }

    /// <summary>O dia <paramref name="day"/> não tem turno para esta cultura.</summary>
    public static bool Closed(SocialCalendar? rules, WorldCalendar calendar, long day, int culture)
    {
        if (rules is null) return false;
        for (int i = 0; i < rules.Days.Count; i++)
            if (!rules.Days[i].Works && rules.Days[i].For(culture) && rules.Days[i].FallsOn(calendar, day)) return true;
        return false;
    }

    /// <summary>A hora em que a rua chama no dia <paramref name="day"/> e a em que deixa de chamar; nulo num dia comum.</summary>
    public static (double From, double To)? Gathering(SocialCalendar? rules, WorldCalendar calendar, long day, int culture)
    {
        if (rules is null) return null;
        (double From, double To)? found = null;
        for (int i = 0; i < rules.Days.Count; i++)
        {
            var d = rules.Days[i];
            if (d.Square + d.Market + d.Friend <= 0 || !d.For(culture) || !d.FallsOn(calendar, day)) continue;
            found = found is { } f ? (Math.Min(f.From, d.FromHour), Math.Max(f.To, d.ToHour)) : (d.FromHour, d.ToHour);
        }
        return found;
    }

    public static Pull Now(WorldState world, Npc npc)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Days.Count: > 0 } rules) return default;
        var days = Today(world, rules);
        if (days.Count == 0) return default;
        double hour = world.CurrentDate.Hour * 24.0 / world.Calendar.HoursPerDay;
        double square = 0, market = 0, friend = 0, home = 0;
        for (int i = 0; i < days.Count; i++)
        {
            var d = days[i];
            if (hour < d.FromHour || hour >= d.ToHour || !d.For(npc.Culture.Id)) continue;
            square += d.Square; market += d.Market; friend += d.Friend; home += d.Home;
        }
        return new Pull(square, market, friend, home);
    }

    /// <summary>Hoje é dia de folga de todos (o dia do mutirão); nulo se o mundo não tem dia sem turno no calendário.</summary>
    public static bool? RestToday(WorldState world, Npc npc)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Days.Count: > 0 } rules) return null;
        bool any = false;
        for (int i = 0; i < rules.Days.Count; i++) any |= !rules.Days[i].Works && rules.Days[i].Weekdays is not null && rules.Days[i].For(npc.Culture.Id);
        if (!any) return null;
        var days = Today(world, rules);
        for (int i = 0; i < days.Count; i++) if (!days[i].Works && days[i].Weekdays is not null && days[i].For(npc.Culture.Id)) return true;
        return false;
    }
}
