using System.Globalization;
using System.Text;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor.Daily;

namespace LivingWorld.Simulation.Observation;

/// <summary>Trabalho e mobilidade por seed (#168, #170, #172): quem perdeu o emprego por falta de caixa ou falência e voltou a
/// trabalhar (fixo ou por jornada) em 12 meses; dias de trabalho por adulto-ano (16 a 64) e quem não trabalhou nenhum dia no ano;
/// e a mobilidade social: a posição da casa na riqueza aos 15 anos contra ser dono de oficina e contra a posição aos 40. Só lê.</summary>
public sealed class LaborTally(WorldState world) : IWorldEventSink
{
    private const int DayHours = 8;
    public int Dismissed { get; private set; }
    public int Returned { get; private set; }
    public int NotReturned { get; private set; }
    public double AdultYears { get; private set; }
    public double WorkDays { get; private set; }
    public int IdleAdultYears { get; private set; }
    public int CountedAdults { get; private set; }

    /// <summary>Trabalhava no 12º mês depois da demissão (com emprego, ou uma jornada no mês).</summary>
    public int WorkingAtYear { get; private set; }
    /// <summary>Dias trabalhados nos 12 meses seguintes à demissão, somados.</summary>
    public double DaysAfter { get; private set; }
    public int DayJobs { get; private set; }
    public int MovedForWork { get; private set; }

    /// <summary>Por ano: quantos adultos, em média mensal, estavam sem emprego nem obra e podiam pegar trabalho por dia (com trato ou não), e
    /// quantos tratos por dia houve. Onde não sobra gente não há quem chamar.</summary>
    public List<double> FreeHandsByYear { get; } = [];
    public List<int> DayJobsByYear { get; } = [];
    private int _freeHands, _months, _dayJobsBefore;

    private sealed class Watched { public long Npc, Tick, Hours, HoursAt11; public bool Back, Eleven; }
    private readonly List<Watched> _watch = [];
    private readonly Dictionary<long, int> _hoursThisYear = [];
    private readonly Dictionary<long, long> _hoursEver = [];
    private readonly SortedDictionary<long, double> _rankAt15 = [];
    private readonly HashSet<long> _everOwner = [];
    private readonly List<(double Child, double Grown)> _pairs = [];

    public void Record(WorldEvent evt)
    {
        if (evt.Kind == WorldEventKind.DayJobTaken) DayJobs++;
        if (evt.Kind == WorldEventKind.MovedForWork) MovedForWork++;
        if (evt.Kind != WorldEventKind.Fired || evt.SourceSystem is not ("economy-credit" or "economy-working-capital")) return;
        long npc = long.Parse(evt.Payload.Split('|')[0], CultureInfo.InvariantCulture);
        Dismissed++;
        _watch.Add(new Watched { Npc = npc, Tick = evt.Tick, Hours = _hoursEver.GetValueOrDefault(npc) });
    }

