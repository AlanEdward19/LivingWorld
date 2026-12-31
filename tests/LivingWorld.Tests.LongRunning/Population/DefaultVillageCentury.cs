using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Performance;
using LivingWorld.Tests.Shared.Population;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>Uma corrida compartilhada (ADR-0044): a vila padrão com o costume de casar tarde
/// declarado (#192, <c>ScenarioRunner.LateMarriageFamilyRules</c>)
/// nas seeds 1..20 por 100 anos, simulada uma vez por processo e lida por vários testes que antes a recomputavam:
/// o século e o braço real de 10 anos de <see cref="FamilyDiversityCalibrationTests"/>, a população do ano 10 de
/// <see cref="FamilyPairedScenarioTests"/> e de <see cref="LaborAllocationVillageTests"/>, as trocas de emprego dos anos 1–3 e,
/// nas seeds 1..4 e 60 anos, a observação de famílias de <see cref="FamilyLifeScenarioTests"/> (amostra mensal).
/// Ninguém recebe o mundo: a corrida guarda só valores observados no fim de cada ano, então nenhum teste altera o que outro lê.
/// O braço de controle (deriva neutra) dos 10 primeiros anos corre ao lado, como antes, num mundo próprio.
/// Equivalência com a corrida isolada: <see cref="DefaultVillageCenturyTests"/>.</summary>
public static class DefaultVillageCentury
{
    public const int Seeds = 20;
    public const int GateYears = 10;
    public const int CenturyYears = 100;

    /// <summary>Índice = ano (0 = criação). <paramref name="LaborMoves"/> é acumulado (Fired de LaborAllocation).</summary>
    public sealed record Run(
        ulong Seed, int[] Alive, double[] VitalityCv, int[] LaborMoves,
        double GateVitalityDifference, double GateOpennessDifference, string GateHash, double CenturySelfDifference, double CenturyOpennessSelfDifference,
        FamilyLifeScenarioTests.Observed? FamilyLife, SkillByAgeScenarioTests.Curve? SkillCurve, int Children60, int Employed60,
        WorldDiseaseCount Diseases, CareHours Care, MindOutcome Mind, NuptialityTally? Nuptiality = null, KinTally? Kin = null,
        int[]? DeathsByMonth = null, int[]? SickByMonth = null) // #167: por mês do ano, nos cem anos: mortes e doentes no fim do mês
    {
        /// <summary>#156: o tamanho de cada seção do snapshot a cada <see cref="SnapshotPlateau.SampleYears"/> anos.</summary>
        public SnapshotPlateau.Sample[] Snapshot { get; init; } = [];

        /// <summary>#168: onde está a moeda, por década.</summary>
        public EconomyTally.Sample[] Coin { get; init; } = [];
        /// <summary>#168: peças de ferro que a ferraria vendeu às casas.</summary>
        public long HomeWaresUnits { get; init; }
        /// <summary>#172: ver <see cref="LaborCentury"/>.</summary>
        public LaborCentury? Labor { get; init; }
        /// <summary>#170: ver <see cref="MarketCentury"/>.</summary>
        public MarketCentury? Market { get; init; }
        /// <summary>#192: o mesmo século na vila que não declara o costume de casar tarde (é como nasce um mundo sem o bloco <c>Marriage</c>).</summary>
        public PlainCentury? Plain { get; init; }
    }

    /// <summary>A vila sem o costume: quantos vivos no fim de cada ano (0 = criação), e casamentos e nascimentos do século.</summary>
    public sealed record PlainCentury(int[] Alive, NuptialityTally Nuptiality);

    /// <summary>#170: salário, preço e mobilidade no século: a moeda por década, a correlação da habilidade com o salário entre colegas da mesma oficina no mesmo ano e a do berço com a
    /// riqueza aos 40, os donos de oficina nascidos na metade pobre e na rica.</summary>
    public sealed record MarketCentury(EconomyTally.Sample[] Coin, double SkillPay, double Mobility, int PoorBorn, int PoorOwners, int RichBorn, int RichOwners);

