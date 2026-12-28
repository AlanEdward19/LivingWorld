using System.Diagnostics;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#694: os quatro mundos de teste vivem sozinhos e saem iguais em dois processos. A noite roda um mês de cada um; o aceite de cinco anos
/// leva horas e se pede com <c>LW_HERO_PACKS_MONTHS=60</c> (e outra semente com <c>LW_HERO_PACKS_SEED</c>).</summary>
[Trait("Category", "Heavy")]
public class HeroPackWorldsTests(ITestOutputHelper output)
{
    /// <summary>O período próprio de cada mundo e o pacote dele.</summary>
    public static TheoryData<string, string> Worlds => new()
    {
        { "vale-da-brasa", "brasa-interior" }, { "bairro-das-horas", "doze-vidas" }, { "altos-do-varal", "fio-e-telhado" }, { "campina-do-poente", "filho-do-poente" },
    };

    private static System.Text.Json.Nodes.JsonObject Period(string id)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Scenarios(), "periods", $"{id}.json")))!.AsObject();
        root.Remove("Packs"); // o pacote entra pela mão do teste, para haver o mesmo mundo sem ele
        return root;
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void The_same_seed_gives_the_same_world_in_two_processes(string period, string id)
    {
        string scenario = Path.Combine(Path.GetTempPath(), $"lw-hero-{id}-{Environment.ProcessId}.json");
        File.WriteAllText(scenario, Period(period).ToJsonString());
        try
        {
            string[] runs = new string[3];
            Parallel.Invoke(
                () => runs[0] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{PackPath(id)}\""),
                () => runs[1] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{PackPath(id)}\""),
                () => runs[2] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720"));
            Assert.Equal(runs[0], runs[1]);
            Assert.NotEqual(runs[0].Split(';')[0], runs[2].Split(';')[0]);
            Assert.True(int.Parse(runs[0].Split(';')[2]) > 0, "ninguém tem poder: o teste não mediu nada");
        }
        finally
        {
            File.Delete(scenario);
        }
    }

    /// <summary>2º aceite: <see cref="Months"/> meses (cinco anos = 60) sem extinção nem erro, e ninguém passa fome: sem morte por fome ou sede, sem ninguém com fome a zero em duas amostras seguidas (<see cref="HungryEveryHours"/>; fora o enjoo forte e
    /// quem não tem comida nem com que comprar: <see cref="Destitute"/>), sem que a pobreza passe de uma casa em cada quatro (<see cref="MaxPoorShare"/>) e sem caixa vazio. As casas dois meses sem renda e sem
    /// poupança para <see cref="SavingsMonths"/> meses saem no registro: quebrar por gasto, dívida ou desemprego é da vida. O custo sai no registro (e no arquivo de <c>LW_HERO_PACKS_OUT</c>); no mês da noite, ao lado do mesmo
    /// mundo sem pacote.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Time_passes_without_extinction(string period, string id)
    {
        Life? plain = null, packed = null;
        if (Months == 1) Parallel.Invoke(() => plain = Live(period, null), () => packed = Live(period, id));
        else packed = Live(period, id);
        string line = $"{period} + {id} (semente {Seed}, poder com {packed!.Bearer}): vivos {packed.Alive} de {packed.Started} (sem pacote {plain?.Alive}), portadores {packed.Carriers}, "
            + $"homicídios {packed.Homicides} (sem pacote {plain?.Homicides}), formas assumidas {packed.Forms}, mortes por fome {packed.Starved} e sede {packed.Parched}, "
            + $"fome a zero em duas amostras seguidas {packed.LastingHunger} (numa amostra só: {packed.ZeroHunger}, teto {MaxZeroSamples}), casas pobres no pior mês {packed.Poor:P0}, sem renda nem poupança [{packed.Broke}], caixa vazio [{packed.Empty}], {packed.Ms} ms em {Months} meses (sem pacote {plain?.Ms} ms)";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_HERO_PACKS_OUT") is { Length: > 0 } path) File.AppendAllLines(path, [line]);
        Assert.True(packed.Alive >= packed.Started * MinAliveShare, $"{id}: {packed.Alive} vivos de {packed.Started}: a vila está acabando");
        if (plain is not null) Assert.True(packed.Alive >= plain.Alive / 2, $"{id}: {packed.Alive} vivos contra {plain.Alive} sem o pacote");
        Assert.True(packed.Carriers > 0, $"{id}: o poder se perdeu em {Months} meses");
        Assert.True(packed.Starved + packed.Parched == 0, line);
        Assert.True(packed.LastingHunger == 0, line);
        Assert.True(packed.ZeroHunger <= MaxZeroSamples, line);
        Assert.True(packed.Poor <= MaxPoorShare, line);
        Assert.True(packed.Empty.Length == 0, line);
    }

    /// <summary>#694: de quantas em quantas horas a fome é olhada. O teste conta as vezes em que a mesma pessoa está a zero em duas amostras seguidas. É uma amostra, e não a medida da duração: entre as duas ela pode ter
    /// comido e voltado a zero. Um instante só não separa quem passa fome de quem chega a zero e come na hora seguinte; por isso a conta de um instante tem só um teto (<see cref="MaxZeroSamples"/>).</summary>
    private const int HungryEveryHours = 6;

    /// <summary>#694: o teto da conta de uma amostra só, para ela não crescer calada: o máximo medido nas nove sementes dos quatro mundos com pacote, 1 no mês da noite e 104 em cinco anos (uma moça que mora só e ganha pouco; a segunda maior é 60).</summary>
    private static int MaxZeroSamples => Months == 1 ? 1 : 104;

    /// <summary>#1147 (decisão por delegação, reversível): a folga do enjoo no zero de fome. Agora mesmo a pessoa está com enjoo forte (80 ou mais, nada desce) e há comida em casa. Quem melhora come nas
    /// horas seguintes: <c>LastHunger1147Tests.Who_gets_over_strong_nausea_eats_in_the_next_hours</c>.</summary>
    private static bool TooSickToEat(WorldState world, Npc npc) =>
        BodySymptoms.Intensity(world, npc, "nausea", world.CurrentDate.TotalMilliseconds) >= 80
        && npc.Household is { } id && world.FindHousehold(id) is { } home
        && Foods.Any(r => home.Stock.GetValueOrDefault(new ResourceType(r)) > 0);

    /// <summary>#694: a fome da pobreza de verdade, a única outra folga: a despensa vazia, e as moedas da casa não compram uma unidade da comida mais barata à venda. Não importa como a casa quebrou: gastar demais e
    /// dever são causas reais, como perder o emprego (decisão do dono). Fome com moeda para comprar, com comida em casa ou com
    /// salário que o empregador não pagou continua a reprovar: aí o vazio é defeito da vila, e não da casa.</summary>
    private static bool Destitute(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return npc.Wallet.Amount <= 0;
        if (Foods.Any(r => home.Stock.GetValueOrDefault(new ResourceType(r)) > 0) || home.Members.Any(m => world.Careers?.JobOf(m.Value) is { Unpaid: > 0 })) return false;
        long cheapest = world.Workplaces.SelectMany(w => Foods.Select(r => w.Prices.GetValueOrDefault(new ResourceType(r)))).Where(p => p > 0).DefaultIfEmpty(1).Min();
        return Coins(world, home) < cheapest;
    }

    /// <summary>Comida crua, refeição, feijão com arroz.</summary>
    private static readonly int[] Foods = [1, 3, 4];

    /// <summary>#694: a casa sem renda que ainda paga a vida por este tempo não está desamparada: vive da poupança, como quem se aposenta cedo ou troca de emprego. Três meses é o piso usual da reserva de
    /// emergência (três a seis), o mais exigente; escolhido antes das rodadas.</summary>
    private const int SavingsMonths = 3;

    /// <summary>#694: casa pobre não paga um mês da própria despesa com as moedas que tem. Umas poucas quebram, e isso é da vida; mais de uma em quatro é a vila que não sustenta quem mora nela. Um quarto é a ordem da
    /// pobreza medida no Brasil (cerca de 27% em 2023), o país destes mundos; escolhido antes das rodadas.</summary>
    private const double MaxPoorShare = 0.25;

    /// <summary>A casa nasce com a poupança do dado: a conta da pobreza vale do terceiro mês em diante.</summary>
    private const int PoorFromMonth = 2;

    private static long Coins(WorldState world, LivingWorld.Domain.Population.Family.Household home) => home.Members.Sum(m => world.FindNpc(m)?.Wallet.Amount ?? 0);

    /// <summary>A semente é fixa (694), para as medidas se compararem; <c>LW_HERO_PACKS_SEED</c> pede outra.</summary>
    private static ulong Seed => ulong.TryParse(Environment.GetEnvironmentVariable("LW_HERO_PACKS_SEED"), out ulong seed) ? seed : 694;

    private static int Months => int.TryParse(Environment.GetEnvironmentVariable("LW_HERO_PACKS_MONTHS"), out int months) && months > 0 ? months : 1;

    /// <summary>Cada período começa com 60 a 80 pessoas: menos de dois terços delas vivas, mesmo em cinco anos, é uma vila que está acabando.</summary>
    private const double MinAliveShare = 2.0 / 3;

    private sealed record Life(
        int Started, int Alive, int Carriers, int Homicides, int Forms, int Starved, int Parched, int ZeroHunger, int LastingHunger, double Poor, string Broke, string Empty, long Ms, string Bearer);

    private static Life Live(string period, string? id)
    {
        var scenario = Period(period);
        scenario["Seed"] = Seed;
        string json = scenario.ToJsonString();
        if (id is not null)
        {
            var pack = WorldPack.Parse(File.ReadAllText(PackPath(id)));
            Assert.True(pack.IsSuccess, pack.Error);
            var merged = WorldPackMerger.Apply(json, [pack.Value!]);
            Assert.True(merged.IsSuccess, merged.Error);
            json = merged.Value!.Json;
        }
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, first) = loaded.Value;
        var counts = new Counts();
        var clock = new WorldClock(first.Systems, first.MaxIterationsPerTick, counts);
        int started = world.AliveNpcIndex.Alive.Count, zero = 0, lasting = 0;
        HashSet<long> hungry = []; // quem estava a zero na amostra anterior
        var idle = new Dictionary<long, int>(); // casa → meses seguidos sem renda
        Dictionary<long, Dictionary<long, long>> purse = []; // casa → as moedas de cada morador na última hora
        Dictionary<long, long> spent = []; // o que a casa gastou no mês
        var broke = new SortedSet<string>(StringComparer.Ordinal);
        var empty = new SortedSet<string>(StringComparer.Ordinal);
        double poor = 0;
        var watch = Stopwatch.StartNew();
        clock.Run(world, 2);
        var bearer = world.PowerOrigins?.Artifacts.Select(a => world.FindNpc(new LivingWorld.Domain.Shared.NpcId(a.BearerId))).FirstOrDefault();
        for (int month = 0; month < Months; month++)
        {
            for (int hour = month == 0 ? 2 : 0; hour < world.Calendar.HoursPerMonth; hour++)
            {
                clock.Tick(world);
                if (hour % HungryEveryHours == 0)
                {
                    var now = world.AliveNpcIndex.Alive.Where(n => n.HungerAt(world.CurrentDate.TotalHours) <= 0 && !TooSickToEat(world, n) && !Destitute(world, n)).Select(n => n.Id.Value).ToHashSet();
                    zero += now.Count;
                    lasting += now.Count(hungry.Contains);
                    hungry = now;
                }
                foreach (var home in world.Households)
                {
                    // #694: só de quem morava aqui na hora anterior e continua. Quem casa e se muda leva a própria carteira, e isso não é despesa da casa: contava como se fosse, e a casa de onde a pessoa saiu
                    // parecia gastar 16 a 32 mil no mês dos casamentos (a despesa de um mês é de uns 2,3 mil por pessoa)
                    long key = home.Id.Value;
                    var now = home.Members.ToDictionary(m => m.Value, m => world.FindNpc(m)?.Wallet.Amount ?? 0);
                    long before = 0, after = 0;
                    foreach (var (who, had) in purse.GetValueOrDefault(key) ?? [])
                        if (now.TryGetValue(who, out long has)) { before += had; after += has; }
                    spent[key] = spent.GetValueOrDefault(key) + Math.Max(0, before - after);
                    purse[key] = now;
                }
            }
            double perHead = spent.Values.Sum() / (double)Math.Max(1, world.AliveNpcIndex.Alive.Count); // a despesa de um mês por pessoa: a casa que gastou menos que isso (já em aperto) não passa por ter gastado pouco
            int homes = 0, needy = 0;
            foreach (var home in world.Households)
            {
                bool earns = home.IsEmpty || Earns(world, home);
                idle[home.Id.Value] = earns ? 0 : idle.GetValueOrDefault(home.Id.Value) + 1;
                double monthly = Math.Max(spent.GetValueOrDefault(home.Id.Value), perHead * home.Members.Count);
                if (!home.IsEmpty) homes++;
                if (!home.IsEmpty && Coins(world, home) < monthly) needy++;
                if (idle[home.Id.Value] >= 2 && Coins(world, home) < SavingsMonths * monthly) broke.Add(world.FindNpc(home.Head)?.Name ?? $"casa {home.Id.Value}");
            }
            if (month >= PoorFromMonth && homes > 0) poor = Math.Max(poor, needy / (double)homes);
            spent.Clear();
            foreach (var place in world.Workplaces.Where(w => w.MaxVacancies > 0 && w.Treasury.Amount <= 0)) empty.Add($"local {place.Id.Value} (tipo {place.LocationType.Id})");
            if (world.ActiveCities().First().Treasury.Amount <= 0) empty.Add("cidade");
        }
        return new Life(started, world.AliveNpcIndex.Alive.Count, world.ExtraordinaryCarriers.Count(c => world.FindNpc(c.CarrierId) is { IsAlive: true }), counts.Homicides, counts.Forms,
            counts.Starved, counts.Parched, zero, lasting, poor, string.Join(", ", broke), string.Join(", ", empty), watch.ElapsedMilliseconds, bearer is null ? "ninguém" : $"{bearer.Id.Value} {bearer.Name}");
    }

    /// <summary>A casa tem de onde tirar o sustento: alguém empregado, um aposentado ou uma casa alugada a outra família.</summary>
    private static bool Earns(WorldState world, LivingWorld.Domain.Population.Family.Household home) => home.Members.Any(m =>
        world.Careers?.JobOf(m.Value) is not null || world.FindNpc(m) is { } person && person.AgeYears(world.CurrentDate) >= 65
        || world.Careers?.Tenancies?.Any(t => t.Landlord == m.Value) == true);

    private sealed class Counts : IWorldEventSink
    {
        public int Homicides { get; private set; }
        public int Forms { get; private set; }
        public int Starved { get; private set; }
        public int Parched { get; private set; }

        public void Record(WorldEvent evt)
        {
            if (evt.Kind == WorldEventKind.Homicide) Homicides++;
            else if (evt.Kind == WorldEventKind.Starvation) Starved++;
            else if (evt.Kind == WorldEventKind.Dehydration) Parched++;
            else if (evt.Kind == WorldEventKind.PowerFormChanged && evt.Payload.EndsWith("|assumiu", StringComparison.Ordinal)) Forms++;
        }
    }

    private static string PackPath(string id) => Path.Combine(Scenarios(), "packs", id, "pack.json");

    private static string Scenarios()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios");
    }
}
