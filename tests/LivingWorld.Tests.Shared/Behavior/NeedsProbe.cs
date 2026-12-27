using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Shared.Behavior;

/// <summary>#147: o que o dia das pessoas mostra, lido de fora a cada hora: a mesma régua serve ao mundo com e sem o catálogo.</summary>
public sealed class NeedsProbe
{
    private static readonly int Actions = Enum.GetValues<ActionType>().Length;

    public double Entropy;
    public double IdleWithoutReason;
    public double SquareHours;
    public double WorkHours;
    public double HomeFreeHours;
    public double FreeHours;
    public double Loneliness;
    public double Fear;
    public double SocialHours;
    public double AwakeHours;
    public double PersonDays;
    public double PantryDays;
    public int Alive;
    public double Skill;
    public double[] ByAction = new double[Actions];
    public double WorkdayEntropy, Workdays;

    /// <summary>Horas livres até três horas depois do turno, e quantas delas parado (descansando).</summary>
    public double AfterWork, AfterWorkIdle;
    private readonly Dictionary<long, long> _lastWork = [];
    public double[] Level = [];
    public double[] LowShare = [];

    public double PerDay(double hours) => PersonDays == 0 ? 0 : hours / PersonDays;

    /// <summary>Sem o catálogo (base) ou só sem as necessidades nomeadas.</summary>
    public static Action<JsonObject> Without(params string[] ids) => root =>
    {
        var needs = root[DefaultNeeds.Block]!["Needs"]!.AsArray();
        for (int i = needs.Count - 1; i >= 0; i--)
            if (needs[i]!["Id"]!.ToString() is var id && (ids.Length == 0 ? !NeedCatalog.IsBody(id) : ids.Contains(id))) needs.RemoveAt(i);
    };

    public static NeedsProbe Run(string period, ulong seed, int days, Action<JsonObject>? edit = null, int warmupDays = 20, Func<WorldState, Npc, bool>? only = null)
    {
        var (world, clock) = MenuWorlds.Load(period, seed, edit);
        clock.Run(world, warmupDays * world.Calendar.HoursPerDay);
        return Measure(world, clock, days, only);
    }

