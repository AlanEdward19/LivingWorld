using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Shared.Behavior;

/// <summary>#149: o que a rotina fez dia a dia numa vila do menu, de hora em hora (só lê o mundo): quem começou a viajar junto, a que horas cada um chega ao posto, gente no
/// largo, horas de trabalho, colheita, casas prontas e quem foi ao costume a que foi chamado.</summary>
public sealed class RoutineProbe : IWorldEventSink
{
    public sealed class DayRow
    {
        public int Month, DateOfMonth, Weekday, Adults, SquarePeak, DeparturePeak;
        public double WorkHours, SquareHours, SocialHours, HelpHours;
        /// <summary>#149: despertares do dia por pessoa viva, e os da hora mais cheia.</summary>
        public double Wakes, WakePeak;
        public long Produced;
    }

    public readonly List<DayRow> Days = [];
    public WorldState World = null!;
    /// <summary>Hora do dia em que cada empregado começou o turno, por dia.</summary>
    public readonly List<(long Npc, double Hour)> Starts = [];
    public readonly List<double> HouseDays = [];
    public int Invited, Came, Starved, Deaths, Customs;
    public long Decisions;

    public void Record(WorldEvent evt)
    {
        switch (evt.Kind)
        {
            case WorldEventKind.Starvation or WorldEventKind.Dehydration: Starved++; Deaths++; break;
            case WorldEventKind.Death or WorldEventKind.OldAge or WorldEventKind.Disease or WorldEventKind.Accident or WorldEventKind.MaternalDeath: Deaths++; break;
            case WorldEventKind.CustomCalled: Customs++; break;
            case WorldEventKind.BuildWorkDone:
                var f = evt.Payload.Split('|');
                if (f.Length > 9 && f[2] == "casa" && long.TryParse(f[9], out long days)) HouseDays.Add(days);
                break;
        }
    }

    public static Action<JsonObject> WithoutCalendar => root => root["Rhythm"]!.AsObject().Remove("Calendar");

    public static Action<JsonObject> WithoutSeason => root =>
    {
        foreach (var shift in root["Rhythm"]!["Shifts"]!.AsArray()) shift!.AsObject().Remove("Season");
    };

    public static Action<JsonObject> SameClockForAll => root =>
    {
        var rhythm = root["Rhythm"]!.AsObject();
        rhythm["ChronoSpreadHours"] = 0;
        rhythm["ChronoDrawHours"] = 0;
    };

    public static RoutineProbe Run(string period, ulong seed, int days, Action<JsonObject>? edit = null, int warmupDays = 0)
    {
        var probe = new RoutineProbe();
        (var world, var loaded) = MenuWorlds.Load(period, seed, edit);
        probe.World = world;
        var clock = new WorldClock(loaded.Systems, sink: probe);
        int hpd = world.Calendar.HoursPerDay;
        clock.Run(world, warmupDays * hpd + (hpd - world.CurrentDate.Hour) % hpd);
        var last = new Dictionary<long, ActionType?>();
        var worked = new HashSet<long>();
        var present = new Dictionary<long, (Invitation Invitation, bool Came)>();
        long produced = Food(world);
        var helped = new Dictionary<long, long>();
        for (int d = 0; d < days; d++)
        {
            long day = world.CurrentDate.TotalHours / hpd;
            var row = new DayRow { Month = world.CurrentDate.Month + 1, DateOfMonth = (int)(day % world.Calendar.DaysPerMonth) + 1, Weekday = world.Calendar.WeekdayOf(day) };
            worked.Clear();
            for (int h = 0; h < hpd; h++)
            {
                long woke = world.WakeCounters.Wakes;
                clock.Run(world, 1);
                double wakes = (world.WakeCounters.Wakes - woke) / (double)Math.Max(1, world.AliveNpcIndex.Alive.Count);
                row.Wakes += wakes;
                row.WakePeak = Math.Max(row.WakePeak, wakes);
                foreach (var work in world.Ground?.Builds ?? [])
                {
                    row.HelpHours += work.HoursByHelpers - helped.GetValueOrDefault(work.Id);
                    helped[work.Id] = work.HoursByHelpers;
                }
                int departures = 0, square = 0, adults = 0;
                foreach (var npc in world.AliveNpcIndex.Alive)
                {
                    var act = npc.CurrentAction;
                    if (act == ActionType.Travel && last.GetValueOrDefault(npc.Id.Value) != ActionType.Travel) departures++;
                    last[npc.Id.Value] = act;
                    if (npc.AgeYears(world.CurrentDate) < 16) continue;
                    adults++;
                    if (world.FindCity(npc.City) is { } city && Near(city.Location, npc.CurrentLocation, 3) && act != ActionType.Travel && act != ActionType.Sleep) square++;
                    if (act == ActionType.Work)
                    {
                        row.WorkHours++;
                        if (npc.Employer is not null && worked.Add(npc.Id.Value)) probe.Starts.Add((npc.Id.Value, h));
                    }
                    if (act == ActionType.Socialize) row.SocialHours++;
                    if (npc.Invitation is { } invitation)
                    {
                        bool there = Near(new CellCoord(invitation.X, invitation.Y), npc.CurrentLocation, 3) && world.CurrentDate.TotalHours >= invitation.FromTick && world.CurrentDate.TotalHours <= invitation.ToTick;
                        if (!present.TryGetValue(npc.Id.Value, out var seen) || seen.Invitation != invitation) { probe.Invited++; seen = (invitation, false); }
                        if (there && !seen.Came) { probe.Came++; seen.Came = true; }
                        present[npc.Id.Value] = seen;
                    }
                }
                row.SquareHours += square;
                row.Adults = Math.Max(row.Adults, adults);
                row.SquarePeak = Math.Max(row.SquarePeak, square);
                row.DeparturePeak = Math.Max(row.DeparturePeak, departures);
            }
            long now = Food(world);
            row.Produced = now - produced;
            produced = now;
            probe.Days.Add(row);
        }
        return probe;
    }

    private static long Food(WorldState world) => world.ResourceProduced.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId));

    private static bool Near(CellCoord a, CellCoord b, int cells) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= cells;

    public double PerAdult(Func<DayRow, bool> which, Func<DayRow, double> what)
    {
        var rows = Days.Where(which).ToList();
        return rows.Sum(what) / Math.Max(1, rows.Sum(r => (double)r.Adults));
    }

    /// <summary>O desvio-padrão (horas) da hora em que as pessoas começam o turno, dentro do mesmo dia: a média por pessoa contra a média de todos.</summary>
    public double StartSpread()
    {
        var means = Starts.GroupBy(s => s.Npc).Select(g => g.Average(s => s.Hour)).ToArray();
        double mean = means.Average();
        return Math.Sqrt(means.Sum(m => (m - mean) * (m - mean)) / Math.Max(1, means.Length));
    }
}