    /// <summary>#172: trabalho no século: dias por adulto-ano, parte dos adultos sem um dia de trabalho no ano, demitidos e os que voltaram em
    /// 12 meses, e as jornadas contratadas.</summary>
    public sealed record LaborCentury(double WorkDays, double Idle, int Dismissed, int Returned, int DayJobs, double[] FreeHandsByYear, int[] DayJobsByYear);
    /// <summary>#163: o que a mente faz com a vila em cem anos: mortes de fome e de sede por pessoa-ano e, no primeiro dia de cada mês,
    /// que parte das horas das pessoas passa em fome crítica (<see cref="NeedDistressTally.Critical"/>) e, #146, quantas horas
    /// o adulto de 16 a 64 anos trabalha por ano; #150, o desvio dos traços dos adultos em cada década (média dos dez traços).</summary>
    public sealed record MindOutcome(int Starved, double PersonYears, double HungryShare, double WorkHoursPerAdultYear, double[] TraitSpread);

    /// <summary>AD-167: o século é simulado neste processo (o <c>verify.sh --full</c> liga <c>LW_PREWARM_SHARED_RUNS</c>). Aí os
    /// leitores fora da categoria Century (<see cref="SkillByAgeScenarioTests"/>, seeds 1..5 no ano 35, e
    /// <see cref="VillageSurvivesGenerationsTests"/>, seed 7 no ano 60) leem o século em vez de simular o mesmo prefixo de novo; no
    /// gate de lote (sem o século) cada um simula o seu mundo, como antes.</summary>
    public static bool InThisRun => Environment.GetEnvironmentVariable("LW_PREWARM_SHARED_RUNS") == "1";

    private static readonly Lazy<Run[]> All = new(SimulateAll);

    /// <summary>As 20 corridas, na ordem das seeds (1..20).</summary>
    public static IReadOnlyList<Run> Runs => All.Value;

    /// <summary>O século é o caminho crítico do <c>--full</c>: com <c>LW_PREWARM_SHARED_RUNS=1</c> (o verify.sh liga) ele começa
    /// quando o assembly carrega, em vez de esperar o xUnit chegar ao primeiro leitor. Só antecipa; o resultado é o mesmo.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Prewarm()
    {
        if (Environment.GetEnvironmentVariable("LW_PREWARM_SHARED_RUNS") == "1")
            new Thread(() => { try { _ = All.Value; } catch { /* o leitor relança pelo Lazy */ } }) { IsBackground = true }.Start();
    }

    /// <summary>#521 (AD-371): a noite da CI divide as seeds entre runners. Com <c>LW_CENTURY_SHARD=k/n</c> um runner simula só
    /// as seeds com <c>(seed - 1) % n == k</c> e grava cada corrida em <c>LW_CENTURY_DIR</c> (<see cref="SimulateShardTo"/>);
    /// sem o shard e com <c>LW_CENTURY_DIR</c>, o job final lê as 20 de lá em vez de simular. O valor lido é o simulado (JSON de
    /// double ida e volta é exato) e <see cref="DefaultVillageCenturyTests"/> confere a seed 1 contra uma corrida isolada.</summary>
    public static string? ShardSpec => Environment.GetEnvironmentVariable("LW_CENTURY_SHARD");

    public static string? RunsDir => Environment.GetEnvironmentVariable("LW_CENTURY_DIR");

    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static string FileOf(string dir, ulong seed) => Path.Combine(dir, $"century-seed-{seed:D2}.json");

    public static string Serialize(Run run) => JsonSerializer.Serialize(run, Json);

    public static Run Deserialize(string json) =>
        JsonSerializer.Deserialize<Run>(json, Json) ?? throw new InvalidOperationException("corrida do século vazia");

