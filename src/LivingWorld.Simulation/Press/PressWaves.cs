using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o que se repete. Depois do terceiro caso parecido no mês, na mesma cidade, o jornal para de contar um por um e, quando há mais três, conta todos numa matéria só.
/// Um caso com morte, de um mascarado que assalta, ou de quem um jogador conduz (que o sofreu, impediu ou contou) continua a ser notícia sozinho.</summary>
internal static class PressWaves
{
    internal const string Holdups = "holdup-wave", Rescues = "rescue-wave";

    private const int Enough = 3, Days = 30;

    /// <summary>A onda em que esta pista entra (e sai da fila das matérias soltas); nula quando ela ainda é notícia por si.</summary>
    internal static string? Joins(WorldState world, PressDesk desk, PressLead lead, PressKnown known, long now)
    {
        // o morador que só aceitou falar (Spoke) não conta: é o caso comum, e a onda nunca se formaria
        if (known.Tipped || Played(world, lead.Victim) || Played(world, lead.Actor) || lead.Seers.Exists(s => Played(world, s.Npc))) return null;
        bool rescue = lead.Topic == "rescue-holdup";
        if (lead.Dead > 0 || !rescue && (lead.Topic is not ("holdup" or "robbery") || lead.Masked)) return null;
        if (rescue && (!lead.Masked || known.Level < PressLevel.Suit || desk.StoryOf(lead.Actor) is not { } story || known.Level > story.LastLevel && story.LastLevel < PressLevel.Suit)) return null; // agora se sabe mais dele
        string key = Key(desk, lead.City, rescue ? lead.Actor : -1);
        var agenda = world.Press!.Agenda;
        long old = Since(world, now);
        int told = 0;
        for (int i = desk.Editions.Count - 1; i >= 0 && desk.Editions[i].Ms >= old; i--)
            foreach (var a in desk.Editions[i].Articles)
                if (a.City == lead.City && (rescue ? a.Actor == lead.Actor && a.Topic is ("rescue-holdup" or Rescues) : a.Topic is "holdup" or "robbery" or Holdups)) told += a.Topic is Holdups or Rescues ? Enough : 1;
        if (told < Enough) return null; // voltou a ser raro; os que já entraram na conta ficam para a próxima onda
        agenda[key] = agenda.GetValueOrDefault(key) + 1;
        known.Stage = PressKnown.Printed;
        world.PressChanged();
        return key;
    }

    /// <summary>Há um mês.</summary>
    internal static long Since(WorldState world, long now) => now - (long)Days * world.Calendar.HoursPerDay * WorldMillis.PerHour;

    private static bool Played(WorldState world, long id) => id >= 0 && world.FindNpc(new NpcId(id)) is { ControllerId: not null };

    /// <summary>A matéria da onda, no lugar do último caso, se já há casos que cheguem.</summary>
    internal static (PressLead Lead, PressKnown Known)? Ready(WorldState world, TickContext ctx, PressDesk desk, string key, PressLead last, long reporter)
    {
        if (world.Press!.Agenda.GetValueOrDefault(key) is var many && many < Enough) return null;
        long actor = last.Topic == "rescue-holdup" ? last.Actor : -1;
        var lead = new PressLead { Id = desk.No, Topic = actor < 0 ? Holdups : Rescues, Actor = actor, Count = many, Official = true, Masked = actor >= 0, Ms = ctx.CurrentMs, City = last.City, X = last.X, Y = last.Y };
        return (lead, new PressKnown { Outlet = desk.Outlet, Reporter = reporter, Stage = PressKnown.Reported, Level = actor < 0 ? PressLevel.None : PressLevel.Suit });
    }

    /// <summary>A onda saiu no jornal: a conta recomeça.</summary>
    internal static void Told(WorldState world, PressDesk desk, PressLead lead)
    {
        if (lead.Topic is Holdups or Rescues) world.Press!.Agenda.Remove(Key(desk, lead.City, lead.Actor));
    }

    private static string Key(PressDesk desk, Guid city, long actor) => string.Create(CultureInfo.InvariantCulture, $"wave|{desk.Outlet}|{city}|{actor}");
}
