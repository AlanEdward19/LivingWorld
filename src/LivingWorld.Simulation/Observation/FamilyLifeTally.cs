using System.Globalization;
using System.Text;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Trades;

namespace LivingWorld.Simulation.Observation;

/// <summary>Medida da vida familiar de uma rodada (AD-136): uniões e como acabam, casos, filhos de outro pai, recasamentos,
/// crianças que moraram em mais de uma casa, irmãos criados separados e quem segue o ofício de quem o criou. Só lê o mundo
/// (no evento e na amostra mensal); nada é escrito, o hash é o mesmo com ou sem ela.</summary>
public sealed class FamilyLifeTally(WorldState world)
{
    /// <summary>Idade da amostra do ofício da casa e da comparação (anos).</summary>
    public const int RearerSampleAge = 12, CompareAge = 25;

    /// <summary>Meses de infância em casas diferentes para o par de irmãos contar como criado separado.</summary>
    public const int ApartMonths = 12;

    private readonly Dictionary<(long, long), long> _openUnions = [];
    private readonly HashSet<long> _everMarried = [];
    private readonly Dictionary<long, HashSet<long>> _homes = [];
    private readonly HashSet<long> _stepchildren = [];
    private readonly Dictionary<(long, long), (int Overlap, int Apart, bool Half)> _siblingPairs = [];
    private readonly Dictionary<long, (int Profession, double Pressure)> _rearer = [];
    private readonly HashSet<long> _compared = [];

    public long Marriages, Remarriages, EndedByDeath, Births, BirthsToMarried, OtherFatherBirths;
    public double UnionYearsEnded;
    public List<(double Husband, double Wife)> SpouseAges { get; } = [];
    public List<(double Husband, double Wife)> SpouseUpbringing { get; } = [];
    public long UnionsEnded;
    public Dictionary<string, long> EndedByMode { get; } = [];
    public long Affairs, AffairsDiscovered;

    /// <summary>Casais em que um bateu no outro (AD-162) e quantos deles se separaram em vida depois da agressão.</summary>
    public long AssaultedCouples, EndedAfterAssault;
    private readonly HashSet<(long, long)> _assaulted = [];
    public Dictionary<string, long> AffairOutcomes { get; } = [];
    private readonly HashSet<long> _hadAffair = [];

    /// <summary>#173: quem casou alguma vez no mundo e quantos deles tiveram um caso na vida, por sexo (a medida das pesquisas).</summary>
    public (int Ever, int HadAffair) AffairPrevalence(Sex sex)
    {
        int ever = 0, had = 0;
        foreach (long id in _everMarried)
        {
            if (world.FindNpc(new NpcId(id)) is not { } npc || npc.Sex != sex) continue;
            ever++;
            if (_hadAffair.Contains(id)) had++;
        }
        return (ever, had);
    }
    public long FollowCompared, Followed, HighPressureCompared, HighPressureFollowed, LowPressureCompared, LowPressureFollowed;
    /// <summary>AD-163 (backlog 08 item 8): soma, por jovem comparado, da parte dos adultos com ofício que têm o ofício da casa
    /// naquele mês — quantos seguiriam o ofício da casa por acaso, só pelo mercado de trabalho da vila.</summary>
    public double FollowByChance;
    private readonly Dictionary<int, double> _professionShare = [];
    public long VocationChoices, VocationChoicesPressured;

    /// <summary>Idade no primeiro casamento de quem nasceu no mundo (AD-145), por sexo, a partir de <see cref="MeasureFromTick"/>.</summary>
    public List<double> FirstMarriageAgeWomen { get; } = [];
    public List<double> FirstMarriageAgeMen { get; } = [];

    /// <summary>Mulheres nascidas no mundo que chegaram aos <see cref="CelibacyAge"/> anos, e quantas nunca casaram (AD-145).</summary>
    public long WomenAtCelibacyAge, WomenNeverMarried, MenAtCelibacyAge, MenNeverMarried;
    public const int CelibacyAge = 50;
    private readonly HashSet<long> _celibacyCounted = [];

