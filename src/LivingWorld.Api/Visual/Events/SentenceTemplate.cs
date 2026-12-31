using System.Text;

namespace LivingWorld.Api.Visual.Events;

/// <summary>#1465: a frase com lacunas de um acontecimento. <c>{0}</c> é a pessoa do campo 0; <c>[ ... ]</c> some inteiro quando falta o que está dentro
/// dele. A linguagem toda: <c>docs/domain/event-sentences.md</c>.</summary>
public sealed class SentenceTemplate
{
    private readonly record struct Piece(string Text, bool Slot);

    private readonly record struct Part(bool Optional, Piece[] Pieces);

    private readonly Part[] _parts;

    private SentenceTemplate(Part[] parts) => _parts = parts;

    /// <summary>As lacunas, na ordem, sem as chaves.</summary>
    public IEnumerable<string> Slots => _parts.SelectMany(p => p.Pieces).Where(p => p.Slot).Select(p => p.Text);

    public static SentenceTemplate Parse(string text)
    {
        var parts = new List<Part>();
        for (int at = 0; at < text.Length;)
        {
            bool optional = text[at] == '[';
            int end = optional ? text.IndexOf(']', at) : text.IndexOf('[', at);
            if (end < 0) end = optional ? throw new FormatException($"colchete aberto em «{text}»") : text.Length;
            parts.Add(new(optional, Pieces(optional ? text[(at + 1)..end] : text[at..end])));
            at = optional ? end + 1 : end;
        }

        return new([.. parts]);
    }

    private static Piece[] Pieces(string text)
    {
        var pieces = new List<Piece>();
        for (int at = 0; at < text.Length;)
        {
            int open = text.IndexOf('{', at);
            if (open < 0) { pieces.Add(new(text[at..], false)); break; }
            if (open > at) pieces.Add(new(text[at..open], false));
            int close = text.IndexOf('}', open);
            if (close < 0) throw new FormatException($"chave aberta em «{text}»");
            pieces.Add(new(text[(open + 1)..close], true));
            at = close + 1;
        }

        return [.. pieces];
    }

    /// <summary><paramref name="fill"/> responde a lacuna, ou nulo se não se sabe; fora dos colchetes vale então <paramref name="missing"/>.</summary>
    public string Render(Func<string, string?> fill, Func<string, string> missing)
    {
        var said = new StringBuilder();
        foreach (var part in _parts)
        {
            int start = said.Length;
            foreach (var piece in part.Pieces)
            {
                string? text = piece.Slot ? fill(piece.Text) : piece.Text;
                if (text is null && part.Optional) { said.Length = start; break; }
                said.Append(text ?? missing(piece.Text));
            }
        }

        if (said.Length > 0) said[0] = char.ToUpperInvariant(said[0]);
        return said.ToString();
    }
}
