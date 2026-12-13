using System.Globalization;
using System.Text;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#253/#282: a cidade está viva? Diagnóstico sem asserção dos mundos do menu, hora a hora: entropia de onde as pessoas
/// estão (bits, por célula), a célula e o prédio mais cheios, o pico de trabalhadores num mesmo local, a dispersão das horas de
/// começo do turno, as horas de ida ao trabalho, quem está à toa fora de casa ou parado no mesmo lugar há um dia, e a ocupação
/// de lojas (fregueses) e de ruas (em viagem). Rode com <c>LW_LIVING_CITY_OUT=arquivo bash scripts/test.sh --project integration
/// --filter LivingCityReport</c>; <c>LW_LIVING_CITY_PERIODS</c>, <c>LW_LIVING_CITY_SEEDS</c> e <c>LW_LIVING_CITY_DAYS</c> (padrão 14,
/// depois de 7 de aquecimento) restringem.</summary>
[Trait("Category", "Report")]
public class LivingCityReport
{
    [Fact]
    public void LivingCityReport_writes_the_numbers()
    {
        var path = Environment.GetEnvironmentVariable("LW_LIVING_CITY_OUT");
        if (string.IsNullOrEmpty(path)) return;
        var periods = (Environment.GetEnvironmentVariable("LW_LIVING_CITY_PERIODS") ?? "cidade-media,grande-metropole").Split(',');
        var seeds = (Environment.GetEnvironmentVariable("LW_LIVING_CITY_SEEDS") ?? "2,7").Split(',').Select(ulong.Parse).ToList();
        int days = int.Parse(Environment.GetEnvironmentVariable("LW_LIVING_CITY_DAYS") ?? "14", CultureInfo.InvariantCulture);
        var blocks = new string[periods.Length * seeds.Count];
        Parallel.For(0, blocks.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            string period = periods[i / seeds.Count];
            ulong seed = seeds[i % seeds.Count];
            var (world, clock) = MenuWorlds.Load(period, seed);
            int hpd = world.Calendar.HoursPerDay;
            clock.Run(world, 7 * hpd);
            var probe = new LivingCityProbe(world);
            for (int h = 0; h < days * hpd; h++) { clock.Run(world, 1); probe.SampleHour(); }
            blocks[i] = probe.Report($"{period} seed={seed} dias={days}");
        });
        File.WriteAllText(path, string.Join(Environment.NewLine, blocks));
    }
}

/// <summary>A amostra hora a hora do <see cref="LivingCityReport"/> (só lê o mundo).</summary>
public sealed class LivingCityProbe(WorldState world)
{
    private readonly int _hpd = world.Calendar.HoursPerDay;
    private readonly double[] _entropy = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakCell = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakBuilding = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakWorkplace = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakBlock = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakWide = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakCrew = new double[world.Calendar.HoursPerDay];
    private readonly double[] _peakField = new double[world.Calendar.HoursPerDay];
    private readonly double[] _awake = new double[world.Calendar.HoursPerDay];
    private readonly double[] _working = new double[world.Calendar.HoursPerDay];
    private readonly double[] _sleeping = new double[world.Calendar.HoursPerDay];
    private readonly double[] _travel = new double[world.Calendar.HoursPerDay];
    private readonly double[] _aimless = new double[world.Calendar.HoursPerDay]; // #353: em viagem sem motivo (a utilidade escolheu Travel: a solidão crítica, #406)
    private readonly double[] _shoppers = new double[world.Calendar.HoursPerDay];
    private readonly double[] _idleOut = new double[world.Calendar.HoursPerDay];
    private readonly double[] _alive = new double[world.Calendar.HoursPerDay];
    private readonly int[] _samples = new int[world.Calendar.HoursPerDay];
    private readonly long[] _workStarts = new long[world.Calendar.HoursPerDay];
    private readonly double[] _blockEntropy = new double[world.Calendar.HoursPerDay];
    private readonly Dictionary<long, long> _startedDay = [];
    private readonly Dictionary<long, (CellCoord Loc, long Since, ActionType? Act, int TravelRun)> _last = [];
    private readonly List<int> _commutes = [];
    private long _stuckPersonHours, _personHours;