    public void SampleHour()
    {
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.CurrentAction != ActionType.Work) continue;
            // sem emprego nem trato, "trabalhar" é ficar parado: não conta (quem serve em casa alheia trabalha nela, #192)
            if (npc.Employer is null && npc.Service is null && SiteWork.WorkOf(world, npc) is null && DayWork.JobOf(world, npc) is null) continue;
            _hoursThisYear[npc.Id.Value] = _hoursThisYear.GetValueOrDefault(npc.Id.Value) + 1;
            _hoursEver[npc.Id.Value] = _hoursEver.GetValueOrDefault(npc.Id.Value) + 1;
        }
    }

    public void SampleMonth()
    {
        long now = world.CurrentDate.TotalHours, year = world.Calendar.HoursPerYear;
        for (int i = _watch.Count - 1; i >= 0; i--)
        {
            var w = _watch[i];
            var npc = world.FindNpc(new NpcId(w.Npc));
            long ever = _hoursEver.GetValueOrDefault(w.Npc);
            w.Back |= npc is { IsAlive: true } && (npc.Employer is not null || ever - w.Hours >= DayHours);
            if (!w.Eleven && now - w.Tick >= year - year / 12) { w.Eleven = true; w.HoursAt11 = ever; }
            if (now - w.Tick < year && npc is { IsAlive: true }) continue;
            if (w.Back) Returned++; else NotReturned++;
            if (npc is { IsAlive: true } && (npc.Employer is not null || ever - w.HoursAt11 >= DayHours)) WorkingAtYear++;
            DaysAfter += (ever - w.Hours) / (double)DayHours;
            _watch.RemoveAt(i);
        }
        foreach (var w in world.Workplaces)
            if (w.Owner is { } owner) _everOwner.Add(owner.Value);
        _months++;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.Employer is null && DayWork.IsAdult(world, npc) && SiteWork.WorkOf(world, npc) is null && DayWork.KeptFromIt(world, npc, now) is null) _freeHands++;
    }

    public void SampleYear()
    {
        var wealth = new List<(long Id, long Coins)>();
        foreach (var h in world.Households)
        {
            long sum = 0; int members = 0;
            foreach (var id in h.Members)
                if (world.FindNpc(id) is { IsAlive: true } m) { if (m.Service is null) sum += m.Wallet.Amount; members++; } // #192: a soldada do criado é dele
            if (members > 0) wealth.Add((h.Id.Value, sum));
        }
        wealth.Sort((a, b) => a.Coins != b.Coins ? a.Coins.CompareTo(b.Coins) : a.Id.CompareTo(b.Id));
        var rank = new Dictionary<long, double>();
        for (int i = 0; i < wealth.Count; i++) rank[wealth[i].Id] = wealth.Count > 1 ? i / (double)(wealth.Count - 1) : 0.5;

        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            int age = npc.AgeYears(world.CurrentDate);
            if (age is >= 16 and <= 64)
            {
                CountedAdults++;
                int hours = _hoursThisYear.GetValueOrDefault(npc.Id.Value);
                WorkDays += hours / (double)DayHours;
                if (hours == 0) IdleAdultYears++;
            }
            if (npc.Household is not { } home || !rank.TryGetValue(npc.Service?.Origin ?? home.Value, out double r)) continue; // #192: a casa de quem serve é a de onde veio
            if (age == 15 && npc.BirthDate.TotalHours > 0) _rankAt15.TryAdd(npc.Id.Value, r);
            else if (age == 40 && _rankAt15.TryGetValue(npc.Id.Value, out double child)) _pairs.Add((child, r));
        }
        _hoursThisYear.Clear();
        FreeHandsByYear.Add(_freeHands / (double)Math.Max(1, _months));
        DayJobsByYear.Add(DayJobs - _dayJobsBefore);
        (_freeHands, _months, _dayJobsBefore) = (0, 0, DayJobs);
    }

    /// <summary>A posição da casa aos 15 contra a posição aos 40: 0 = o berço não decide nada; 1 = decide tudo.</summary>
    public double MobilityCorrelation => Correlation(_pairs);
    public int MobilityPairs => _pairs.Count;

    /// <summary>De quem nasceu na metade pobre (ou na rica), quantos foram donos de oficina na vida.</summary>
    public (int Children, int Owners) OwnersBornIn(bool poor)
    {
        int n = 0, owners = 0;
        foreach (var (id, r) in _rankAt15)
            if (r < 0.5 == poor) { n++; if (_everOwner.Contains(id)) owners++; }
        return (n, owners);
    }

    /// <summary>Linha <c>trabalho seed=...</c>, chave=valor, para parear braços por seed.</summary>
    public string Line(ulong seed)
    {
        var inv = CultureInfo.InvariantCulture;
        int lowN = 0, highN = 0, lowOwner = 0, highOwner = 0;
        foreach (var (id, r) in _rankAt15)
        {
            bool owner = _everOwner.Contains(id);
            if (r < 0.5) { lowN++; if (owner) lowOwner++; } else { highN++; if (owner) highOwner++; }
        }
        var sb = new StringBuilder();
        sb.Append(inv, $"trabalho seed={seed} demitidos={Dismissed} voltaram12={Returned} nao_voltaram12={NotReturned} no_mes12={WorkingAtYear} dias12={DaysAfter / Math.Max(1, Returned + NotReturned):F1} jornadas={DayJobs} mudaram={MovedForWork}");
        sb.Append(inv, $" dias_adulto_ano={WorkDays / Math.Max(1, CountedAdults):F1} sem_trabalho_no_ano={IdleAdultYears / (double)Math.Max(1, CountedAdults):F4}");
        sb.Append(inv, $" mob_pobre_n={lowN} mob_pobre_dono={lowOwner} mob_rico_n={highN} mob_rico_dono={highOwner} mob_pares={_pairs.Count} mob_corr={Correlation(_pairs):F3}");
        return sb.ToString();
    }

    private static double Correlation(List<(double X, double Y)> pairs)
    {
        if (pairs.Count < 3) return 0;
        double mx = pairs.Average(p => p.X), my = pairs.Average(p => p.Y), xy = 0, xx = 0, yy = 0;
        foreach (var (x, y) in pairs) { xy += (x - mx) * (y - my); xx += (x - mx) * (x - mx); yy += (y - my) * (y - my); }
        return xx <= 0 || yy <= 0 ? 0 : xy / Math.Sqrt(xx * yy);
    }
}
