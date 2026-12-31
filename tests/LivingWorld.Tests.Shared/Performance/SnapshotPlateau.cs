using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Platô do snapshot (#156): com a população estável, nenhuma seção cresce com a idade do mundo. Mede o tamanho de cada
/// seção por pessoa viva nos anos <see cref="FromYear"/>–100 e a inclinação dela (parcela do próprio nível por ano), média das
/// 20 seeds do século. <c>tests/baselines/snapshot-plateau.json</c> guarda nível e inclinação; subir além da folga reprova.
/// Só observa: a leitura do mundo é a mesma da gravação.</summary>
public static class SnapshotPlateau
{
    /// <summary>De cinco em cinco anos: 11 pontos por seed na janela, a um custo de ~1% da corrida.</summary>
    public const int SampleYears = 5;

    /// <summary>A vila padrão nasce com 100 pessoas e só estabiliza por volta do ano 50; antes disso toda seção "cresce".</summary>
    public const int FromYear = 50;

    /// <summary>Regrava o baseline a partir do século: <c>LW_RECORD_SNAPSHOT_PLATEAU=1</c>, ou só as seções pedidas (<c>=CityRules</c>, com vírgula), com a causa de
    /// <c>LW_RECORD_WHY_SNAPSHOT_PLATEAU</c> ao lado do número.</summary>
    public const string RecordVariable = "LW_RECORD_SNAPSHOT_PLATEAU";

    /// <summary>Menor folga da inclinação: 0,1% do nível por ano (5% nos 50 anos da janela). Seção que varia mais entre as seeds
    /// (invenção, bicho) usa <see cref="ErrorsAllowed"/> erros padrão da média das 20.</summary>
    public const double SlopeTolerance = 0.001;

    /// <summary>Erros padrão da diferença (o da gravação e o da medida somados) de folga: abaixo disso é sorteio de seed, não crescimento.</summary>
    public const double ErrorsAllowed = 3;

    /// <summary>Teto do erro da medida de agora que entra na folga: 0,3% do nível por ano, acima do das seções calmas (chão 0,10%, invenção 0,22%). As de bicho,
    /// doença e crédito variam mais e já trazem o erro delas na gravação. Medida mais ruidosa que isto não ganha folga por ser ruidosa.</summary>
    public const double LargestErrorNow = 0.003;

    /// <summary>Folga do nível (bytes por vivo).</summary>
    public const double LevelTolerance = 0.25;

    /// <summary>Seção menor que isto (bytes por vivo) não é julgada: abaixo dela são contadores soltos.</summary>
    public const double SmallSection = 2;

    /// <summary>O mundo num ano: vivos, mortos ainda inteiros à espera do arquivo frio, arquivados, pares de relação e o JSON de
    /// cada seção em bytes.</summary>
    public sealed record Sample(int Year, int Alive, int Dead, int Archived, int Relationships, Dictionary<string, long> SectionBytes);

    /// <summary>Nível por pessoa viva, inclinação e erro padrão dela entre as seeds, os dois em parcela do nível por ano.</summary>
    /// <param name="FixedBytes">Só na seção de tamanho fixo (mapa, clima, regras): os bytes dela inteira. Ela não acompanha a população, então
    /// por pessoa viva "crescia" quando a vila encolhia e "emagrecia" quando enchia: nível e inclinação são os do total.</param>
    /// <param name="Why">Por que esta seção foi regravada sozinha.</param>
    public sealed record Section(double BytesPerAlive, double SlopePerYear, double SlopeError,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? FixedBytes = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Why = null)
    {
        /// <summary>A inclinação de agora também é média de sorteio: a folga conta o erro das duas medidas, como a faixa de vitalidade (#583), o de agora até
        /// <see cref="LargestErrorNow"/>.</summary>
        internal double SteepestAllowed(Section now)
        {
            double error = Math.Min(now.SlopeError, LargestErrorNow);
            return Math.Max(0, SlopePerYear) + Math.Max(SlopeTolerance, ErrorsAllowed * Math.Sqrt(SlopeError * SlopeError + error * error));
        }
    }

    /// <param name="Relationships">Pares por pessoa viva (não bytes), na mesma conta.</param>
    public sealed record Baseline(Section Relationships, SortedDictionary<string, Section> Sections);

    public static Sample Observe(WorldState world, int year)
    {
        using var document = JsonDocument.Parse(WorldSnapshot.Serialize(world));
        var bytes = document.RootElement.EnumerateObject()
            .ToDictionary(section => section.Name, section => (long)Encoding.UTF8.GetByteCount(section.Value.GetRawText()));
        int alive = world.Npcs.Count(n => n.IsAlive);
        return new Sample(year, alive, world.Npcs.Count - alive, world.ColdArchive.AllNpcSummaries.Count, world.Relationships.Count, bytes);
    }

    /// <summary>Média, entre as corridas, do nível e da inclinação relativa de cada seção na janela.</summary>
    public static Baseline Summarize(IReadOnlyList<IReadOnlyList<Sample>> runs, int fromYear = FromYear, int toYear = int.MaxValue)
    {
        var windows = runs.Select(run => run.Where(s => s.Year >= fromYear && s.Year <= toYear && s.Alive > 0).ToArray()).ToArray();
        var names = windows.SelectMany(w => w).SelectMany(s => s.SectionBytes.Keys).Distinct();
        var sections = new SortedDictionary<string, Section>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var trend = Trend(windows, s => (double)s.SectionBytes.GetValueOrDefault(name) / s.Alive);
            if (trend.BytesPerAlive < SmallSection) continue;
            if (IsFixed(windows, name))
            {
                var whole = Trend(windows, s => s.SectionBytes.GetValueOrDefault(name));
                trend = whole with { BytesPerAlive = trend.BytesPerAlive, FixedBytes = whole.BytesPerAlive };
            }
            sections[name] = trend;
        }

        return new Baseline(Trend(windows, s => (double)s.Relationships / s.Alive), sections);
    }

    /// <summary>Tamanho fixo: em nenhuma corrida a seção varia, da primeira à última amostra da janela, mais do que a folga da inclinação deixaria.</summary>
    private static bool IsFixed(Sample[][] windows, string name) => windows.All(w =>
    {
        if (w.Length == 0) return true;
        long least = w.Min(s => s.SectionBytes.GetValueOrDefault(name)), most = w.Max(s => s.SectionBytes.GetValueOrDefault(name));
        return least > 0 && most - least <= least * SlopeTolerance * (w[^1].Year - w[0].Year);
    });

    // A inclinação de cada seed é dividida pelo nível médio de todas: uma seed em que a seção quase some não domina a conta.
    private static Section Trend(Sample[][] windows, Func<Sample, double> valueOf)
    {
        double level = windows.Average(w => w.Average(valueOf));
        if (level <= 0) return new Section(0, 0, 0);
        var slopes = windows.Select(w => Slope(w.Select(s => (double)s.Year).ToArray(), w.Select(valueOf).ToArray()) / level).ToArray();
        double mean = slopes.Average();
        double error = slopes.Length < 2 ? 0 : Math.Sqrt(slopes.Sum(s => (s - mean) * (s - mean)) / (slopes.Length - 1) / slopes.Length);
        return new Section(Math.Round(level, 1), Math.Round(mean, 5), Math.Round(error, 5));
    }

    private static double Slope(double[] x, double[] y)
    {
        double mx = x.Average(), my = y.Average();
        double spread = x.Sum(v => (v - mx) * (v - mx));
        return spread == 0 ? 0 : x.Zip(y, (a, b) => (a - mx) * (b - my)).Sum() / spread;
    }

    /// <summary>Motivos de reprovação; vazio = platô.</summary>
    public static IReadOnlyList<string> Verdict(Baseline actual, Baseline recorded)
    {
        var failures = new List<string>();
        foreach (var (name, now) in actual.Sections)
        {
            var before = recorded.Sections.GetValueOrDefault(name) ?? new Section(0, 0, 0);
            if (now.SlopePerYear > before.SteepestAllowed(now))
                failures.Add(Text($"{name} cresce com a idade do mundo: {now.SlopePerYear:P2} do nível por ano contra {before.SlopePerYear:P2} gravado, limite {before.SteepestAllowed(now):P2}. Dê horizonte ou compactação à seção."));
            if (now.FixedBytes is { } whole && before.FixedBytes is { } wholeBefore)
            {
                if (whole > wholeBefore * (1 + LevelTolerance))
                    failures.Add(Text($"{name} pesa mais: {whole:F0} contra {wholeBefore:F0} bytes gravados no total (seção de tamanho fixo), folga {LevelTolerance:P0}."));
            }
            else if (recorded.Sections.ContainsKey(name) && now.BytesPerAlive > before.BytesPerAlive * (1 + LevelTolerance))
                failures.Add(Text($"{name} pesa mais por pessoa viva: {now.BytesPerAlive:F0} contra {before.BytesPerAlive:F0} bytes gravados, folga {LevelTolerance:P0}."));
        }

        if (actual.Relationships.SlopePerYear > recorded.Relationships.SteepestAllowed(actual.Relationships))
            failures.Add(Text($"Relações por pessoa viva crescem {actual.Relationships.SlopePerYear:P2} por ano contra {recorded.Relationships.SlopePerYear:P2} gravado, limite {recorded.Relationships.SteepestAllowed(actual.Relationships):P2}."));
        return failures;
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    public static Baseline Recorded() =>
        JsonSerializer.Deserialize<Baseline>(File.ReadAllText(BaselinePath()))
        ?? throw new InvalidOperationException("snapshot-plateau.json vazio");

    public static void Record(Baseline measured) =>
        File.WriteAllText(BaselinePath(), JsonSerializer.Serialize(measured, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");

    /// <summary>Regrava só as seções <paramref name="names"/>; as outras e as relações ficam como estavam.</summary>
    public static Baseline With(Baseline recorded, Baseline measured, IEnumerable<string> names, string? why)
    {
        if (string.IsNullOrWhiteSpace(why)) throw new InvalidOperationException("seção regravada sem a causa: preencha LW_RECORD_WHY_SNAPSHOT_PLATEAU");
        var sections = new SortedDictionary<string, Section>(recorded.Sections, StringComparer.Ordinal);
        foreach (string name in names) sections[name] = measured.Sections[name] with { Why = why };
        return recorded with { Sections = sections };
    }

    private static string BaselinePath() =>
        Path.Combine(Path.GetDirectoryName(WakeEffectRatchet.BaselinePath())!, "snapshot-plateau.json");
}
