using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>#1368: um jeito de alguém passar a ter um poder. <see cref="Seen"/>: quem está por perto vê acontecer; <see cref="Born"/>: já nasceu assim, e o
/// genótipo o explica se o poder declara genética. Os números são o que a pessoa sente e quanto se lembra.</summary>
public sealed record PowerOriginKind(string Id, string Name, string Description, bool Seen = false, bool Born = false, int Salience = 0, double Joy = 0, double Fear = 0);

/// <summary>O que uma pessoa sente: <see cref="Strength"/> escala tudo.</summary>
public sealed record PowerFeeling(int Salience, double Joy = 0, double Fear = 0, double Grief = 0, double Strength = 1);

/// <summary>O nome, a descrição e as origens de um poder que um pacote define; a definição continua só no pacote.</summary>
public sealed record PowerLabel(string Id, string Name, string Description, IReadOnlyList<string> Origins);

/// <summary>A reserva que vem junto quando o corpo não tem com que pagar o poder; <see cref="Effect"/> nulo serve a qualquer um.</summary>
public sealed record PowerReserve(string? Effect, JsonObject Power)
{
    public string Id => (string)Power["Id"]!;
}

/// <summary>#1368: o dado de <c>scenarios/catalog/powers.json</c>: nomes, origens, reservas e as palavras com que um token vira frase.</summary>
public sealed record PowerCatalogData(
    IReadOnlyList<PowerOriginKind> Origins, int NearTownCells, PowerFeeling Seen, PowerFeeling Lost, IReadOnlyList<PowerReserve> Reserves,
    IReadOnlyList<PowerLabel> Powers, IReadOnlyDictionary<string, string> Words)
{
    private static readonly Lazy<PowerCatalogData> Shipped = new(() =>
        HomeLifeLoader.Embedded("powers").Deserialize<PowerCatalogData>() ?? throw new InvalidOperationException("powers.json: vazio"));

    public static PowerCatalogData Embedded => Shipped.Value;

    public PowerOriginKind? Origin(string? id) => Origins.FirstOrDefault(o => o.Id == id);

    public PowerLabel? Label(string powerId) => Powers.FirstOrDefault(p => p.Id == powerId);

    public PowerReserve? ReserveFor(PowerDescriptor power) =>
        Reserves.FirstOrDefault(r => r.Effect is null || power.Effects.Any(e => Head(e) == r.Effect));

    /// <summary>O token em português; vazio = detalhe que não se mostra. O que o dado não conhece sai como está.</summary>
    public string Say(string token)
    {
        string[] parts = token.Split(':');
        string head = parts[0];
        string[] rest = parts[1..];
        if (!Words.TryGetValue($"{head}/{rest.Length}", out var format) && !Words.TryGetValue(head, out format)) return token;
        for (int i = 0; i < rest.Length; i++) format = format.Replace($"{{{i}}}", Words.GetValueOrDefault(rest[i], rest[i]));
        return format;
    }

    public string NameOf(string token) => Words.GetValueOrDefault(token, token.Replace('-', ' '));

    internal static string Head(string token) => token.Split(':', 2)[0];

    /// <summary>Quanta energia o poder pede de uma vez: o maior custo de uso ou, no que gasta por segundo, um segundo dele.</summary>
    internal static double EnergyNeeded(PowerDescriptor power)
    {
        double most = 0;
        foreach (string cost in power.Costs)
            if (cost.Split(':') is ["energy.spend", var spend]) most = Math.Max(most, Number(spend));
        foreach (string effect in power.Effects)
            if (effect.Split(':') is ["movement.sprint", _, var drain]) most = Math.Max(most, Number(drain));
        return most;
    }

    private static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
}
