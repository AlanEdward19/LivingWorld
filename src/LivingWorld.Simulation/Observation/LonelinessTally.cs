using System.Globalization;
using System.Text;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>#489 (AD-358): solidão que não depende de poucas pessoas. A soma de horas com solidão de 0,5 ou mais (<c>solidao_h</c>, AD-186)
/// é de cauda pesada: meia dúzia de pessoas faz a soma inteira de uma semente. Aqui cada pessoa conta uma vez: a solidão média dela, a fração
/// das horas dela que passou sentindo-se só (0,2, o limiar de sair atrás de gente) e se teve dia de solidão; e a fração de pessoa-dias com
/// solidão. Separado em quem mora só (único membro da casa, ou sem casa) e quem mora acompanhado: o mesmo adulto entra nos dois grupos se
/// trocou de casa. Amostra de hora em hora, adultos (16+); só lê o mundo.</summary>
public sealed class LonelinessTally(WorldState? world = null)
{
    /// <summary>Limiar de "sente-se só" (o de sair atrás de companhia, <c>SeekCompanyLoneliness</c>) e o de solidão crônica (AD-186).</summary>
    public const double Lonely = 0.2, Chronic = 0.5;

    /// <summary>Uma pessoa entra na estatística do grupo depois de tantos dias nele (menos que isso é passagem, não modo de viver).</summary>
    public const int MinDays = 30;

    private sealed class Acc
    {
        public long Hours, H02, H05, Day = -1, Days, Days02, Days05;
        public double SumL, SumDeficit, DayMax;

        public void CloseDay()
        {
            if (Day < 0) return;
            Days++;
            if (DayMax >= Lonely) Days02++;
            if (DayMax >= Chronic) Days05++;
        }
    }

    private readonly Dictionary<(long Id, bool Alone), Acc> _people = [];
    private readonly Dictionary<long, int> _members = [];
    public long MeasureFromTick { get; init; }
    public int HoursPerDay { get; init; } = 24;

    /// <summary>Uma hora de uma pessoa: solidão (0–1) e a falta de convívio (100 menos a necessidade social).</summary>
    public void Add(long id, bool alone, long hour, double loneliness, double socialDeficit)
    {
        if (!_people.TryGetValue((id, alone), out var a)) _people[(id, alone)] = a = new Acc();
        long day = hour / Math.Max(1, HoursPerDay);
        if (a.Day != day) { a.CloseDay(); a.Day = day; a.DayMax = 0; }
        a.Hours++;
        a.SumL += loneliness;
        a.SumDeficit += socialDeficit;
        if (loneliness >= Lonely) a.H02++;
        if (loneliness >= Chronic) a.H05++;
        if (loneliness > a.DayMax) a.DayMax = loneliness;
    }

    public void SampleHour()
    {
        var w = world ?? throw new InvalidOperationException("sem mundo");
        long now = w.CurrentDate.TotalHours;
        if (now < MeasureFromTick || !w.NeedsRules.Psyche.Enabled) return;
        var alive = w.AliveNpcIndex.Alive;
        _members.Clear();
        foreach (var npc in alive)
            if (npc.Household is { } h) _members[h.Value] = _members.GetValueOrDefault(h.Value) + 1;
        foreach (var npc in alive)
        {
            if (npc.AgeYears(w.CurrentDate) < 16) continue;
            bool alone = npc.Household is not { } hh || _members.GetValueOrDefault(hh.Value) <= 1
                || w.FindHousehold(hh) is not { IsHomeless: false };
            Add(npc.Id.Value, alone, now, LivingWorld.Simulation.Cognition.PsycheMechanic.AffectOf(w, npc, now).Loneliness, 100 - npc.SocialAt(now));
        }
    }

    /// <summary>O retrato de um grupo: pessoas (com <see cref="MinDays"/> dias ou mais nele), mediana e p90 da solidão média por pessoa, mediana e
    /// p90 da fração das horas com solidão de 0,2+, fração das pessoas que passaram 5% ou mais das horas assim, fração com algum dia de 0,5+,
    /// fração de pessoa-dias com 0,2+ e 0,5+ (de todas as pessoas do grupo), e a mediana da falta de convívio média.</summary>
    public sealed record Group(int People, long PersonDays, double MeanMedian, double MeanP90, double Share02Median, double Share02P90,
        double People02, double PeopleDay05, double Days02, double Days05, double DeficitMedian);

    public Group Stats(bool alone)
    {
        var who = new List<Acc>();
        long days = 0, d02 = 0, d05 = 0;
        foreach (var ((_, a), acc) in _people)
        {
            if (a != alone) continue;
            // o dia aberto conta como fechado, sem mexer no acumulador (a medida pode seguir)
            long od = acc.Days + (acc.Day >= 0 ? 1 : 0);
            long o02 = acc.Days02 + (acc.Day >= 0 && acc.DayMax >= Lonely ? 1 : 0), o05 = acc.Days05 + (acc.Day >= 0 && acc.DayMax >= Chronic ? 1 : 0);
            days += od; d02 += o02; d05 += o05;
            if (acc.Hours >= MinDays * (long)Math.Max(1, HoursPerDay)) who.Add(acc);
        }
        if (who.Count == 0) return new Group(0, days, 0, 0, 0, 0, 0, 0, days == 0 ? 0 : d02 / (double)days, days == 0 ? 0 : d05 / (double)days, 0);
        var mean = who.Select(p => p.SumL / p.Hours).OrderBy(x => x).ToList();
        var share = who.Select(p => p.H02 / (double)p.Hours).OrderBy(x => x).ToList();
        var deficit = who.Select(p => p.SumDeficit / p.Hours).OrderBy(x => x).ToList();
        int dayWith05 = who.Count(p => p.Days05 > 0 || (p.Day >= 0 && p.DayMax >= Chronic));
        return new Group(who.Count, days, Quantile(mean, 0.5), Quantile(mean, 0.9), Quantile(share, 0.5), Quantile(share, 0.9),
            share.Count(s => s >= 0.05) / (double)who.Count, dayWith05 / (double)who.Count, d02 / (double)days, d05 / (double)days, Quantile(deficit, 0.5));
    }

    /// <summary>Quantil por interpolação linear numa lista já ordenada.</summary>
    public static double Quantile(IReadOnlyList<double> sorted, double q)
    {
        if (sorted.Count == 0) return 0;
        double pos = q * (sorted.Count - 1);
        int lo = (int)Math.Floor(pos), hi = Math.Min(sorted.Count - 1, lo + 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }

    /// <summary>Uma linha por grupo: <c>solidao seed=S grupo=so|acomp chave=valor...</c> (para parear a mesma semente em dois braços,
    /// <c>scripts/paired-loneliness.py</c>).</summary>
    public string Lines(string label)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        foreach (bool alone in new[] { true, false })
        {
            var g = Stats(alone);
            sb.AppendLine(inv, $"solidao {label} grupo={(alone ? "so" : "acomp")} pessoas={g.People} pessoa_dias={g.PersonDays} media_med={g.MeanMedian:F4} media_p90={g.MeanP90:F4} " +
                $"frac02_med={g.Share02Median:F4} frac02_p90={g.Share02P90:F4} pessoas02={g.People02:F4} pessoas_dia05={g.PeopleDay05:F4} dias02={g.Days02:F4} dias05={g.Days05:F4} falta_convivio_med={g.DeficitMedian:F2}");
        }
        return sb.ToString();
    }
}
