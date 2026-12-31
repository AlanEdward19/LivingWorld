using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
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

    /// <summary>Os dias do calendário por dia do mundo, por thread: os planos de todos perguntam dos mesmos quatro ou cinco dias.</summary>
    private sealed class Memory
    {
        public SocialCalendar? Rules;
        public WorldCalendar? Calendar;
        public readonly long[] Day = new long[8];
        public readonly SocialDay[]?[] Days = new SocialDay[]?[8];
        public int? RestCulture; // a última cultura perguntada tem folga no calendário?
        public bool HasRest;
    }

    [ThreadStatic] private static Memory? _memory;

    private static Memory MemoryOf(SocialCalendar rules, WorldCalendar calendar)
    {
        var memory = _memory ??= new Memory();
        if (ReferenceEquals(memory.Rules, rules) && ReferenceEquals(memory.Calendar, calendar)) return memory;
        (memory.Rules, memory.Calendar) = (rules, calendar);
        Array.Clear(memory.Days);
        memory.RestCulture = null;
        return memory;
    }

    private static SocialDay[] DaysOn(SocialCalendar rules, WorldCalendar calendar, long day)
    {
        var memory = MemoryOf(rules, calendar);
        int slot = (int)(day & 7);
        if (memory.Days[slot] is { } ready && memory.Day[slot] == day) return ready;
        (memory.Day[slot], memory.Days[slot]) = (day, FindDays(rules, calendar, day));
        return memory.Days[slot]!;
    }

    // à parte: a captura do filtro alocaria a cada pergunta, mesmo com o dia já guardado
    private static SocialDay[] FindDays(SocialCalendar rules, WorldCalendar calendar, long day) => [.. rules.Days.Where(d => d.FallsOn(calendar, day))];

    private static SocialDay[] Today(WorldState world, SocialCalendar rules) =>
        DaysOn(rules, world.Calendar, world.CurrentDate.TotalHours / world.Calendar.HoursPerDay);

    /// <summary>O dia <paramref name="day"/> não tem turno para esta cultura. Com <paramref name="reaping"/> a folga da semana não vale (a festa do ano, sim).</summary>
    public static bool Closed(SocialCalendar? rules, WorldCalendar calendar, long day, int culture, bool reaping)
    {
        if (rules is null) return false;
        foreach (var d in DaysOn(rules, calendar, day)) if (!d.Works && d.For(culture) && !(reaping && d.Weekdays is not null)) return true;
        return false;
    }

    /// <summary>Hoje a pessoa não tem turno pelo calendário (a folga da semana, salvo na ceifa, ou a festa do ano): o dia é da casa.</summary>
    internal static bool FreeToday(WorldState world, Npc npc, long day) =>
        world.ActionCatalog.Rhythm?.Calendar is { Days.Count: > 0 } rules && Closed(rules, world.Calendar, day, npc.Culture.Id, reaping: false)
        && (Closed(rules, world.Calendar, day, npc.Culture.Id, reaping: true) || !Reaping(world, npc));

    /// <summary>A roça em que a pessoa trabalha está madura: a espiga em pé não espera a folga. Num verão de chuva são poucos os dias de ceifar, e a folga em cada
    /// semana deixava o grão cair no campo até a vila acabar de fome.</summary>
    public static bool Reaping(WorldState world, Npc npc)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is null || npc.Employer is not { } employer || !world.AgricultureRules.Enabled) return false;
        if (!ReapMonth(world) || world.FindWorkplace(employer) is not { } place) return false;
        var crops = world.CropBatches;
        for (int i = 0; i < crops.Count; i++) if (crops[i].Status == CropStatus.Mature && crops[i].Plot == place.Location) return true;
        return false;
    }

    /// <summary>O mês em que a roça pode estar madura e em pé.</summary>
    internal static bool ReapMonth(WorldState world) =>
        world.SeasonDate().Month is var month && month >= world.AgricultureRules.EarliestRipeningMonth && month <= world.AgricultureRules.FailMonth;

    /// <summary>A hora em que a rua chama no dia <paramref name="day"/> e a em que deixa de chamar; nulo num dia comum.</summary>
    public static (double From, double To)? Gathering(SocialCalendar? rules, WorldCalendar calendar, long day, int culture)
    {
        if (rules is null) return null;
        (double From, double To)? found = null;
        foreach (var d in DaysOn(rules, calendar, day))
        {
            if (d.Square + d.Market + d.Friend <= 0 || !d.For(culture)) continue;
            found = found is { } f ? (Math.Min(f.From, d.FromHour), Math.Max(f.To, d.ToHour)) : (d.FromHour, d.ToHour);
        }
        return found;
    }

    public static Pull Now(WorldState world, Npc npc)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Days.Count: > 0 } rules) return default;
        var days = Today(world, rules);
        if (days.Length == 0) return default;
        double hour = world.CurrentDate.Hour * 24.0 / world.Calendar.HoursPerDay;
        double square = 0, market = 0, friend = 0, home = 0;
        for (int i = 0; i < days.Length; i++)
        {
            var d = days[i];
            if (hour < d.FromHour || hour >= d.ToHour || !d.For(npc.Culture.Id)) continue;
            square += d.Square; market += d.Market; friend += d.Friend; home += d.Home;
        }
        return new Pull(square, market, friend, home);
    }

    /// <summary>Quantos ajudantes a mais o dia <paramref name="day"/> leva a cada casa em obra (o maior dos dias que caem nele).</summary>
    public static int Builders(WorldState world, long day, int culture)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Days.Count: > 0 } rules) return 0;
        int most = 0;
        foreach (var d in DaysOn(rules, world.Calendar, day)) if (d.Builders > most && d.For(culture)) most = d.Builders;
        return most;
    }

    /// <summary>Hoje é dia de folga de todos (o dia do mutirão); nulo se o mundo não tem dia sem turno no calendário.</summary>
    public static bool? RestToday(WorldState world, Npc npc)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Days.Count: > 0 } rules) return null;
        var memory = MemoryOf(rules, world.Calendar);
        int culture = npc.Culture.Id;
        if (memory.RestCulture != culture)
        {
            memory.HasRest = false;
            for (int i = 0; i < rules.Days.Count; i++) memory.HasRest |= !rules.Days[i].Works && rules.Days[i].Weekdays is not null && rules.Days[i].For(culture);
            memory.RestCulture = culture;
        }
        if (!memory.HasRest) return null;
        var days = Today(world, rules);
        for (int i = 0; i < days.Length; i++) if (!days[i].Works && days[i].Weekdays is not null && days[i].For(npc.Culture.Id)) return true;
        return false;
    }
}
