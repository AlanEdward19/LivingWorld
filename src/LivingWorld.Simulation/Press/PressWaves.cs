using System.Globalization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o que se repete. Depois do terceiro caso parecido no mês, na mesma cidade, o jornal para de contar um por um e, quando há mais três, conta todos numa matéria só.
/// Um caso com morte, ou de um mascarado que assalta, continua a ser notícia sozinho.</summary>
internal static class PressWaves
{
    internal const string Holdups = "holdup-wave", Rescues = "rescue-wave";

    private const int Enough = 3, Days = 30;

    /// <summary>A onda em que esta pista entra (e sai da fila das matérias soltas); nula quando ela ainda é notícia por si.</summary>
    internal static string? Joins(WorldState world, PressDesk desk, PressLead lead, PressKnown known, long now)
    {
        bool rescue = lead.Topic == "rescue-holdup";
        if (lead.Dead > 0 || !rescue && (lead.Topic is not ("holdup" or "robbery") || lead.Masked)) return null;
        if (rescue && (!lead.Masked || known.Level < PressLevel.Suit || desk.StoryOf(lead.Actor) is not { } story || known.Level > story.LastLevel && story.LastLevel < PressLevel.Suit)) return null; // agora se sabe mais dele
        string key = Key(desk, lead.City, rescue ? lead.Actor : -1);
        var agenda = world.Press!.Agenda;
        long old = now - (long)Days * world.Calendar.HoursPerDay * WorldMillis.PerHour;
        int told = 0;
        for (int i = desk.Editions.Count - 1; i >= 0 && desk.Editions[i].Ms >= old; i--)
            foreach (var a in desk.Editions[i].Articles)
                if (a.City == lead.City && (rescue ? a.Actor == lead.Actor && a.Topic is ("rescue-holdup" or Rescues) : a.Topic is "holdup" or "robbery" or Holdups)) told += a.Topic is Holdups or Rescues ? Enough : 1;
        if (told < Enough)
        {
            agenda.Remove(key); // voltou a ser raro
            return null;
        }
        agenda[key] = agenda.GetValueOrDefault(key) + 1;
        known.Stage = PressKnown.Printed;
        world.PressChanged();
        return key;
    }

    /// <summary>A matéria da onda, se já há casos que cheguem.</summary>
    internal static (PressLead Lead, PressKnown Known)? Ready(WorldState world, TickContext ctx, PressDesk desk, string key, long reporter)
    {
        if (world.Press!.Agenda.GetValueOrDefault(key) is var many && many < Enough) return null;
        string[] p = key.Split('|');
        var (city, actor) = (Guid.Parse(p[2]), long.Parse(p[3], CultureInfo.InvariantCulture));
        var at = world.FindCity(new CityId(city))?.Location ?? default;
        var lead = new PressLead { Id = desk.No, Topic = actor < 0 ? Holdups : Rescues, Actor = actor, Count = many, Official = true, Masked = actor >= 0, Ms = ctx.CurrentMs, City = city, X = at.X, Y = at.Y };
        return (lead, new PressKnown { Outlet = desk.Outlet, Reporter = reporter, Stage = PressKnown.Reported, Level = actor < 0 ? PressLevel.None : PressLevel.Suit });
    }

    /// <summary>A onda saiu no jornal: a conta recomeça.</summary>
    internal static void Told(WorldState world, PressDesk desk, PressLead lead)
    {
        if (lead.Topic is Holdups or Rescues) world.Press!.Agenda.Remove(Key(desk, lead.City, lead.Actor));
    }

    private static string Key(PressDesk desk, Guid city, long actor) => string.Create(CultureInfo.InvariantCulture, $"wave|{desk.Outlet}|{city}|{actor}");
}