    public void SampleHour()
    {
        int hod = world.CurrentDate.Hour;
        long now = world.CurrentDate.TotalHours;
        var perCell = new Dictionary<CellCoord, int>();
        var perBuilding = new Dictionary<long, int>();
        var perWorkplace = new Dictionary<long, int>();
        var perBlock = new Dictionary<(int, int), int>();
        var perWide = new Dictionary<(int, int), int>(); // #253: acordados num quadrado de 10×10 células (15 m)
        var perCrew = new Dictionary<(long, int, int), int>(); // #253: a turma do mesmo empregador trabalhando no mesmo quadrado de 15 m
        var perField = new Dictionary<(long, int, int), int>(); // AD-291: quem trabalha no mesmo campo da lavoura (o lugar onde a turma está)
        var workLocations = new HashSet<CellCoord>(world.Workplaces.Select(w => w.Location));
        int alive = 0, working = 0, sleeping = 0, travel = 0, shoppers = 0, idleOut = 0, awake = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            alive++;
            var act = npc.CurrentAction;
            perCell[npc.CurrentLocation] = perCell.GetValueOrDefault(npc.CurrentLocation) + 1;
            if (npc.Interior is { } inside) perBuilding[inside.Building.Value] = perBuilding.GetValueOrDefault(inside.Building.Value) + 1;
            var pose = npc.CurrentLocation; // onde o corpo aparece: o posto (ou a cama) dentro do prédio; senão a célula do lugar
            if (npc.Interior is { } at && world.FindBuilding(at.Building) is { Position: { } origin }) pose = new CellCoord(origin.X + at.LocalCell.X, origin.Y + at.LocalCell.Y);
            var block = (Math.DivRem(pose.X, 3).Quotient - (pose.X < 0 ? 1 : 0), Math.DivRem(pose.Y, 3).Quotient - (pose.Y < 0 ? 1 : 0));
            if (act != ActionType.Sleep) perBlock[block] = perBlock.GetValueOrDefault(block) + 1;
            var wide = (Math.DivRem(pose.X, 10).Quotient - (pose.X < 0 ? 1 : 0), Math.DivRem(pose.Y, 10).Quotient - (pose.Y < 0 ? 1 : 0));
            if (act != ActionType.Sleep) perWide[wide] = perWide.GetValueOrDefault(wide) + 1;
            if (act == ActionType.Work && npc.Employer is { } crewOf) perCrew[(crewOf.Value, wide.Item1, wide.Item2)] = perCrew.GetValueOrDefault((crewOf.Value, wide.Item1, wide.Item2)) + 1;
            var home = npc.Household is { } hh ? world.FindHousehold(hh) : null;
            bool atHome = home is { IsHomeless: false } && home.Location == npc.CurrentLocation;
            if (act == ActionType.Sleep) sleeping++; else awake++;
            if (act == ActionType.Work)
            {
                working++;
                if (npc.Employer is { } e) perWorkplace[e.Value] = perWorkplace.GetValueOrDefault(e.Value) + 1;
                if (npc.Employer is { } fe && world.FindWorkplace(fe) is { } fwp && npc.Interior is { } fin && fwp.Building == fin.Building && world.FindBuilding(fin.Building) is { Position: { } fo } fb
                    && LivingWorld.Simulation.Cities.WorkStands.FieldOf(world, fb, fwp, new CellCoord(fo.X + fin.LocalCell.X, fo.Y + fin.LocalCell.Y)) is { } field)
                    perField[(fe.Value, field.Item1, field.Item2)] = perField.GetValueOrDefault((fe.Value, field.Item1, field.Item2)) + 1;
            }
            if (act == ActionType.Travel) travel++;
            if (act == ActionType.Travel && npc.TravelPurpose is null) _aimless[hod]++;
            if (act is not (ActionType.Work or ActionType.Sleep or ActionType.Travel) && workLocations.Contains(npc.CurrentLocation)
                && (npc.Employer is not { } emp || world.FindWorkplace(emp)?.Location != npc.CurrentLocation)) shoppers++;
            if (act == ActionType.Idle && !atHome) idleOut++;

            _personHours++;
            if (_last.TryGetValue(npc.Id.Value, out var prev))
            {
                if (act == ActionType.Work && prev.Act != ActionType.Work && _startedDay.GetValueOrDefault(npc.Id.Value, -1) != now / _hpd)
                {
                    _startedDay[npc.Id.Value] = now / _hpd; // o primeiro começo de turno da pessoa no dia (a volta de uma pausa não conta)
                    _workStarts[hod]++;
                    if (prev.TravelRun > 0 || prev.Loc != npc.CurrentLocation) _commutes.Add(prev.TravelRun); // #353: a ida que chegou no mesmo tick conta 0 h
                }
                long since = prev.Loc == npc.CurrentLocation ? prev.Since : now;
                if (now - since >= _hpd && !atHome && act != ActionType.Sleep) _stuckPersonHours++;
                int run = act == ActionType.Travel && npc.TravelPurpose == ActionType.Work ? prev.TravelRun + 1 : 0;
                _last[npc.Id.Value] = (npc.CurrentLocation, since, act, run);
            }
            else _last[npc.Id.Value] = (npc.CurrentLocation, now, act, 0);
        }

