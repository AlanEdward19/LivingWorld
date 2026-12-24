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

    /// <summary>2º aceite: <see cref="Months"/> meses (cinco anos = 60) sem extinção nem erro, e ninguém passa fome: sem morte por fome ou sede, sem fome a zero, sem
    /// casa que fique dois meses sem renda e sem caixa vazio. O custo sai no registro (e no arquivo de <c>LW_HERO_PACKS_OUT</c>); no mês da noite, ao lado do mesmo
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
            + $"fome a zero {packed.ZeroHunger} amostras, sem renda [{packed.Broke}], caixa vazio [{packed.Empty}], {packed.Ms} ms em {Months} meses (sem pacote {plain?.Ms} ms)";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_HERO_PACKS_OUT") is { Length: > 0 } path) File.AppendAllLines(path, [line]);
        Assert.True(packed.Alive >= packed.Started * MinAliveShare, $"{id}: {packed.Alive} vivos de {packed.Started}: a vila está acabando");
        if (plain is not null) Assert.True(packed.Alive >= plain.Alive / 2, $"{id}: {packed.Alive} vivos contra {plain.Alive} sem o pacote");
        Assert.True(packed.Carriers > 0, $"{id}: o poder se perdeu em {Months} meses");
        Assert.True(packed.Starved + packed.Parched == 0, line);
        Assert.True(packed.ZeroHunger == 0, line);
        Assert.True(packed.Broke.Length == 0, line);
        Assert.True(packed.Empty.Length == 0, line);
    }

    /// <summary>#1147 (decisão por delegação, reversível): a única folga do zero de fome. Agora mesmo a pessoa está com enjoo forte (80 ou mais, nada desce) e há comida em casa. Quem melhora come nas
    /// horas seguintes: <c>LastHunger1147Tests.Who_gets_over_strong_nausea_eats_in_the_next_hours</c>.</summary>
    private static bool TooSickToEat(WorldState world, Npc npc) =>
        BodySymptoms.Intensity(world, npc, "nausea", world.CurrentDate.TotalMilliseconds) >= 80
        && npc.Household is { } id && world.FindHousehold(id) is { } home
        && new[] { 1, 3, 4 }.Any(r => home.Stock.GetValueOrDefault(new ResourceType(r)) > 0); // comida crua, refeição, feijão com arroz

    /// <summary>A semente é fixa (694), para as medidas se compararem; <c>LW_HERO_PACKS_SEED</c> pede outra.</summary>
    private static ulong Seed => ulong.TryParse(Environment.GetEnvironmentVariable("LW_HERO_PACKS_SEED"), out ulong seed) ? seed : 694;

    private static int Months => int.TryParse(Environment.GetEnvironmentVariable("LW_HERO_PACKS_MONTHS"), out int months) && months > 0 ? months : 1;

    /// <summary>Cada período começa com 60 a 80 pessoas: menos de dois terços delas vivas, mesmo em cinco anos, é uma vila que está acabando.</summary>
    private const double MinAliveShare = 2.0 / 3;

    private sealed record Life(
        int Started, int Alive, int Carriers, int Homicides, int Forms, int Starved, int Parched, int ZeroHunger, string Broke, string Empty, long Ms, string Bearer);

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
        int started = world.AliveNpcIndex.Alive.Count, zero = 0;
        var idle = new Dictionary<long, int>(); // casa → meses seguidos sem renda
        var broke = new SortedSet<string>(StringComparer.Ordinal);
        var empty = new SortedSet<string>(StringComparer.Ordinal);
        var watch = Stopwatch.StartNew();
        clock.Run(world, 2);
        var bearer = world.PowerOrigins?.Artifacts.Select(a => world.FindNpc(new LivingWorld.Domain.Shared.NpcId(a.BearerId))).FirstOrDefault();
        for (int month = 0; month < Months; month++)
        {
            for (int hour = month == 0 ? 2 : 0; hour < world.Calendar.HoursPerMonth; hour++)
            {
                clock.Tick(world);
                if (hour % 6 == 0) zero += world.AliveNpcIndex.Alive.Count(n => n.HungerAt(world.CurrentDate.TotalHours) <= 0 && !TooSickToEat(world, n));
            }
            foreach (var home in world.Households)
            {
                bool earns = home.IsEmpty || Earns(world, home);
                idle[home.Id.Value] = earns ? 0 : idle.GetValueOrDefault(home.Id.Value) + 1;
                if (idle[home.Id.Value] >= 2) broke.Add(world.FindNpc(home.Head)?.Name ?? $"casa {home.Id.Value}");
            }
            foreach (var place in world.Workplaces.Where(w => w.MaxVacancies > 0 && w.Treasury.Amount <= 0)) empty.Add($"local {place.Id.Value} (tipo {place.LocationType.Id})");
            if (world.ActiveCities().First().Treasury.Amount <= 0) empty.Add("cidade");
        }
        return new Life(started, world.AliveNpcIndex.Alive.Count, world.ExtraordinaryCarriers.Count(c => world.FindNpc(c.CarrierId) is { IsAlive: true }), counts.Homicides, counts.Forms,
            counts.Starved, counts.Parched, zero, string.Join(", ", broke), string.Join(", ", empty), watch.ElapsedMilliseconds, bearer is null ? "ninguém" : $"{bearer.Id.Value} {bearer.Name}");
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