    public static NeedsProbe Measure(WorldState world, WorldClock clock, int days, Func<WorldState, Npc, bool>? only = null)
    {
        var probe = new NeedsProbe();
        var tables = InnerNeeds.TablesOf(world.NeedsRules);
        if (tables is not null) (probe.Level, probe.LowShare) = (new double[tables.Count], new double[tables.Count]);
        var hours = new Dictionary<long, int[]>();
        int samples = 0;
        for (int day = 0; day < days; day++)
        {
            hours.Clear();
            for (int hour = 0; hour < world.Calendar.HoursPerDay; hour++)
            {
                clock.Run(world, 1);
                foreach (var npc in world.AliveNpcIndex.Alive)
                    if (npc.AgeYears(world.CurrentDate) >= 16 && (only is null || only(world, npc))) probe.Look(world, npc, hours);
            }
            probe.PersonDays += hours.Count;
            foreach (var row in hours.Values)
            {
                double entropy = EntropyOf(row);
                probe.Entropy += entropy;
                if (row[(int)ActionType.Work] >= 4) (probe.WorkdayEntropy, probe.Workdays) = (probe.WorkdayEntropy + entropy, probe.Workdays + 1);
            }
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.AgeYears(world.CurrentDate) < 16) continue;
                samples++;
                var affect = PsycheMechanic.AffectOf(world, npc, world.CurrentDate.TotalHours);
                probe.Loneliness += affect.Loneliness;
                probe.Fear += affect.Fear;
                foreach (var pair in npc.Skills.Values) probe.Skill += pair.Value;
                if (npc.InnerNeeds is not { } inner || tables is null) continue;
                for (int i = 0; i < tables.Count; i++)
                {
                    probe.Level[i] += inner.Values[i] / 1000.0;
                    if (inner.Values[i] < tables.Low[i]) probe.LowShare[i]++;
                }
            }
            double food = 0;
            foreach (var home in world.Households)
                food += home.Stock.GetValueOrDefault(new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId));
            probe.PantryDays += food / Math.Max(1, world.AliveNpcIndex.Alive.Count);
        }
        double n = Math.Max(1, samples);
        probe.Entropy /= Math.Max(1, probe.PersonDays);
        probe.Loneliness /= n;
        probe.Fear /= n;
        probe.Skill /= n;
        probe.PantryDays /= days;
        for (int i = 0; i < probe.Level.Length; i++) (probe.Level[i], probe.LowShare[i]) = (probe.Level[i] / n, probe.LowShare[i] / n);
        probe.Alive = world.AliveNpcIndex.Alive.Count;
        return probe;
    }

    private void Look(WorldState world, Npc npc, Dictionary<long, int[]> hours)
    {
        if (!hours.TryGetValue(npc.Id.Value, out var row)) hours[npc.Id.Value] = row = new int[Actions];
        var action = npc.CurrentAction ?? ActionType.Idle;
        row[(int)action]++;
        ByAction[(int)action]++;
        if (action == ActionType.Sleep) return;
        AwakeHours++;
        if (action == ActionType.Work)
        {
            WorkHours++;
            _lastWork[npc.Id.Value] = world.CurrentDate.TotalHours;
        }
        if (action == ActionType.Socialize) SocialHours++;
        if (action is not (ActionType.Idle or ActionType.Socialize)) return;
        FreeHours++;
        bool afterShift = _lastWork.TryGetValue(npc.Id.Value, out long worked) && world.CurrentDate.TotalHours - worked <= 3;
        if (afterShift)
        {
            AfterWork++;
            if (action == ActionType.Idle) AfterWorkIdle++;
        }
        var place = InnerNeeds.PlaceOf(world, npc, action);
        if (place is NeedPlace.Home or NeedPlace.FamilyHome) HomeFreeHours++;
        if (place is NeedPlace.Square or NeedPlace.Venue) SquareHours++;
        // à toa sem motivo: parado em casa (passear e ficar no largo são lazer), nem cansado (o sono abaixo de metade, ou largou o turno há até três horas, ou com falta do que o parar enche), nem de luto, nem doente
        if (action == ActionType.Idle && !afterShift && !WantsToStop(world, npc) && place is NeedPlace.Home or NeedPlace.FamilyHome && npc.SleepAt(world.CurrentDate.TotalHours) >= 50 && npc.Health >= 60
            && PsycheMechanic.EmotionOf(world, npc, Emotion.Grief, world.CurrentDate.TotalHours) < 0.2)
            IdleWithoutReason++;
    }

    /// <summary>Tem baixa uma necessidade que puxa para ficar parado (o descanso): é motivo.</summary>
    private static bool WantsToStop(WorldState world, Npc npc)
    {
        if (npc.InnerNeeds is not { Low: not 0 } state || InnerNeeds.TablesOf(world.NeedsRules) is not { } tables) return false;
        for (int i = 0; i < tables.Count; i++)
            if ((state.Low & 1 << i) != 0 && tables.Pull[i * NeedTables.ActionCount + (int)ActionType.Idle] > 0) return true;
        return false;
    }

    private static double EntropyOf(int[] row)
    {
        double total = 0, sum = 0;
        foreach (int hours in row) total += hours;
        foreach (int hours in row)
            if (hours > 0) sum -= hours / total * Math.Log2(hours / total);
        return sum;
    }

    public string Line(NeedTables? tables = null) =>
        $"vivos {Alive} entropia {Entropy:F3} à-toa-sem-motivo {PerDay(IdleWithoutReason):F2} largo {PerDay(SquareHours):F2} trabalho {PerDay(WorkHours):F2} livre {PerDay(FreeHours):F2} "
        + $"em-casa {PerDay(HomeFreeHours):F2} pós-turno-parado {AfterWorkIdle / Math.Max(1, AfterWork):F3} conversa {PerDay(SocialHours):F2} solidão {Loneliness:F3} medo {Fear:F3} despensa {PantryDays:F2} ofício {Skill:F2} | "
        + string.Join(" ", ByAction.Select((v, i) => $"{(ActionType)i}:{PerDay(v):F2}")) + $" entropia-turno {WorkdayEntropy / Math.Max(1, Workdays):F3} ({Workdays / Math.Max(1, PersonDays):P0} dos dias) | "
        + string.Join(" ", Level.Select((v, i) => $"{tables?.Inner[i].Id ?? i.ToString()} {v:F0}/{LowShare[i]:P0}"));
}
