using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>#1368: um jeito de alguém passar a ter um poder. <see cref="Seen"/>: quem está por perto vê acontecer; <see cref="Born"/>: já nasceu assim, e o
/// genótipo o explica se o poder declara genética. Os números são o que a pessoa sente e quanto se lembra.</summary>
public sealed record PowerOriginKind(string Id, string Name, string Description, bool Seen = false, bool Born = false, int Salience = 0, double Joy = 0, double Fear = 0);

/// <summary>O que uma pessoa sente: <see cref="Strength"/> escala tudo.</summary>
public sealed record PowerFeeling(int Salience, double Joy = 0, double Fear = 0, double Grief = 0, double Strength = 1);

/// <summary>O nome, a descrição e as origens de um poder que um pacote define; a definição continua só no pacote.</summary>
public sealed record PowerLabel(string Id, string Name, string Description, IReadOnlyList<string> Origins);

/// <summary>O que vem junto com um poder. Sem energia declarada é o corpo que o aguenta: vem sempre que algum poder tem <see cref="Effect"/> acima de
/// <see cref="Above"/> e nenhum já o protege assim. Com fôlego (#1361) é o de quem corre: só quando a corrida
/// não gasta energia e nenhum poder já o traz; ele não paga mais nada. Com energia é a reserva: só quando a do corpo não paga; <see cref="Effect"/> nulo serve a qualquer um.</summary>
public sealed record PowerReserve(string? Effect, JsonObject Power, double Above = 0)
{
    public string Id => (string)Power["Id"]!;

    public bool IsBreath => Power["Breath"] is not null;

    public bool IsBody => Power["Energy"] is null && !IsBreath;

    /// <summary>É este, em qualquer tamanho?</summary>
    public bool Is(string powerId) => powerId == Id || !IsBody && powerId.StartsWith(Id + "-", StringComparison.Ordinal) && powerId[(Id.Length + 1)..].All(char.IsAsciiDigit);

    /// <summary>A reserva que paga <paramref name="need"/>: a de sempre ou, para um poder mais caro, uma maior, em centenas.</summary>
    internal JsonObject For(double need)
    {
        if (Power["Energy"] is null || need <= (double)Power["Energy"]!["Max"]!) return Power;
        var larger = (JsonObject)Power.DeepClone();
        double max = Math.Ceiling(need / 100) * 100;
        larger["Id"] = string.Create(CultureInfo.InvariantCulture, $"{Id}-{max:0}");
        larger["Energy"]!["Max"] = max;
        return larger;
    }
}

/// <summary>Um tipo de poder, na ordem em que a lista os mostra.</summary>
public sealed record PowerType(string Id, string Name, string Color);

/// <summary>O que um efeito diz do poder a quem o procura: o tipo, o desenho e as palavras de sempre ("correr", "voar").</summary>
public sealed record PowerSort(string Effect, string Type, string Icon, IReadOnlyList<string> Find);

