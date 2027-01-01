using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>Um deslizante de um cartão. <see cref="Field"/> vazio: preenche <c>{Id}</c> do efeito; senão, o campo de <c>Cast</c>. O número do token é o da tela vezes
/// <see cref="Scale"/>. <see cref="Weight"/>: o quanto ele encarece o poder. <see cref="Measure"/>: a escala de palavras, ou <c>dano</c> e <c>cura</c>, que o motor calcula.</summary>
public sealed record MakerControl(
    string Id, string Name, double Min, double Max, double Step, double Start, string Unit, double Weight = 0, string Measure = "", string Field = "", double Scale = 1);

/// <summary>Um desenho do cartão. Com <see cref="ScaleBy"/>, o tamanho segue esse deslizante; com <see cref="Run"/>, é o rastro de quem corre.</summary>
public sealed record MakerShape(string Id, string Name, string Kind, double Width, double Scale, string? ScaleBy = null, double ScaleTimes = 1, string? Run = null);

/// <summary>Um "o que ele faz". <see cref="Effects"/> são os tokens do motor com <c>{materia}</c> e os deslizantes no lugar dos campos; <see cref="With"/>, o que o poder leva a mais.</summary>
public sealed record MakerCard(
    string Id, string Name, string Description, string Icon, IReadOnlyList<string> Effects, string Mode, string Call, double Price, IReadOnlyList<MakerControl> Controls,
    string? Matter = null, IReadOnlyList<MakerShape>? Shapes = null, IReadOnlyList<string>? From = null, JsonObject? Cast = null, JsonObject? With = null, JsonObject? Camera = null);

/// <summary>Uma matéria: o tipo de dano que o motor entende e a cara e o som que ela dá ao efeito.</summary>
public sealed record MakerMatter(
    string Id, string Name, string Of, string Type, IReadOnlyList<string>? Colors = null, double Noise = 0, double Light = 0, double Intensity = 1, JsonObject? Sound = null);

public sealed record MakerPay(string Id, string Name, string Token, double Rate, int Most);

public sealed record MakerChoice(
    string Id, string Name, double Times = 1, string? Reliability = null, IReadOnlyList<string>? Failures = null, JsonObject? Genetics = null);

public sealed record MakerWords(double UpTo, string Text);

/// <summary>Um pedaço do poder que um cartão conhece: de que efeito em diante, quantos, a matéria e os números, com o que cada um quer dizer.</summary>
public sealed record MakerPart(int At, int Count, string Card, string? Matter, IReadOnlyDictionary<string, double> Values, IReadOnlyDictionary<string, string> Says);

/// <summary>O que o motor diz de um poder em construção. <see cref="Error"/> nulo = serve; <see cref="ErrorAt"/>, o campo que o causou. <see cref="Price"/>: quanto ele
/// deveria custar em cada moeda; vazio = ele faz algo que a conta não conhece, e o preço dele fica como veio. <see cref="Blocked"/>: os cartões que não se somam a ele, com o
/// motivo. <see cref="Uses"/>: quantas vezes seguidas quem está inteiro o usa (nulo = sem limite). Os tempos e distâncias são os que o jogo usa.</summary>
public sealed record MakerVerdict(
    string? Error, string? ErrorAt, string Summary, IReadOnlyList<string> Does, IReadOnlyList<string> Costs, IReadOnlyList<string> WeakTo,
    IReadOnlyDictionary<string, int> Price, int? Uses, IReadOnlyList<MakerPart> Parts,
    long WindupMs, long DurationMs, long CooldownMs, double? Mps, double? RangeM, double? RadiusM, long HoldMs, IReadOnlyDictionary<string, string> Blocked);