    /// <summary>Emigrantes (AD-145): para fora do mundo e para outra cidade, e a idade na partida.</summary>
    public long EmigratedOut, EmigratedToCity;
    public List<double> EmigrantAges { get; } = [];

    public long MeasureFromTick { get; set; }

    /// <summary>Pressão do ofício da casa acima da qual o jovem conta como "pressão alta" na medida.</summary>
    public double HighPressureCut { get; init; } = 0.7;

    public void Record(WorldEvent evt)
    {
        var p = evt.Payload.Split('|');
        switch (evt.Kind)
        {
            case WorldEventKind.Marriage:
                long a = Id(p[0]), b = Id(p[1]);
                Marriages++;
                FirstMarriage(a, evt.Tick);
                FirstMarriage(b, evt.Tick);
                if (_everMarried.Contains(a) || _everMarried.Contains(b)) Remarriages++;
                _everMarried.Add(a);
                _everMarried.Add(b);
                _openUnions[Key(a, b)] = evt.Tick;
                if (world.FindNpc(new NpcId(a)) is { } na && world.FindNpc(new NpcId(b)) is { } nb)
                {
                    var (h, w) = na.Sex == Sex.Male ? (na, nb) : (nb, na);
                    SpouseAges.Add((h.AgeYears(world.CurrentDate), w.AgeYears(world.CurrentDate)));
                    SpouseUpbringing.Add((h.Upbringing, w.Upbringing));
                }
                return;
            case WorldEventKind.Emigrated:
                if (evt.Tick < MeasureFromTick) return;
                if (p.Length > 1 && p[1] == "fora") EmigratedOut++; else EmigratedToCity++;
                if (world.FindNpc(new NpcId(Id(p[0])))?.BirthDate is { } born)
                    EmigrantAges.Add((evt.Tick - born.TotalHours) / (double)world.Calendar.HoursPerYear);
                return;
            case WorldEventKind.ServiceEnded:
                if (evt.Tick < MeasureFromTick) return;
                ServiceEnds++;
                ServiceYears += double.Parse(p[2], CultureInfo.InvariantCulture);
                return;
            case WorldEventKind.DowryPaid:
                if (evt.Tick < MeasureFromTick) return;
                Dowries++;
                DowryCoins += Id(p[3]);
                return;
            case WorldEventKind.UnionEnded:
                if (p[2] != "morte" && _openUnions.ContainsKey(Key(Id(p[0]), Id(p[1]))) && _assaulted.Contains(Key(Id(p[0]), Id(p[1]))))
                    EndedAfterAssault++;
                Close(Key(Id(p[0]), Id(p[1])), evt.Tick, p[2]);
                return;
            case WorldEventKind.DomesticViolence when p.Length > 2 && p[2] == "conjuge":
                if (_assaulted.Add(Key(Id(p[0]), Id(p[1])))) AssaultedCouples++;
                return;
            case WorldEventKind.AffairStarted:
                Affairs++;
                _hadAffair.Add(Id(p[0]));
                _hadAffair.Add(Id(p[1]));
                return;
            case WorldEventKind.AffairDiscovered:
                AffairsDiscovered++;
                AffairOutcomes[p[3]] = AffairOutcomes.GetValueOrDefault(p[3]) + 1;
                return;
            case WorldEventKind.VocationChosen:
                VocationChoices++;
                if (p[3] == "1") VocationChoicesPressured++;
                return;
            case WorldEventKind.Birth when evt.SourceSystem == YearEventTally.BirthSource:
                Births++;
                if (world.FindNpc(new NpcId(Id(p[1])))?.Spouse is { } husband)
                {
                    BirthsToMarried++;
                    if (husband.Value != Id(p[2])) OtherFatherBirths++;
                }
                return;
            case WorldEventKind.Death or WorldEventKind.Starvation or WorldEventKind.Dehydration
                or WorldEventKind.Exhaustion or WorldEventKind.Disease or WorldEventKind.MaternalDeath
                or WorldEventKind.Accident or WorldEventKind.OldAge or WorldEventKind.Homicide or WorldEventKind.Executed
                when evt.SourceSystem == YearEventTally.DeathSource:
                if (!long.TryParse(p[0], CultureInfo.InvariantCulture, out long dead)) return;
                if (world.FindNpc(new NpcId(dead))?.Spouse is { } spouse)
                    Close(Key(dead, spouse.Value), evt.Tick, "morte");
                return;
        }
    }

