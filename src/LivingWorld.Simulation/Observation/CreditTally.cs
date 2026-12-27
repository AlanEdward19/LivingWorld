using System.Globalization;
using System.Text;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>Crédito de uma rodada (AD-155): empréstimos por década, por tipo de credor e finalidade; quitados, calotes (e o que o credor
/// perdeu), falências e o que houve com os empregados que ficaram livres (de volta ao trabalho, ainda sem, foram embora ou morreram,
/// um ano depois), demissões por falta de caixa, e a moeda total do mundo (o maior desvio da conservação). Só lê eventos e, no fim do
/// mês, o mundo; fora do relógio da simulação.</summary>
public sealed class CreditTally(WorldState world) : IWorldEventSink
{
    public const int Decades = 10;
    public static readonly string[] Kinds = ["parente", "conhecido", "rico", "cidade"];
    public static readonly string[] Purposes = ["abertura", "giro", "reabertura", "comida"];

    public int[,] Granted { get; } = new int[Decades, Kinds.Length];
    public int[] ByPurpose { get; } = new int[Purposes.Length];
    public long Principal { get; private set; }
    public int Repaid { get; private set; }
    public int Defaulted { get; private set; }
    public long Lost { get; private set; }
    public Dictionary<string, int> DefaultHow { get; } = new(StringComparer.Ordinal);
    public int Bankruptcies { get; private set; }
    public int Freed { get; private set; }
    public int LaidOff { get; private set; }
    public int Reabsorbed { get; private set; }
    public int StillIdle { get; private set; }
    public int Gone { get; private set; }
    public long MaxDrift { get; private set; }

    /// <summary>Empréstimos de comida por tomador (para ver se é a mesma casa rolando dívida).</summary>
    public Dictionary<long, int> FoodBorrowers { get; } = [];
    /// <summary>AD-159: empréstimos de abertura (e de reabertura ou compra) encerrados: quitados e calotes, e as seeds com algum.</summary>
    public int FoundingRepaid { get; private set; }
    public int FoundingDefaulted { get; private set; }
    public int FoundingOpen => _foundingLoans.Count;
    /// <summary>AD-159 (E24): demitidos por falta de caixa que depois abriram ou compraram oficina por conta própria.</summary>
    public int LaidOffFounded { get; private set; }
    private readonly HashSet<long> _laidOff = [];
    private readonly HashSet<string> _foundingLoans = new(StringComparer.Ordinal);
    /// <summary>#903: demitidos por falta de caixa que a mesma oficina já tinha demitido, pelo mesmo motivo, há menos de <see cref="CycleDays"/> dias
    /// (<see cref="LaidOffAgain"/>), ou que ela mesma tinha contratado há menos disso (<see cref="LaidOffFresh"/>); e os meses de oficina de dono aberta.</summary>
    public const int CycleDays = 60;
    public int LaidOffAgain { get; private set; }
    public int LaidOffFresh { get; private set; }
    public int ShopMonths { get; private set; }
    public int Founded { get; private set; }
    public double LaidOffPerShopYear => ShopMonths == 0 ? 0 : LaidOff * (double)world.Calendar.MonthsPerYear / ShopMonths;
    /// <summary>#903: meses de casa com adulto em idade de trabalho, e os em que ninguém dela tem emprego nem oficina há pelo menos dois meses seguidos.</summary>
    public long HomeMonths { get; private set; }
    public long HomeMonthsWithoutIncome { get; private set; }
    private readonly Dictionary<long, int> _monthsWithoutIncome = [];
    private readonly Dictionary<(long Npc, long Shop), long> _hiredAt = [], _laidOffAt = [];
    private long? _initialMoney;
    private readonly List<(long Npc, long Tick)> _watch = [];

    public void Record(WorldEvent evt)
    {
        var p = evt.Payload.Split('|');
        switch (evt.Kind)
        {
            case WorldEventKind.LoanGranted when p.Length >= 7:
                int decade = Math.Clamp((int)(evt.Tick / world.Calendar.HoursPerYear / 10), 0, Decades - 1);
                int kind = Array.IndexOf(Kinds, p[2]);
                if (kind >= 0) Granted[decade, kind]++;
                int purpose = Array.IndexOf(Purposes, p[4]);
                if (purpose >= 0) ByPurpose[purpose]++;
                long who = long.Parse(p[3], CultureInfo.InvariantCulture);
                if (p[4] == "comida") FoodBorrowers[who] = FoodBorrowers.GetValueOrDefault(who) + 1;
                if (p[4] is "abertura" or "reabertura") _foundingLoans.Add(p[0]);
                Principal += long.Parse(p[5], CultureInfo.InvariantCulture);
                break;
            case WorldEventKind.LoanRepaid when p.Length >= 4:
                Repaid++;
                if (_foundingLoans.Remove(p[0])) FoundingRepaid++;
                break;
            case WorldEventKind.LoanDefaulted when p.Length >= 6:
                Defaulted++;
                if (_foundingLoans.Remove(p[0])) FoundingDefaulted++;
                Lost += long.Parse(p[3], CultureInfo.InvariantCulture);
                DefaultHow[p[5]] = DefaultHow.GetValueOrDefault(p[5]) + 1;
                break;
            case WorldEventKind.Hired when p.Length >= 2:
                _hiredAt[Pair(p)] = evt.Tick;
                break;
            case WorldEventKind.VentureFounded when p.Length >= 2:
                Founded++;
                if (_laidOff.Remove(long.Parse(p[1], CultureInfo.InvariantCulture))) LaidOffFounded++;
                break;
            case WorldEventKind.WorkplaceBankrupt:
                Bankruptcies++;
                break;
            case WorldEventKind.Fired when p.Length >= 2 && evt.SourceSystem is "economy-credit" or "economy-working-capital":
                if (evt.SourceSystem == "economy-credit") Freed++; else LaidOff++;
                if (evt.SourceSystem != "economy-credit")
                {
                    _laidOff.Add(long.Parse(p[0], CultureInfo.InvariantCulture));
                    var pair = Pair(p);
                    if (Recent(_laidOffAt, pair, evt.Tick)) LaidOffAgain++;
                    if (Recent(_hiredAt, pair, evt.Tick)) LaidOffFresh++;
                    _laidOffAt[pair] = evt.Tick;
                }
                _watch.Add((long.Parse(p[0], CultureInfo.InvariantCulture), evt.Tick));
                break;
        }
    }

    private static (long, long) Pair(string[] p) => (long.Parse(p[0], CultureInfo.InvariantCulture), long.Parse(p[1], CultureInfo.InvariantCulture));

    private bool Recent(Dictionary<(long, long), long> at, (long, long) pair, long tick) =>
        at.TryGetValue(pair, out long then) && tick - then < CycleDays * (long)world.Calendar.HoursPerDay;

    /// <summary>Fim do mês: quem ficou livre há um ano vira contagem; a moeda total confere com a cunhada e a destruída.</summary>
    public void SampleMonth()
    {
        long now = world.CurrentDate.TotalHours, year = world.Calendar.HoursPerYear;
        for (int i = _watch.Count - 1; i >= 0; i--)
        {
            if (now - _watch[i].Tick < year) continue;
            var npc = world.FindNpc(new NpcId(_watch[i].Npc));
            if (npc is not { IsAlive: true }) Gone++;
            else if (npc.Employer is not null) Reabsorbed++;
            else StillIdle++;
            _watch.RemoveAt(i);
        }

        foreach (var w in world.Workplaces) if (w is { Closed: false, Owner: not null }) ShopMonths++;
        SampleHomes();

        long total = world.MoneyDestroyed.Amount - world.MoneyMinted.Amount;
        foreach (var n in world.Npcs) total += n.Wallet.Amount;
        foreach (var w in world.Workplaces) total += w.Treasury.Amount;
        foreach (var c in world.Cities) total += c.Treasury.Amount;
        if (world.Ground is { } ground) foreach (var b in ground.Builds) total += b.Escrow; // o que está separado para a oficina em obra
        _initialMoney ??= total;
        MaxDrift = Math.Max(MaxDrift, Math.Abs(total - _initialMoney.Value));
    }

    /// <summary>#903: uma linha por semente, só <c>chave=valor</c>.</summary>
    public string SeedLine(ulong seed) => string.Create(CultureInfo.InvariantCulture,
        $"demissao seed={seed} por_caixa={LaidOff} por_oficina_ano={LaidOffPerShopYear:F3} de_novo_60d={LaidOffAgain} recem_contratado_60d={LaidOffFresh} oficina_meses={ShopMonths} abertos={Founded} falencias={Bankruptcies} casa_meses={HomeMonths} casa_meses_sem_renda={HomeMonthsWithoutIncome}");

    private void SampleHomes()
    {
        var owners = world.Workplaces.Where(w => w is { Closed: false, Owner: not null }).Select(w => w.Owner!.Value).ToHashSet();
        foreach (var home in world.Households)
        {
            bool adult = false, income = false;
            foreach (var id in home.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true } npc) continue;
                adult |= world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))
                    && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult;
                income |= npc.Employer is not null || owners.Contains(id);
            }
            if (!adult || income) { _monthsWithoutIncome.Remove(home.Id.Value); if (adult) HomeMonths++; continue; }
            HomeMonths++;
            int months = _monthsWithoutIncome[home.Id.Value] = _monthsWithoutIncome.GetValueOrDefault(home.Id.Value) + 1;
            if (months >= 2) HomeMonthsWithoutIncome++;
        }
    }

    public static string Summarize(IReadOnlyList<CreditTally> runs)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        int granted = runs.Sum(r => r.ByPurpose.Sum());
        int seedsWith = runs.Count(r => r.ByPurpose.Sum() > 0);
        int closed = runs.Sum(r => r.Repaid + r.Defaulted);
        sb.AppendLine(inv, $"credito emprestimos={granted} seeds_com_algum={seedsWith}/{runs.Count} principal_medio={(granted > 0 ? runs.Sum(r => r.Principal) / (double)granted : 0):F0} finalidade[{string.Join(' ', Purposes.Select((p, i) => $"{p}={runs.Sum(r => r.ByPurpose[i])}"))}]");
        sb.AppendLine(inv, $"  quitados={runs.Sum(r => r.Repaid)} calotes={runs.Sum(r => r.Defaulted)} (taxa={(closed > 0 ? 100.0 * runs.Sum(r => r.Defaulted) / closed : 0):F1}% dos encerrados) perdido_pelos_credores={runs.Sum(r => r.Lost)} como[{string.Join(' ', runs.SelectMany(r => r.DefaultHow).GroupBy(k => k.Key).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Sum(x => x.Value)}"))}]");
        sb.AppendLine(inv, $"  falencias={runs.Sum(r => r.Bankruptcies)} empregados_liberados={runs.Sum(r => r.Freed)} demitidos_por_caixa={runs.Sum(r => r.LaidOff)} um_ano_depois: trabalhando={runs.Sum(r => r.Reabsorbed)} sem_trabalho={runs.Sum(r => r.StillIdle)} partiram_ou_morreram={runs.Sum(r => r.Gone)} demitidos_que_abriram={runs.Sum(r => r.LaidOffFounded)}");
        sb.AppendLine(inv, $"  ciclo: demitidos_de_novo_60d={runs.Sum(r => r.LaidOffAgain)} contratados_ha_menos_de_60d={runs.Sum(r => r.LaidOffFresh)} oficina_ano={runs.Sum(r => r.ShopMonths) / 12.0:F0}");
        sb.Append("  por decada (parente/conhecido/rico/cidade):");
        for (int d = 0; d < Decades; d++)
            sb.Append(inv, $" {d * 10}:{string.Join('/', Enumerable.Range(0, Kinds.Length).Select(k => runs.Sum(r => r.Granted[d, k])))}");
        sb.AppendLine();
        var food = runs.SelectMany(r => r.FoodBorrowers.Values).OrderBy(x => x).ToList();
        sb.AppendLine(inv, $"  comida: tomadores_distintos={food.Count} emprestimos_por_tomador media={(food.Count > 0 ? food.Average() : 0):F1} mediana={(food.Count > 0 ? food[food.Count / 2] : 0)} p90={(food.Count > 0 ? food[food.Count * 9 / 10] : 0)} max={(food.Count > 0 ? food[^1] : 0)}");
        sb.AppendLine(inv, $"  abertura/reabertura: seeds_com_algum={runs.Count(r => r.ByPurpose[0] + r.ByPurpose[2] > 0)}/{runs.Count} quitados={runs.Sum(r => r.FoundingRepaid)} calotes={runs.Sum(r => r.FoundingDefaulted)} em_aberto_no_fim={runs.Sum(r => r.FoundingOpen)}");
        sb.AppendLine(inv, $"  moeda_total desvio_maximo={runs.Max(r => r.MaxDrift)} (0 = conservada)");
        return sb.ToString();
    }
}