/// <summary>#1440: o dado de <c>scenarios/catalog/power-maker.json</c>, com que o jogador monta um poder, e a conta do que ele faz e custa. Nenhum sistema da simulação o
/// lê: o que sai daqui é um poder comum, em tokens.</summary>
public sealed record PowerMaker(
    IReadOnlyList<MakerCard> Cards, IReadOnlyList<MakerMatter> Matters, MakerMatter Any, IReadOnlyList<string> Colors, IReadOnlyList<MakerChoice> Tones,
    IReadOnlyList<MakerChoice> Sockets, IReadOnlyList<MakerPay> Pays, JsonObject Energy, IReadOnlyList<MakerChoice> Weaknesses, int WeakFactor, IReadOnlyList<MakerChoice> Risks,
    IReadOnlyList<string> Sources, IReadOnlyList<MakerChoice> Heirs, IReadOnlyDictionary<string, IReadOnlyList<MakerWords>> Measures, int House)
{
    private const string Matter = "materia", Trail = "rastro", EnergyToken = "energy.spend";
    private const int FullHealth = 100;

    /// <summary>Quantos cartões cabem num poder.</summary>
    public const int MostParts = 4;

    private static readonly Lazy<PowerMaker> Shipped = new(() =>
        HomeLifeLoader.Embedded("power-maker")?["PowerMaker"].Deserialize<PowerMaker>() ?? throw new InvalidOperationException("power-maker.json: vazio"));

    public static PowerMaker Embedded => Shipped.Value;

    /// <summary>Os efeitos do cartão com estes números (os de partida, no que faltar).</summary>
    public IReadOnlyList<string> Tokens(MakerCard card, IReadOnlyDictionary<string, double>? values = null, string? matter = null, string trail = "rastro") =>
        [.. card.Effects.Select(effect =>
        {
            string token = effect.Replace($"{{{Matter}}}", TypeOf(matter ?? card.Matter), StringComparison.Ordinal).Replace($"{{{Trail}}}", trail, StringComparison.Ordinal);
            foreach (var control in card.Controls)
                token = token.Replace($"{{{control.Id}}}", Text((values?.GetValueOrDefault(control.Id, control.Start) ?? control.Start) * control.Scale), StringComparison.Ordinal);
            return token;
        })];

    private string TypeOf(string? matter) => (Matters.Append(Any).FirstOrDefault(m => m.Id == matter) ?? Any).Type;

    private static string Text(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>O que o poder em construção faz, custa e sofre. <paramref name="error"/>: o que o leitor do cenário já recusou.</summary>
    public MakerVerdict Weigh(JsonObject block, double strikeReachM, string? error = null)
    {
        var read = ExtraordinaryScenarioLoader.Load(PowerParcel.Of(block).ToJsonString());
        error ??= read.Error;
        if (!read.IsSuccess || read.Value!.Descriptors.FirstOrDefault() is not { } power)
            return new MakerVerdict(Plain(error), At(error), "", [], [], [], new Dictionary<string, int>(), null, [], 0, 0, 0, null, null, null, 0, new Dictionary<string, string>());
        var data = PowerCatalogData.Embedded;
        var parts = PartsOf(power);
        double price = 0;
        foreach (var part in parts) price += PriceOf(part);
        bool whole = parts.Sum(p => p.Count) == power.Effects.Count;
        Dictionary<string, int> prices = !whole ? [] : Pays.Where(p => p.Rate > 0).ToDictionary(p => p.Id, p => price <= 0 ? 0 : Math.Clamp((int)Math.Round(price * p.Rate, MidpointRounding.AwayFromZero), 1, p.Most));
        var aim = PowerAim.Of(power, strikeReachM);
        var shots = power.Effects.Select(e => PowerShots.TryRead(e, out var shot) ? shot : (PowerShot?)null).OfType<PowerShot>().ToList();
        long hold = power.Effects.Max(e => GrabMechanic.Grab.TryParse(e, out var grab) ? grab.HoldMs : 0);
        var cast = power.Cast;
        IReadOnlyList<string> does = [.. power.Effects.Select(data.Say).Where(t => t.Length > 0)], costs = [.. power.Costs.Select(data.Say).Where(t => t.Length > 0)];
        IReadOnlyList<string> weak = [.. power.IntrinsicVulnerabilities.Select(v => data.NameOf(PowerCatalogData.Head(v))).Distinct()];
        return new MakerVerdict(Plain(error), At(error), Sentence(power, parts, does, costs, weak), does, costs, weak, prices, UsesOf(power), parts,
            cast?.WindupMs ?? 0, cast?.DurationMs ?? 0, cast?.CooldownMs ?? 0, shots.Where(s => s.Kind == PowerShotKind.Projectile).Select(s => (double?)s.Mps).FirstOrDefault(),
            aim.RangeM, aim.RadiusM, hold, BlockedFor(power, parts));
    }

    /// <summary>Os cartões que não se somam a este poder, e por quê. Quem decide o que sai junto é o motor (<see cref="PowerBlend"/>).</summary>
    private Dictionary<string, string> BlockedFor(PowerDescriptor power, IReadOnlyList<MakerPart> parts)
    {
        var why = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var card in Cards)
            if (Unfit(card) is { } reason) why[card.Id] = reason;
        return why;

        string? Unfit(MakerCard card) =>
            parts.Count >= MostParts ? $"Um poder faz no máximo {MostParts} coisas. Tire uma, ou crie outro poder."
            : card.Mode != power.Mode ? card.Mode == "Passive" ? "Este vale o tempo todo, e o poder só age quando é usado." : "Este só age quando é usado, e o poder vale o tempo todo."
            : card.With is not null ? "Este tem um fôlego só dele: comece um poder novo por ele."
            : PowerBlend.Refusal(power.Effects, Tokens(card));
    }

    /// <summary>Dois pedaços do mesmo poder que nunca sairiam juntos (um poder escrito à mão pode ter isso), ou nulo.</summary>
    private static string? Clash(PowerDescriptor power, IReadOnlyList<MakerPart> parts)
    {
        for (int i = 1; i < parts.Count; i++)
            if (PowerBlend.Refusal([.. power.Effects.Take(parts[i].At)], [.. power.Effects.Skip(parts[i].At).Take(parts[i].Count)]) is { } why) return why;
        return null;
    }

    private string Sentence(PowerDescriptor power, IReadOnlyList<MakerPart> parts, IReadOnlyList<string> does, IReadOnlyList<string> costs, IReadOnlyList<string> weak)
    {
        string text = Capital(does.Count > 0 ? List(does) : "não faz nada que se veja");
        if (parts.SelectMany(p => p.Says.Where(s => ControlOf(p, s.Key)?.Measure == "dano").Select(s => s.Value)).FirstOrDefault() is { } hurt) text += $": {hurt}";
        text += ".";
        if (power.Mode == "Passive") text += power.Breath is null ? " Vale sempre, sem gastar nada." : " Cansa, e o fôlego volta sozinho.";
        else text += costs.Count > 0 ? $" Gasta {List(costs)}." : " Não gasta nada.";
        if (power.Cast is { CooldownMs: > 0 } cast) text += $" Volta em {Brazil(cast.CooldownMs / 1000d)} s.";
        if (weak.Count > 0) text += $" Quem o tem sofre mais com {List(weak)}.";
        if (power.Reliability != "Guaranteed") text += " Às vezes falha.";
        if (Clash(power, parts) is { } clash) text += $" Assim ele não sai: {clash}";
        return text;
    }

    private static string List(IReadOnlyList<string> items) => items.Count < 2 ? string.Concat(items) : string.Join(", ", items.SkipLast(1)) + " e " + items[^1];

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Brazil(double value) => Text(Math.Round(value, 1)).Replace('.', ',');

    private int? UsesOf(PowerDescriptor power)
    {
        double? least = null;
        foreach (string cost in power.Costs)
        {
            if (cost.Split(':') is not [var head, var amount] || !double.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out double spend) || spend <= 0) continue;
            double has = head == EnergyToken ? power.Energy?.Max ?? (double)Energy["Max"]! : FullHealth;
            least = Math.Min(least ?? double.MaxValue, has / spend);
        }
        return least is { } uses ? (int)Math.Floor(uses) : null;
    }

    /// <summary>Os pedaços do poder que algum cartão conhece, na ordem; o que nenhum conhece fica de fora e a tela o mostra como está.</summary>
    private List<MakerPart> PartsOf(PowerDescriptor power)
    {
        var parts = new List<MakerPart>();
        var cards = Cards.OrderByDescending(c => c.Effects.Count).ThenByDescending(Fixed).ToList(); // o que fixa um número vence o que o deixa solto
        for (int at = 0; at < power.Effects.Count;)
        {
            var found = cards.Select(card => Match(card, power, at)).FirstOrDefault(p => p is not null);
            if (found is not null) parts.Add(found);
            at += found?.Count ?? 1;
        }
        return parts;
    }

    /// <summary>Quantos campos dos efeitos do cartão já vêm escritos.</summary>
    private static int Fixed(MakerCard card) => card.Effects.Sum(e => e.Split(':').Count(field => !field.Contains('{')));

    private MakerPart? Match(MakerCard card, PowerDescriptor power, int at)
    {
        if (at + card.Effects.Count > power.Effects.Count) return null;
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        string? type = null;
        for (int i = 0; i < card.Effects.Count; i++)
        {
            string[] want = card.Effects[i].Split(':'), have = power.Effects[at + i].Split(':');
            if (want.Length != have.Length) return null;
            for (int k = 0; k < want.Length; k++)
            {
                string slot = want[k].TrimStart('+');
                if (!slot.StartsWith('{')) { if (want[k] != have[k]) return null; continue; }
                slot = slot.Trim('{', '}');
                if (slot == Matter) type = have[k];
                else if (slot != Trail)
                {
                    if (!double.TryParse(have[k], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value < 0) return null;
                    values[slot] = value / card.Controls.First(c => c.Id == slot).Scale;
                }
            }
        }
        foreach (var control in card.Controls.Where(c => c.Field.Length > 0))
            values[control.Id] = (control.Field == "WindupMs" ? power.Cast?.WindupMs ?? 0 : power.Cast?.CooldownMs ?? 0) / control.Scale;
        var says = card.Controls.Where(c => values.ContainsKey(c.Id)).ToDictionary(c => c.Id, c => Says(c, values[c.Id]), StringComparer.Ordinal);
        string? matter = type is null ? null : type == Any.Type ? Any.Id : (Matters.FirstOrDefault(m => m.Id == card.Matter && m.Type == type) ?? Matters.FirstOrDefault(m => m.Type == type))?.Id;
        return new MakerPart(at, card.Effects.Count, card.Id, matter, values, says);
    }

    private MakerControl? ControlOf(MakerPart part, string id) => Cards.First(c => c.Id == part.Card).Controls.FirstOrDefault(c => c.Id == id);

    private double PriceOf(MakerPart part)
    {
        var card = Cards.First(c => c.Id == part.Card);
        double price = card.Price;
        foreach (var control in card.Controls.Where(c => c.Weight != 0))
            price *= DeterministicMath.Exp(control.Weight * DeterministicMath.Log(Math.Max(part.Values.GetValueOrDefault(control.Id, control.Start), control.Step) / Math.Max(control.Start, control.Step)));
        return price;
    }

    /// <summary>O número em algo que se imagina. O dano sai das regras do jogo: a vida de uma pessoa sem defesa e o que uma casa aguenta.</summary>
    private string Says(MakerControl control, double value)
    {
        if (control.Measure == "dano")
        {
            int harm = (int)Math.Round(value);
            if (harm <= 0) return "não machuca";
            int hits = (int)Math.Ceiling((FullHealth - AliveNpcIndex.EndangeredHealth) / (double)harm), house = (int)Math.Ceiling(StructureDamage.PointsOf(House, 1) / (double)harm);
            return $"mata uma pessoa comum em {hits} {(hits == 1 ? "acerto" : "acertos")} e derruba uma casa pequena em {house}";
        }
        if (control.Measure == "cura")
        {
            int uses = (int)Math.Ceiling(FullHealth / Math.Max(value, 1));
            return uses == 1 ? "põe de pé quem estava morrendo" : $"{uses} vezes para salvar quem estava morrendo";
        }
        return Measures.GetValueOrDefault(control.Measure)?.FirstOrDefault(w => value <= w.UpTo)?.Text ?? "";
    }

    /// <summary>O motivo sem o caminho do bloco.</summary>
    private static string? Plain(string? error)
    {
        int at = error?.IndexOf("].", StringComparison.Ordinal) ?? -1;
        return at >= 0 && error!.StartsWith("Extraordinary.", StringComparison.Ordinal) ? error[(at + 2)..] : error;
    }

    private static string? At(string? error)
    {
        string? plain = Plain(error);
        return plain is null ? null : new string([.. plain.TakeWhile(char.IsAsciiLetter)]);
    }

    /// <summary>O poder pronto com a aparência dele, para servir de ponto de partida a outro. Nulo no que muda o corpo de forma: isso ainda não se monta aqui.</summary>
    public static JsonObject? Copyable(PowerCatalogEntry entry)
    {
        if (entry.Parcel is not { } parcel || (parcel["Extraordinary"]?["Descriptors"] as JsonArray)?.FirstOrDefault(d => PowerParcel.IdOf(d) == entry.Id) is not JsonObject power
            || power["Forms"] is not null) return null;
        var block = (JsonObject)power.DeepClone();
        var look = new JsonObject();
        foreach (string key in new[] { "effects", "runs" })
            if (parcel[Packs.Presentation.PresentationLoader.Block]?[key] is JsonArray { Count: > 0 } list) look[key] = list.DeepClone();
        if (look.Count > 0 && block[Packs.Presentation.PresentationLoader.PowerLook] is null) block[Packs.Presentation.PresentationLoader.PowerLook] = look;
        return block;
    }
}