        _entropy[hod] += Entropy(perCell.Values, alive);
        _peakCell[hod] += perCell.Count == 0 ? 0 : perCell.Values.Max();
        _peakBuilding[hod] += perBuilding.Count == 0 ? 0 : perBuilding.Values.Max();
        _peakWorkplace[hod] += perWorkplace.Count == 0 ? 0 : perWorkplace.Values.Max();
        _peakBlock[hod] += perBlock.Count == 0 ? 0 : perBlock.Values.Max();
        _peakWide[hod] += perWide.Count == 0 ? 0 : perWide.Values.Max();
        _peakCrew[hod] += perCrew.Count == 0 ? 0 : perCrew.Values.Max();
        _peakField[hod] += perField.Count == 0 ? 0 : perField.Values.Max();
        _blockEntropy[hod] += Entropy(perBlock.Values, perBlock.Values.Sum());
        _alive[hod] += alive; _awake[hod] += awake; _working[hod] += working; _sleeping[hod] += sleeping; _travel[hod] += travel;
        _shoppers[hod] += shoppers; _idleOut[hod] += idleOut;
        _samples[hod]++;
    }

    private static double Entropy(IEnumerable<int> counts, int total)
    {
        if (total == 0) return 0;
        double h = 0;
        foreach (int c in counts.OrderBy(c => c))
        {
            if (c == 0) continue; // 0·log 0 = 0 (era NaN quando uma hora não tinha começo de turno)
            double p = (double)c / total;
            h -= p * Math.Log2(p);
        }
        return h;
    }

    public string Report(string title)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine($"== {title}");
        sb.AppendLine("hora vivos acordados dormindo trabalhando viagem fregueses atoaFora entropiaBits picoCelula picoPredio picoLocalTrabalho picoBloco3x3Acordados entropiaBlocosAcordados");
        double entropySum = 0, wakingEntropy = 0, blockWaking = 0, blockPeakWork = 0, widePeakWork = 0, crewPeakWork = 0, fieldPeakWork = 0; int wakingHours = 0;
        for (int h = 0; h < _hpd; h++)
        {
            double n = Math.Max(1, _samples[h]);
            entropySum += _entropy[h] / n;
            if (h is >= 8 and <= 20) { wakingEntropy += _entropy[h] / n; blockWaking += _blockEntropy[h] / n; blockPeakWork = Math.Max(blockPeakWork, _peakBlock[h] / n); widePeakWork = Math.Max(widePeakWork, _peakWide[h] / n); crewPeakWork = Math.Max(crewPeakWork, _peakCrew[h] / n); fieldPeakWork = Math.Max(fieldPeakWork, _peakField[h] / n); wakingHours++; }
            sb.AppendLine(string.Format(inv, "{0,2} {1,6:F0} {2,6:F0} {3,6:F0} {4,6:F0} {5,6:F0} {6,6:F1} {7,6:F1} {8,6:F2} {9,6:F1} {10,6:F1} {11,6:F1} {12,6:F1} {13,6:F2}",
                h, _alive[h] / n, _awake[h] / n, _sleeping[h] / n, _working[h] / n, _travel[h] / n, _shoppers[h] / n, _idleOut[h] / n,
                _entropy[h] / n, _peakCell[h] / n, _peakBuilding[h] / n, _peakWorkplace[h] / n, _peakBlock[h] / n, _blockEntropy[h] / n));
        }
        long starts = _workStarts.Sum();
        double startEntropy = Entropy(_workStarts.Select(s => (int)s), (int)starts);
        var sorted = _commutes.OrderBy(c => c).ToList();
        string Pct(double q) => sorted.Count == 0 ? "-" : sorted[(int)Math.Min(sorted.Count - 1, q * sorted.Count)].ToString(inv);
        sb.AppendLine(string.Format(inv,
            "resumo: entropiaMedia={0:F2} entropia08a20={1:F2} entropiaBlocos08a20={10:F2} picoBloco08a20={11:F1} picoLocalTrabalhoMax={2:F1} primeirosTurnosDoDia={3} entropiaComecoTurnoBits={4:F2} horasComecoTurno={5} idaHoras(p50/p90/max)={6}/{7}/{8} paradosMesmoLugar24h={9:P2} picoQuadrado15m08a20={12:F1} picoTurma15m08a20={13:F1} picoCampo08a20={14:F1}",
            entropySum / _hpd, wakingEntropy / Math.Max(1, wakingHours),
            Enumerable.Range(0, _hpd).Max(h => _peakWorkplace[h] / Math.Max(1, _samples[h])), starts, startEntropy,
            string.Join(',', Enumerable.Range(0, _hpd).Where(h => _workStarts[h] > 0).Select(h => $"{h}:{_workStarts[h]}")),
            Pct(0.5), Pct(0.9), sorted.Count == 0 ? "-" : sorted[^1].ToString(inv), (double)_stuckPersonHours / Math.Max(1, _personHours),
            blockWaking / Math.Max(1, wakingHours), blockPeakWork, widePeakWork, crewPeakWork, fieldPeakWork));
        var byWorkplace = world.Workplaces.GroupBy(w => w.LocationType.Id)
            .Select(g => $"tipo{g.Key}: locais={g.Count()} vagas={g.Sum(w => w.MaxVacancies)} empregados={g.Sum(w => w.Employees.Count)} maxPorLocal={g.Max(w => w.Employees.Count)}");
        sb.AppendLine("locais: " + string.Join(" | ", byWorkplace));
        var minutes = new List<double>();
        var ticks = new List<long>();
        var dryTicks = new List<long>();
        var hourly = new List<long>(); // #353: o que a ida ocupa no passo de hora cheia (com a sobra de cada pessoa)
        foreach (var npc in world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value))
            if (npc.Employer is { } e && world.FindWorkplace(e) is { } work && npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home)
            {
                minutes.Add(LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, npc, home.Location, work.Location, 1.0) / 60_000.0);
                ticks.Add(LivingWorld.Simulation.Emergence.Mobility.TravelTicks(world, npc, home.Location, work.Location, 1.0)); // a ida em horas cheias, com o chão do dia
                dryTicks.Add(LivingWorld.Simulation.Emergence.Mobility.TravelTicks(world, npc, home.Location, work.Location, 1.0, weather: false));
                hourly.Add(LivingWorld.Simulation.Emergence.Mobility.HourlyTicks(world, npc, home.Location, work.Location, 1.0));
            }
        minutes.Sort();
        ticks.Sort();
        dryTicks.Sort();
        hourly.Sort();
        string T(List<long> l, double q) => l.Count == 0 ? "-" : l[(int)Math.Min(l.Count - 1, q * l.Count)].ToString(inv);
        sb.AppendLine($"idaTicks(p50/p90/max)={T(ticks, 0.5)}/{T(ticks, 0.9)}/{T(ticks, 1)} semChao={T(dryTicks, 0.5)}/{T(dryTicks, 0.9)}/{T(dryTicks, 1)} passoHora={T(hourly, 0.5)}/{T(hourly, 0.9)}/{T(hourly, 1)} viagem16a19={Enumerable.Range(Math.Min(16, _hpd - 4), 4).Average(h => _travel[h] / Math.Max(1, _samples[h])).ToString("F1", inv)} semMotivo={Enumerable.Range(Math.Min(16, _hpd - 4), 4).Average(h => _aimless[h] / Math.Max(1, _samples[h])).ToString("F1", inv)}");
        string M(double q) => minutes.Count == 0 ? "-" : minutes[(int)Math.Min(minutes.Count - 1, q * minutes.Count)].ToString("F1", inv);
        sb.AppendLine($"idaMinutos(p50/p90/max)={M(0.5)}/{M(0.9)}/{M(1)} luzDoDiaMin={(world.Weather is { } w ? w.DaylightMinutes : -1)} dia={world.CurrentDate.TotalHours / _hpd}");
        return sb.ToString();
    }
}