    /// <summary>As seeds do shard <c>k/n</c>: <c>(seed - 1) % n == k</c> (com n = 8, duas ou três seeds espalhadas por runner).</summary>
    public static ulong[] SeedsOf(string shard, int first = 1, int last = Seeds)
    {
        var parts = shard.Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int k) || !int.TryParse(parts[1], out int n) || n < 1 || k < 0 || k >= n)
            throw new ArgumentException($"LW_CENTURY_SHARD inválido: '{shard}' (esperado k/n, 0 <= k < n)");
        return Enumerable.Range(first, last - first + 1).Where(seed => (seed - 1) % n == k).Select(seed => (ulong)seed).ToArray();
    }

    /// <summary>Simula as seeds do shard <c>k/n</c> e grava uma corrida por arquivo em <paramref name="dir"/>.</summary>
    public static IReadOnlyList<ulong> SimulateShardTo(string shard, string dir)
    {
        var seeds = SeedsOf(shard);
        var runs = SimulateSeeds(seeds);
        Directory.CreateDirectory(dir);
        foreach (var run in runs) File.WriteAllText(FileOf(dir, run.Seed), Serialize(run));
        FamilyDiversityCalibrationTests.WriteExtra(shard, dir);
        return seeds;
    }

    private static Run[] SimulateAll()
    {
        if (ShardSpec is null && RunsDir is { } dir)
        {
            return Enumerable.Range(1, Seeds).Select(seed => FileOf(dir, (ulong)seed)).Select(file => File.Exists(file)
                ? Deserialize(File.ReadAllText(file))
                : throw new InvalidOperationException($"LW_CENTURY_DIR sem {Path.GetFileName(file)}: rode os shards do século antes")).ToArray();
        }
        return SimulateSeeds(Enumerable.Range(1, Seeds).Select(seed => (ulong)seed).ToArray());
    }

    /// <summary>Uma thread dedicada por seed, todas juntas: cada seed é uma corrida longa e sequencial de 100 anos, então
    /// ondas de 8 (o grau de <see cref="ParallelSeeds"/>) deixariam a última onda sozinha no fim do gate. A falha cita a seed.</summary>
    private static Run[] SimulateSeeds(ulong[] seeds)
    {
        var runs = new Run[seeds.Length];
        var failures = new Exception?[seeds.Length];
        var threads = Enumerable.Range(0, seeds.Length).Select(index => new Thread(() =>
        {
            try { runs[index] = Simulate(seeds[index]); }
            catch (Exception ex) { failures[index] = ex; }
        })).ToArray();
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();
        for (int index = 0; index < seeds.Length; index++)
        {
            if (failures[index] is { } ex)
                throw new InvalidOperationException($"seed {seeds[index]} falhou: {ex.Message}", ex);
        }
        return runs;
    }

    private sealed class LaborMoveCounter(long hoursPerMonth) : IWorldEventSink
    {
        public int Moves { get; private set; }
        public int[] DeathsByMonth { get; } = new int[12];
        public int Starved { get; private set; }

        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Fired && evt.SourceSystem == "LaborAllocation") Moves++;
            if (evt.SourceSystem != YearEventTally.DeathSource || !DemographyDeath.IsNpcDeath(evt.Kind)) return;
            DeathsByMonth[evt.Tick / hoursPerMonth % 12]++;
            if (evt.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration) Starved++;
        }
    }

    private sealed class BothSinks(IWorldEventSink a, IWorldEventSink b) : IWorldEventSink
    {
        public void Record(WorldEvent evt) { a.Record(evt); b.Record(evt); }
    }

    private static PlainCentury SimulatePlain(ulong seed)
    {
        var (world, _) = ScenarioRunner.Create(seed);
        var nuptiality = new NuptialityTally();
        var marriages = new NuptialitySink(world, nuptiality);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: marriages);
        var alive = new int[CenturyYears + 1];
        alive[0] = world.Npcs.Count(n => n.IsAlive);
        for (int year = 1; year <= CenturyYears; year++)
        {
            clock.Run(world, world.Calendar.HoursPerYear);
            marriages.EndOfYear(year);
            alive[year] = world.Npcs.Count(n => n.IsAlive);
        }
        return new PlainCentury(alive, nuptiality);
    }

    private static Run Simulate(ulong seed)
    {
        var (real, _) = ScenarioRunner.Create(seed, familyRules: ScenarioRunner.LateMarriageFamilyRules);
        var counter = new LaborMoveCounter(real.Calendar.HoursPerMonth);
        // Todas as seeds: a observação de famílias (amostra mensal), lida no ano 60 por FamilyLifeScenarioTests (seeds 1..4) e no ano 100 pela #173.
        var tally = new FamilyLifeTally(real);
        var familySink = new FamilyLifeScenarioTests.Sink(real, tally);
        FamilyLifeScenarioTests.Observed? familyLife = null;
        var care = new CareHoursTally(real); // #151: horas de trabalho nos GateYears primeiros anos
        var nuptiality = new NuptialityTally(); // #192: natalidade, casamento e celibato do século
        var marriages = new NuptialitySink(real, nuptiality);
        var labor = new LaborTally(real); // #172
        IWorldEventSink counters = new BothSinks(new BothSinks(new BothSinks(counter, care), marriages), labor);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BothSinks(counters, familySink));
        bool sampling = true;
        CareHours? careHours = null;
        void Advance(long hours)
        {
            if (!sampling) { clock.Run(real, hours); return; }
            for (long done = 0; done < hours; done += 3) { clock.Run(real, Math.Min(3, hours - done)); care.Sample(); }
        }
        var control = NeutralDriftScenarioHarness.Create(seed, true, rules: ScenarioRunner.LateMarriageFamilyRules);
        long start = real.CurrentDate.TotalHours;
        var coin = new EconomyTally(real);
        coin.SampleYear(0);
        var wages = new WageTally(real, ScenarioRunner.DefaultSkillsRules);
        SkillByAgeScenarioTests.Curve? skill = null;
        int children60 = 0, employed60 = 0;
        var alive = new int[CenturyYears + 1];
        var cv = new double[CenturyYears + 1];
        var moves = new int[CenturyYears + 1];
        alive[0] = real.Npcs.Count(n => n.IsAlive);
        cv[0] = Cv(real.Npcs.Where(n => n.IsAlive).Select(n => n.Vitality));
        var sick = new int[12];
        var snapshot = new List<SnapshotPlateau.Sample>();
        double gateVitality = 0, gateOpenness = 0;
        string gateHash = "";
        double hours = 0, hungry = 0, personYears = 0, adultHours = 0, worked = 0;
        var spread = new List<double> { TraitSpreadOf(real) };
        for (int year = 1; year <= CenturyYears; year++)
        {
            for (int m = 0; m < real.Calendar.MonthsPerYear; m++)
            {
                for (int h = 0; h < real.Calendar.HoursPerMonth; h++)
                {
                    Advance(1);
                    labor.SampleHour();
                    if (h < real.Calendar.HoursPerDay) SampleMind();
                }
                tally.SampleMonth();
                // #167: o que o frio favorece (o perfil da doença diz), também nas cepas novas; a diarreia de verão tem a estação dela
                sick[m] += real.Infections.Where(i => i.Symptomatic && real.FindDisease(i.Disease) is { ColdSensitivityPerC: > 0 }).Select(i => i.Npc).Distinct().Count();
                labor.SampleMonth();
                personYears += real.AliveNpcIndex.Alive.Count / (double)real.Calendar.MonthsPerYear;
            }
            if (year == FamilyLifeScenarioTests.Years && seed <= FamilyLifeScenarioTests.Seeds) familyLife = FamilyLifeScenarioTests.Collect(real, tally, familySink);
            labor.SampleYear();
            wages.SampleYear();
            if (year <= GateYears) control.Clock.Run(control.World, control.World.Calendar.HoursPerYear);
            coin.SampleYear(year);
            alive[year] = real.Npcs.Count(n => n.IsAlive);
            cv[year] = Cv(real.Npcs.Where(n => n.IsAlive).Select(n => n.Vitality));
            moves[year] = counter.Moves;
            marriages.EndOfYear(year);
            if (year % 10 == 0) spread.Add(TraitSpreadOf(real));
            if (year % SnapshotPlateau.SampleYears == 0) snapshot.Add(SnapshotPlateau.Observe(real, year));
            if (year == SkillByAgeScenarioTests.Years && seed <= SkillByAgeScenarioTests.Seeds)
                skill = SkillByAgeScenarioTests.CurveOf(real, start);
            if (year == DefaultVillageSeed42.GenerationsYears)
            {
                var living60 = real.Npcs.Where(n => n.IsAlive).ToList();
                children60 = living60.Count(n => n.AgeYears(real.CurrentDate) < 15);
                employed60 = living60.Count(n => n.Employer is not null);
            }
            if (year != GateYears) continue;
            sampling = false;
            careHours = care.Result(seed);
            var living = real.Npcs.Where(n => n.IsAlive).ToArray();
            var neutral = control.World.Npcs.Where(n => n.IsAlive).ToArray();
            gateVitality = Cv(living.Select(n => n.Vitality)) - Cv(neutral.Select(n => n.Vitality));
            gateOpenness = Cv(living.Select(n => (double)n.Personality.Openness)) - Cv(neutral.Select(n => (double)n.Personality.Openness));
            gateHash = WorldSnapshot.CanonicalHash(real);
        }
        // O século antigo não tinha controle: comparava a vila com ela mesma (diferença sempre 0); mantido igual.
        var last = real.Npcs.Where(n => n.IsAlive).ToArray();
        return new Run(seed, alive, cv, moves, gateVitality, gateOpenness, gateHash,
            Cv(last.Select(n => n.Vitality)) - Cv(last.Select(n => n.Vitality)),
            Cv(last.Select(n => (double)n.Personality.Openness)) - Cv(last.Select(n => (double)n.Personality.Openness)), familyLife,
            skill, children60, employed60, WorldDiseaseCount.Of(real), careHours!,
            new MindOutcome(counter.Starved, personYears, hungry / hours, worked / adultHours * real.Calendar.HoursPerYear, [.. spread]),
            nuptiality, new KinTally(tally.SiblingPairs, tally.SiblingPairsApart),
            counter.DeathsByMonth, sick)
        {
            Plain = SimulatePlain(seed),
            Snapshot = snapshot.ToArray(),
            Coin = coin.Samples.ToArray(),
            HomeWaresUnits = real.PurchaseTally.HomeWaresUnits,
            Labor = new LaborCentury(labor.WorkDays / Math.Max(1, labor.CountedAdults), labor.IdleAdultYears / (double)Math.Max(1, labor.CountedAdults),
                labor.Dismissed, labor.Returned, labor.DayJobs, [.. labor.FreeHandsByYear], [.. labor.DayJobsByYear]),
            Market = new MarketCentury(coin.Samples.ToArray(), wages.PeerSkillPayCorrelation, labor.MobilityCorrelation,
                labor.OwnersBornIn(poor: true).Children, labor.OwnersBornIn(poor: true).Owners, labor.OwnersBornIn(poor: false).Children, labor.OwnersBornIn(poor: false).Owners),
        };

        // #163: no primeiro dia de cada mês, o que as pessoas passam e fazem
        void SampleMind()
        {
            foreach (var npc in real.AliveNpcIndex.Alive)
            {
                hours++;
                if (100 - npc.HungerAt(real.CurrentDate.TotalHours) > NeedDistressTally.Critical) hungry++;
                if (npc.AgeYears(real.CurrentDate) is < 16 or > 64) continue;
                adultHours++;
                if (npc.CurrentAction == Domain.Behavior.ActionType.Work) worked++;
            }
        }
    }

    /// <summary>O <see cref="MindOutcome.TraitSpread"/> da vila na fundação e depois de <paramref name="years"/> anos, sem as outras observações do século: é o mesmo mundo.
    /// Com <paramref name="flattened"/>, o defeito plantado: a cada ano a deriva leva cada traço de cada adulto um ponto para o meio da escala.</summary>
    public static (double Founded, double Now) TraitSpreadAfter(ulong seed, int years, bool flattened = false)
    {
        var (world, _) = ScenarioRunner.Create(seed, familyRules: ScenarioRunner.LateMarriageFamilyRules);
        var clock = new WorldClock(ScenarioRunner.DefaultSystems());
        double founded = TraitSpreadOf(world);
        for (int year = 1; year <= years; year++)
        {
            clock.Run(world, world.Calendar.HoursPerYear);
            if (!flattened) continue;
            foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 18))
            {
                var before = npc.Personality;
                var (now, drift) = Domain.Population.TraitDrift.Shift(before, npc.TraitDrift, trait => Math.Sign(50 - Domain.Population.TraitDrift.TraitOf(before, trait)), Domain.Population.TraitDrift.Limit);
                npc.DriftPersonality(now, drift);
            }
        }
        return (founded, TraitSpreadOf(world));
    }

    private static double TraitSpreadOf(WorldState world)
    {
        var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 18).Select(n => n.Personality).ToList();
        return Enumerable.Range(0, 10).Average(trait =>
        {
            double mean = adults.Average(p => (double)Domain.Population.TraitDrift.TraitOf(p, trait));
            return Math.Sqrt(adults.Average(p => Math.Pow(Domain.Population.TraitDrift.TraitOf(p, trait) - mean, 2)));
        });
    }

    /// <summary>Mínimo acumulado até <paramref name="years"/> (inclusive o ano 0), na mesma ordem de dobra de antes.</summary>
    public static double MinimumCv(Run run, int years)
    {
        double minimum = run.VitalityCv[0];
        for (int year = 1; year <= years; year++) minimum = Math.Min(minimum, run.VitalityCv[year]);
        return minimum;
    }

    public static int MinimumAlive(Run run, int years) => run.Alive.Take(years + 1).Min();

    public static double Cv(IEnumerable<double> values)
    {
        double[] all = values.ToArray();
        if (all.Length == 0 || all.Average() == 0) return 0;
        double mean = all.Average();
        return Math.Sqrt(all.Sum(v => Math.Pow(v - mean, 2)) / all.Length) / mean;
    }
}