/// <summary>#1368: o dado de <c>scenarios/catalog/powers.json</c>: nomes, origens, reservas e as palavras com que um token vira frase.</summary>
public sealed record PowerCatalogData(
    IReadOnlyList<PowerOriginKind> Origins, int NearTownCells, PowerFeeling Seen, PowerFeeling Lost, IReadOnlyList<PowerReserve> Reserves,
    IReadOnlyList<PowerLabel> Powers, IReadOnlyDictionary<string, string> Words, IReadOnlyList<PowerType> Types, IReadOnlyList<PowerSort> Sorts)
{
    private static readonly Lazy<PowerCatalogData> Shipped = new(() =>
        HomeLifeLoader.Embedded("powers")?["PowerCatalog"].Deserialize<PowerCatalogData>() ?? throw new InvalidOperationException("powers.json: vazio"));

    public static PowerCatalogData Embedded => Shipped.Value;

    public PowerOriginKind? Origin(string? id) => Origins.FirstOrDefault(o => o.Id == id);

    public PowerLabel? Label(string powerId) => Powers.FirstOrDefault(p => p.Id == powerId);

    /// <summary>Vem junto com outro poder; ninguém o dá nem o tira sozinho.</summary>
    public bool ComesAlong(string powerId) => Reserves.Any(r => r.Is(powerId));

    /// <summary>O que falta a <paramref name="given"/>, os poderes dados, em quem tem ao todo <paramref name="powers"/>: o que ela já tinha ajuda e não pede nada. Depende só do
    /// conjunto, nunca da ordem em que chegaram.</summary>
    /// <param name="known">O poder com este id que o mundo já define, e que vence o daqui: num mundo salvo antes do fôlego, o de quem corre ainda é uma reserva de energia.</param>
    internal IReadOnlyList<JsonObject> Along(IReadOnlyCollection<PowerDescriptor> powers, IReadOnlyCollection<PowerDescriptor> given, Func<string, PowerDescriptor?>? known = null)
    {
        var effects = powers.SelectMany(p => p.Effects).ToList();
        var along = Reserves.Where(r => r.IsBody && given.SelectMany(p => p.Effects).Any(e => Head(e) == r.Effect && Level(e) > r.Above)
            && !((JsonArray)r.Power["Effects"]!).All(e => Covered((string)e!, effects))).Select(r => r.Power).ToList();
        var breath = Reserves.FirstOrDefault(r => r.IsBreath && powers.All(p => p.Breath is null)
            && given.SelectMany(p => p.Effects).Any(e => e.Split(':') is [var head, var level] && head == r.Effect && Number(level) > r.Above));
        if (breath is not null) along.Add(breath.Power);
        double has = powers.Select(p => p.Energy?.Max ?? 0).Append(breath is null ? 0 : known?.Invoke(breath.Id)?.Energy?.Max ?? 0).Max(), needs = given.Select(EnergyNeeded).DefaultIfEmpty().Max();
        if (needs > has && Reserves.FirstOrDefault(r => !r.IsBody && !r.IsBreath
            && (r.Effect is null || given.Any(p => EnergyNeeded(p) > has && p.Effects.Any(e => Head(e) == r.Effect)))) is { } reserve) along.Add(reserve.For(needs));
        return along;
    }

    /// <summary>Um deles já dá isto, no mesmo tanto ou mais? O número é o fim do token; quem resiste a tudo resiste a isto.</summary>
    private static bool Covered(string effect, List<string> effects)
    {
        int cut = effect.LastIndexOf(':') + 1;
        return Gives(effect[..cut]) || Head(effect) == ResistMechanic.Key && Gives($"{ResistMechanic.Key}:{ResistMechanic.All}:");

        bool Gives(string token) => effects.Any(e => e.StartsWith(token, StringComparison.Ordinal) && !e[token.Length..].Contains(':') && Number(e[token.Length..]) >= Number(effect[cut..]));
    }

    private static double Level(string effect) => effect.Split(':') is [_, var level, ..] ? Number(level) : 0;

    public const string NoType = "outros";
    private const string Forms = "forms";

    /// <summary>O que os efeitos do poder dizem dele, o principal primeiro: o corpo que muda de forma sozinho é antes de tudo as formas; nos demais, a ordem
    /// é a dos efeitos. O que tira em vez de dar (<c>npc.health:-10</c>) é procurado antes com <c>:-</c>.</summary>
    public IReadOnlyList<PowerSort> SortsOf(PowerDescriptor power)
    {
        IEnumerable<string> heads = power.Effects.Select(e => e.Contains(":-", StringComparison.Ordinal) ? Head(e) + ":-" : Head(e));
        if (power.Forms is { Count: > 0 }) heads = power.Mode == "Passive" ? heads.Prepend(Forms) : heads.Append(Forms);
        return [.. heads.Distinct().Select(h => Sorts.FirstOrDefault(s => s.Effect == h)).OfType<PowerSort>()];
    }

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
