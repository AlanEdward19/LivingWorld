using System.Globalization;
using System.Text;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>#204: a renda que os visitantes de lazer deixam em cada cidade, lida dos eventos de chegada e de partida (sem tocar no mundo):
/// visitantes, noites, moeda da cama e do mercado, horas lá e por que foram embora.</summary>
public sealed class VisitTally
{
    public sealed record CityRow(int Visitors, int Left, long Nights, long Lodging, long Market, long HoursThere);

    public SortedDictionary<string, CityRow> ByCity { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> LeftBecause { get; } = new(StringComparer.Ordinal);

    public void Record(WorldEvent evt)
    {
        if (evt.Kind is not (WorldEventKind.VisitorArrived or WorldEventKind.VisitorLeft)) return;
        var f = evt.Payload.Split('|');
        var row = ByCity.GetValueOrDefault(f[2]) ?? new CityRow(0, 0, 0, 0, 0, 0);
        if (evt.Kind == WorldEventKind.VisitorArrived) { ByCity[f[2]] = row with { Visitors = row.Visitors + 1 }; return; }
        long N(int i) => long.Parse(f[i], CultureInfo.InvariantCulture);
        ByCity[f[2]] = row with
        {
            Left = row.Left + 1,
            HoursThere = row.HoursThere + N(5),
            Nights = row.Nights + N(6),
            Lodging = row.Lodging + N(7),
            Market = row.Market + N(8),
        };
        LeftBecause[f[9]] = LeftBecause.GetValueOrDefault(f[9]) + 1;
    }

    /// <summary>Uma linha por cidade visitada de cada rodada, e os motivos da partida no conjunto; vazio sem visita nenhuma.</summary>
    public static string Summarize(IReadOnlyList<(ulong Seed, VisitTally Tally)> runs)
    {
        if (runs.All(r => r.Tally.ByCity.Count == 0)) return "";
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("visitas de lazer (renda por cidade visitada):");
        var why = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (seed, tally) in runs)
        {
            foreach (var (city, r) in tally.ByCity)
                sb.AppendLine(inv, $"  seed={seed} cidade={city} visitantes={r.Visitors} noites={r.Nights} cama={r.Lodging} mercado={r.Market} horas/visita={(r.Left == 0 ? 0 : r.HoursThere / (double)r.Left):F1}");
            foreach (var (reason, n) in tally.LeftBecause) why[reason] = why.GetValueOrDefault(reason) + n;
        }
        sb.Append("  foram embora: ").AppendLine(string.Join(' ', why.Select(w => $"{w.Key}={w.Value}")));
        return sb.ToString();
    }
}