    /// <summary>Casamento de quem nasceu no mundo e nunca tinha casado: idade na data (AD-145).</summary>
    private void FirstMarriage(long id, long tick)
    {
        if (tick < MeasureFromTick || _everMarried.Contains(id) || world.FindNpc(new NpcId(id)) is not { } npc) return;
        if (npc.BirthDate.TotalHours < 0 || (npc.Union?.Unions ?? 0) > 1) return; // a união de agora já está contada
        double age = (tick - npc.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
        (npc.Sex == Sex.Female ? FirstMarriageAgeWomen : FirstMarriageAgeMen).Add(age);
    }

    /// <summary>Serviço em casa alheia (#192): jovens de 15 a 24 anos vistos por mês, quantos deles servindo, casas vistas e quantas com
    /// criado, e quem chegou aos 25 tendo servido.</summary>
    public long YouthMonths, YouthServingMonths, HouseMonths, HouseWithServantMonths, ServiceEnds, Dowries;
    public double ServiceYears, DowryCoins;

    private void SampleService(WorldDate now)
    {
        HashSet<long>? houses = null;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Service is not null && npc.Household is { } h) (houses ??= []).Add(h.Value);
            if (npc.AgeYears(now) is < 15 or > 24) continue;
            YouthMonths++;
            if (npc.Service is not null) YouthServingMonths++;
        }
        HouseMonths += world.Households.Count;
        HouseWithServantMonths += houses?.Count ?? 0;
    }

    private void Close((long, long) key, long tick, string mode)
    {
        if (!_openUnions.Remove(key, out long since)) return;
        UnionsEnded++;
        UnionYearsEnded += (tick - since) / (double)world.Calendar.HoursPerYear;
        if (mode == "morte") EndedByDeath++;
        EndedByMode[mode] = EndedByMode.GetValueOrDefault(mode) + 1;
    }

    /// <summary>Uma amostra mensal: casa de cada criança, padrasto/madrasta, pares de irmãos e o ofício da casa.</summary>
    public void SampleMonth()
    {
        var now = world.CurrentDate;
        int childMax = world.LifeStageRules.ChildMaxAge;
        if (now.TotalHours >= MeasureFromTick) SampleService(now);
        var byMother = new Dictionary<long, List<Npc>>();
        var byFather = new Dictionary<long, List<Npc>>();
        _professionShare.Clear();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Profession == ProfessionType.None || npc.AgeYears(now) <= childMax) continue;
            int trade = TradeWork.RootOf(world, npc.Profession.Id);
            _professionShare[trade] = _professionShare.GetValueOrDefault(trade) + 1;
        }
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            int age = npc.AgeYears(now);
            if (age == CelibacyAge && npc.BirthDate.TotalHours >= 0 && _celibacyCounted.Add(npc.Id.Value))
            {
                bool never = npc.Spouse is null && !_everMarried.Contains(npc.Id.Value) && (npc.Union?.Unions ?? 0) == 0;
                if (npc.Sex == Sex.Female) { WomenAtCelibacyAge++; if (never) WomenNeverMarried++; }
                else { MenAtCelibacyAge++; if (never) MenNeverMarried++; }
            }
            if (age == CompareAge && _rearer.TryGetValue(npc.Id.Value, out var house) && _compared.Add(npc.Id.Value))
                Compare(npc, house);
            if (age > childMax || npc.Household is not { } homeId) continue;

            if (!_homes.TryGetValue(npc.Id.Value, out var homes)) _homes[npc.Id.Value] = homes = [];
            homes.Add(homeId.Value);
            if (npc.MotherId is { } m) Group(byMother, m.Value, npc);
            if (npc.FatherId is { } f) Group(byFather, f.Value, npc);
            var home = world.FindHousehold(homeId);
            if (home is null) continue;
            foreach (var memberId in home.Members)
            {
                if (memberId == npc.Id || memberId == npc.MotherId || memberId == npc.FatherId) continue;
                if (world.FindNpc(memberId) is not { IsAlive: true, Spouse: { } partner }) continue;
                if (partner == npc.MotherId || partner == npc.FatherId) _stepchildren.Add(npc.Id.Value);
            }
            if (age == RearerSampleAge && !_rearer.ContainsKey(npc.Id.Value) && Rearer(npc, home) is { } r)
                _rearer[npc.Id.Value] = r;
        }

        var counted = new HashSet<(long, long)>();
        foreach (var groups in new[] { byMother, byFather })
            foreach (var (_, kids) in groups.OrderBy(kv => kv.Key))
                for (int i = 0; i < kids.Count; i++)
                    for (int j = i + 1; j < kids.Count; j++)
                    {
                        var key = Key(kids[i].Id.Value, kids[j].Id.Value);
                        if (!counted.Add(key)) continue;
                        bool half = kids[i].MotherId != kids[j].MotherId || kids[i].FatherId != kids[j].FatherId;
                        var (overlap, apart, _) = _siblingPairs.GetValueOrDefault(key);
                        _siblingPairs[key] = (overlap + 1, apart + (kids[i].Household != kids[j].Household ? 1 : 0), half);
                    }
    }

    /// <summary>O ofício da casa aos 12 anos: o do pai se mora com ele, senão o do chefe adulto da casa; e a pressão
    /// registrada na escolha, se houve.</summary>
    private (int, double)? Rearer(Npc child, Domain.Population.Family.Household home)
    {
        double pressure = child.Vocation?.Pressure ?? 0;
        if (child.FatherId is { } fatherId && home.Members.Contains(fatherId)
            && world.FindNpc(fatherId) is { IsAlive: true } father && father.Profession != ProfessionType.None)
            return (father.Profession.Id, pressure);
        if (home.Head != child.Id && world.FindNpc(home.Head) is { IsAlive: true } head && head.Profession != ProfessionType.None
            && head.AgeYears(world.CurrentDate) > world.LifeStageRules.ChildMaxAge)
            return (head.Profession.Id, pressure);
        return null;
    }

    private void Compare(Npc adult, (int Profession, double Pressure) house)
    {
        if (adult.Profession == ProfessionType.None) return;
        double pressure = adult.Vocation?.Pressure ?? house.Pressure;
        // #96: o ofício que nasceu do ofício da casa ainda é ele: o ferreiro-lavrador filho de ferreiro seguiu o pai, e vice-versa; a parte por acaso conta igual
        int ofTheHouse = TradeWork.RootOf(world, house.Profession);
        bool followed = TradeWork.Practises(world, adult, ofTheHouse);
        FollowCompared++;
        if (followed) Followed++;
        FollowByChance += _professionShare.GetValueOrDefault(ofTheHouse) / Math.Max(1.0, _professionShare.Values.Sum());
        if (pressure >= HighPressureCut) { HighPressureCompared++; if (followed) HighPressureFollowed++; }
        else { LowPressureCompared++; if (followed) LowPressureFollowed++; }
    }

    private static void Group(Dictionary<long, List<Npc>> groups, long parent, Npc child)
    {
        if (!groups.TryGetValue(parent, out var list)) groups[parent] = list = [];
        list.Add(child);
    }

    private static long Id(string s) => long.Parse(s, CultureInfo.InvariantCulture);
    private static (long, long) Key(long a, long b) => a <= b ? (a, b) : (b, a);

    public int ChildrenTracked => _homes.Count;
    public int ChildrenInSeveralHomes => _homes.Values.Count(h => h.Count > 1);
    public int Stepchildren => _stepchildren.Count;
    public int SiblingPairs => _siblingPairs.Values.Count(v => v.Overlap >= ApartMonths);
    public int SiblingPairsApart => _siblingPairs.Values.Count(v => v.Overlap >= ApartMonths && v.Apart >= ApartMonths);
    public int HalfSiblingPairs => _siblingPairs.Values.Count(v => v.Overlap >= ApartMonths && v.Half);

    /// <summary>Soma de N rodadas, em texto (uma linha por grupo de medida).</summary>
    public static string Summarize(IReadOnlyList<FamilyLifeTally> tallies)
    {
        var inv = CultureInfo.InvariantCulture;
        double Sum(Func<FamilyLifeTally, double> f) => tallies.Sum(f);
        string Pct(double n, double d) => (d > 0 ? 100 * n / d : 0).ToString("F1", inv) + "%";
        var modes = tallies.SelectMany(t => t.EndedByMode).GroupBy(kv => kv.Key).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key}={g.Sum(kv => kv.Value)}");
        var outcomes = tallies.SelectMany(t => t.AffairOutcomes).GroupBy(kv => kv.Key).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key}={g.Sum(kv => kv.Value)}");
        double ended = Sum(t => t.UnionsEnded), death = Sum(t => t.EndedByDeath);
        var sb = new StringBuilder();
        sb.AppendLine(inv, $"unioes casamentos={Sum(t => t.Marriages)} recasamentos={Sum(t => t.Remarriages)} ({Pct(Sum(t => t.Remarriages), Sum(t => t.Marriages))}) terminadas={ended} por_morte={Pct(death, ended)} modos: {string.Join(' ', modes)} duracao_media_anos={(ended > 0 ? Sum(t => t.UnionYearsEnded) / ended : 0):F1}");
        sb.AppendLine(inv, $"casos iniciados={Sum(t => t.Affairs)} descobertos={Sum(t => t.AffairsDiscovered)} ja_tiveram_caso homens={Pct(Sum(t => t.AffairPrevalence(Sex.Male).HadAffair), Sum(t => t.AffairPrevalence(Sex.Male).Ever))} mulheres={Pct(Sum(t => t.AffairPrevalence(Sex.Female).HadAffair), Sum(t => t.AffairPrevalence(Sex.Female).Ever))} desfechos: {string.Join(' ', outcomes)} filhos_de_outro_pai={Sum(t => t.OtherFatherBirths)} ({Pct(Sum(t => t.OtherFatherBirths), Sum(t => t.BirthsToMarried))} dos nascidos de casadas) casais_com_agressao={Sum(t => t.AssaultedCouples)} separados_depois={Sum(t => t.EndedAfterAssault)} ({Pct(Sum(t => t.EndedAfterAssault), Sum(t => t.AssaultedCouples))})");
        sb.AppendLine(inv, $"criancas acompanhadas={Sum(t => t.ChildrenTracked)} em_mais_de_uma_casa={Pct(Sum(t => t.ChildrenInSeveralHomes), Sum(t => t.ChildrenTracked))} com_padrasto_ou_madrasta={Pct(Sum(t => t.Stepchildren), Sum(t => t.ChildrenTracked))} pares_de_irmaos={Sum(t => t.SiblingPairs)} criados_separados(>={ApartMonths}m)={Sum(t => t.SiblingPairsApart)} ({Pct(Sum(t => t.SiblingPairsApart), Sum(t => t.SiblingPairs))}) meios_irmaos={Sum(t => t.HalfSiblingPairs)}");
        sb.AppendLine(inv, $"oficio segue_o_da_casa={Pct(Sum(t => t.Followed), Sum(t => t.FollowCompared))} (n={Sum(t => t.FollowCompared)}) pressao_alta={Pct(Sum(t => t.HighPressureFollowed), Sum(t => t.HighPressureCompared))} (n={Sum(t => t.HighPressureCompared)}) pressao_baixa={Pct(Sum(t => t.LowPressureFollowed), Sum(t => t.LowPressureCompared))} (n={Sum(t => t.LowPressureCompared)}) escolhas={Sum(t => t.VocationChoices)} sob_pressao={Sum(t => t.VocationChoicesPressured)} por_acaso={100.0 * tallies.Sum(t => t.FollowByChance) / Math.Max(1, Sum(t => t.FollowCompared)):F0}%");
        var ages = tallies.SelectMany(t => t.SpouseAges).ToList();
        var upbringing = tallies.SelectMany(t => t.SpouseUpbringing).ToList();
        var women = tallies.SelectMany(t => t.FirstMarriageAgeWomen).OrderBy(x => x).ToList();
        var men = tallies.SelectMany(t => t.FirstMarriageAgeMen).OrderBy(x => x).ToList();
        string Median(List<double> xs) => (xs.Count > 0 ? xs[xs.Count / 2] : 0).ToString("F1", inv);
        sb.AppendLine(inv, $"primeiro_casamento mulher media={(women.Count > 0 ? women.Average() : 0):F1} mediana={Median(women)} (n={women.Count}) homem media={(men.Count > 0 ? men.Average() : 0):F1} mediana={Median(men)} (n={men.Count}) nunca_casados_aos_{CelibacyAge} mulheres={Pct(Sum(t => t.WomenNeverMarried), Sum(t => t.WomenAtCelibacyAge))} (n={Sum(t => t.WomenAtCelibacyAge)}) homens={Pct(Sum(t => t.MenNeverMarried), Sum(t => t.MenAtCelibacyAge))} (n={Sum(t => t.MenAtCelibacyAge)})");
        sb.AppendLine(inv, $"servico jovens_15_24_servindo={Pct(Sum(t => t.YouthServingMonths), Sum(t => t.YouthMonths))} casas_com_criado={Pct(Sum(t => t.HouseWithServantMonths), Sum(t => t.HouseMonths))} contratos_terminados={Sum(t => t.ServiceEnds)} anos_medios={(Sum(t => t.ServiceEnds) > 0 ? Sum(t => t.ServiceYears) / Sum(t => t.ServiceEnds) : 0):F1} dotes={Sum(t => t.Dowries)} dote_medio={(Sum(t => t.Dowries) > 0 ? Sum(t => t.DowryCoins) / Sum(t => t.Dowries) : 0):F0}");
        var emigrantAges = tallies.SelectMany(t => t.EmigrantAges).ToList();
        sb.AppendLine(inv, $"emigrantes para_fora={Sum(t => t.EmigratedOut)} para_outra_cidade={Sum(t => t.EmigratedToCity)} idade_media={(emigrantAges.Count > 0 ? emigrantAges.Average() : 0):F1}");
        sb.AppendLine(inv, $"casal correlacao_idade={Pearson(ages):F2} correlacao_criacao={Pearson(upbringing):F2} idade_media_marido={(ages.Count > 0 ? ages.Average(x => x.Husband) : 0):F1} esposa={(ages.Count > 0 ? ages.Average(x => x.Wife) : 0):F1}");
        return sb.ToString();
    }

    public static double Pearson(IReadOnlyList<(double X, double Y)> pairs)
    {
        if (pairs.Count < 3) return 0;
        double mx = pairs.Average(p => p.X), my = pairs.Average(p => p.Y), sxy = 0, sxx = 0, syy = 0;
        foreach (var (x, y) in pairs)
        {
            sxy += (x - mx) * (y - my);
            sxx += (x - mx) * (x - mx);
            syy += (y - my) * (y - my);
        }
        return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
    }
}
