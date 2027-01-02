using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Catraca da fração de despertares sem efeito (#152): mesmo mundo do sensor de escala (seed 42, 1 mês-sim), contada
/// em <c>NpcWakeCounters</c> e gravada em <c>tests/baselines/scale-sensor.json</c>. É determinística (não mede relógio):
/// subir além da folga reprova; descer além dela também reprova, pedindo para regravar de propósito, para a catraca
/// acompanhar o ganho e não deixar a fração voltar a subir até o valor antigo.</summary>
public static class WakeEffectRatchet
{
    public const string Field = "WakesWithoutEffectFraction";

    /// <summary>Regrava só esta fração (o resto do baseline fica): <c>LW_RECORD_WAKE_FRACTION=1</c>.</summary>
    public const string RecordVariable = "LW_RECORD_WAKE_FRACTION";

    /// <summary>Folga absoluta: meio ponto percentual. A fração é determinística; a folga só absorve mudanças pequenas de
    /// comportamento noutras partes sem exigir regravação a cada PR.</summary>
    public const double Tolerance = 0.005;

    private const long OneMonthTicks = 30 * 24;
    private const ulong Seed = 42;

    public static double Measure(int initialPopulation) => Count(initialPopulation).WithoutEffect;

    /// <summary>Despertares por tick e a fração sem efeito, com as necessidades e o ritmo pedidos (nulo: os da vila de código).</summary>
    public static (double PerTick, double WithoutEffect) Count(int initialPopulation, LivingWorld.Domain.Behavior.NeedsRules? needs = null, LivingWorld.Domain.Behavior.ActionCatalog? actions = null)
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(Seed, initialPopulation, needsRules: needs, actionCatalog: actions);
        world.WakeCounters.Reset();
        for (long t = 0; t < OneMonthTicks; t++) clock.Tick(world);
        return ((double)world.WakeCounters.Wakes / OneMonthTicks, (double)world.WakeCounters.WakesWithoutEffect / Math.Max(1, world.WakeCounters.Wakes));
    }

    /// <summary><c>null</c> dentro da folga; senão, o motivo da reprovação.</summary>
    public static string? Verdict(double actual, double recorded)
    {
        string numbers = string.Create(
            CultureInfo.InvariantCulture, $"{actual:P2} contra {recorded:P2} gravado, folga {Tolerance:P1}");
        if (actual > recorded + Tolerance)
            return $"Despertares sem efeito subiram: {numbers}. Despertar que não muda nada é custo; " +
                   "ache o que passou a acordar sem motivo (scripts/profile.sh mostra quem agendou).";
        if (actual < recorded - Tolerance)
            return $"Despertares sem efeito desceram: {numbers}. Regrave a catraca de propósito ({RecordVariable}=1 " +
                   "bash scripts/test.sh --project longrunning --filter Record_wake_fraction) para o ganho não se perder.";
        return null;
    }

    public static void AssertWithinRatchet(int initialPopulation)
    {
        double recorded = Recorded(initialPopulation);
        string? failure = Verdict(Measure(initialPopulation), recorded);
        Assert.True(failure is null, failure);
    }

    public static double Recorded(int initialPopulation)
    {
        var node = JsonNode.Parse(File.ReadAllText(BaselinePath()))![initialPopulation.ToString(CultureInfo.InvariantCulture)];
        return node?[Field]?.GetValue<double>()
               ?? throw new InvalidOperationException($"{Field} ausente para {initialPopulation} em scale-sensor.json");
    }

    /// <summary>Grava as frações medidas, mantendo os outros campos do baseline. O número serve à vila de código e aos mundos do menu (#147): vale a maior das duas.</summary>
    public static void Record(params int[] populations)
    {
        string path = BaselinePath();
        var baseline = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (int population in populations)
            baseline[population.ToString(CultureInfo.InvariantCulture)]![Field] = Math.Max(Measure(population),
                Count(population, LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.ApplyTo(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultNeedsRules)).WithoutEffect);
        File.WriteAllText(path, baseline.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    public static string BaselinePath()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir is null
            ? throw new InvalidOperationException("LivingWorld.sln não encontrado")
            : Path.Combine(dir, "tests", "baselines", "scale-sensor.json");
    }
}
