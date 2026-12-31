using System.Collections.Frozen;
using System.Text.Json;
using LivingWorld.Domain.History;

namespace LivingWorld.Api.Visual.Events;

/// <summary>#1465: uma frase do arquivo: o assunto, a frase de um acontecimento, a de vários iguais (<c>{n}</c>) e se é miudeza (sem dizer, o peso decide).</summary>
public sealed record EventSentence(string Topic, string One, string Many, bool? Small = null)
{
    public SentenceTemplate Template { get; } = SentenceTemplate.Parse(One);
}

/// <summary>A frase que vale quando o campo do acontecimento diz outra coisa. <c>When</c>: <c>2=casa</c> (campo e valor), <c>last=ponte</c> (o último
/// campo) ou <c>source=flora-lifecycle</c> (o sistema que o gravou).</summary>
public sealed record SentenceVariant(string When, EventSentence Sentence);

/// <summary>Namoro, casamento, gravidez: com alguém menor de idade entre os campos <c>Who</c>, a frase é outra, sem nada disso.</summary>
public sealed record YoungSentence(IReadOnlyList<int> Who, EventSentence Sentence);

/// <param name="Deed">Em que campos do registro está quem fez isto por vontade própria (vazio: aconteceu, ninguém fez).</param>
/// <param name="DeedWhen">Só foi feito por ele se algum destes («campo=valor») valer; vazio, sempre.</param>
public sealed record KindSentences(EventSentence Main, IReadOnlyList<SentenceVariant> Variants, YoungSentence? Young, IReadOnlyList<int> Deed, IReadOnlyList<string> DeedWhen);

/// <summary>#1465: as frases da lista de acontecimentos, uma por espécie, do dado <c>src/LivingWorld.Api/Visual/Events/sentences.json</c> (embutido). A linguagem das
/// frases está em <c>docs/domain/event-sentences.md</c>.</summary>
public sealed class EventSentences
{
    public static EventSentences Default { get; } = Load();

    public required FrozenDictionary<WorldEventKind, KindSentences> Kinds { get; init; }

    /// <summary>O crime de que só se mostra o registro: sem nome, sem o que foi.</summary>
    public required EventSentence Record { get; init; }

    /// <summary>O peso (0–100) abaixo do qual a linha é miudeza e vem recolhida.</summary>
    public required int SmallBelow { get; init; }

    /// <summary>Quanto sobe, para o personagem, o que é dele, dos seus e de quem ele conhece.</summary>
    public required (int Self, int Family, int Known) Nearness { get; init; }

    private static EventSentences Load()
    {
        using var stream = typeof(EventSentences).Assembly.GetManifestResourceStream("event.sentences.json")
            ?? throw new InvalidOperationException("event.sentences.json não está embutido na API");
        using var document = JsonDocument.Parse(stream);
        return Read(document.RootElement);
    }

    public static EventSentences Read(JsonElement root)
    {
        var hidden = Sentence(root.GetProperty("private"), null);
        var near = root.GetProperty("nearness");
        return new EventSentences
        {
            Record = Sentence(root.GetProperty("record"), null),
            SmallBelow = root.GetProperty("smallBelow").GetInt32(),
            Nearness = (near.GetProperty("self").GetInt32(), near.GetProperty("family").GetInt32(), near.GetProperty("known").GetInt32()),
            Kinds = root.GetProperty("kinds").EnumerateObject().ToFrozenDictionary(k => Enum.Parse<WorldEventKind>(k.Name), k => Of(k.Value, hidden)),
        };
    }

    private static KindSentences Of(JsonElement kind, EventSentence hidden)
    {
        var main = Sentence(kind, null);
        var variants = kind.TryGetProperty("variants", out var list)
            ? list.EnumerateArray().Select(v => new SentenceVariant(v.GetProperty("when").GetString()!, Sentence(v, main))).ToArray() : [];
        YoungSentence? young = null;
        if (kind.TryGetProperty("young", out var y))
            young = new([.. y.GetProperty("who").EnumerateArray().Select(i => i.GetInt32())],
                y.TryGetProperty("one", out var one) ? new EventSentence(main.Topic, one.GetString()!, main.Many) : hidden);
        return new(main, variants, young,
            kind.TryGetProperty("deed", out var deed) ? [.. deed.EnumerateArray().Select(i => i.GetInt32())] : [],
            kind.TryGetProperty("deedWhen", out var when) ? [.. when.EnumerateArray().Select(w => w.GetString()!)] : []);
    }

    private static EventSentence Sentence(JsonElement e, EventSentence? main) => new(
        e.TryGetProperty("topic", out var topic) ? topic.GetString()! : main!.Topic, e.GetProperty("one").GetString()!, e.GetProperty("many").GetString()!,
        e.TryGetProperty("small", out var small) ? small.GetBoolean() : null);
}
