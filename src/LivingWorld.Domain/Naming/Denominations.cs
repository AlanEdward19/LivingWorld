namespace LivingWorld.Domain.Naming;

/// <summary>O fato canônico de que uma cultura deu nome a uma coisa que nasceu no mundo (#96, base da nomeação da #61): o que
/// (<paramref name="Entity"/>, ex. <c>trade:123</c>), quem, quando e o <paramref name="Token"/> que identifica o nome. O texto não está
/// aqui: é apresentação (<see cref="NameLabel"/>).</summary>
public sealed record Denomination(string Entity, int Culture, int Token, long Tick, long? By = null)
{
    public string LabelKey => $"{Culture}|{Entity}";
}

/// <summary>As denominações do mundo, na ordem em que surgiram.</summary>
public sealed class DenominationBook
{
    public List<Denomination> Items { get; set; } = [];

    private Dictionary<(string, int), Denomination>? _byName;
    private HashSet<int>? _tokens;

    public Denomination? Find(string entity, int culture) => Index().GetValueOrDefault((entity, culture));

    public bool HasToken(int token) { Index(); return _tokens!.Contains(token); }

    /// <summary>Só se acrescenta nome; a lista que mudou de outro jeito (carga, teste) refaz o índice.</summary>
    public void Add(Denomination given)
    {
        var index = Index();
        Items.Add(given);
        index[(given.Entity, given.Culture)] = given;
        _tokens!.Add(given.Token);
    }

    private Dictionary<(string, int), Denomination> Index()
    {
        if (_byName is { } index && index.Count == Items.Count) return index;
        _byName = Items.ToDictionary(d => (d.Entity, d.Culture));
        _tokens = [.. Items.Select(d => d.Token)];
        return _byName;
    }

    /// <summary>A primeira cultura que deu nome a isto.</summary>
    public Denomination? First(string entity) => Items.Find(d => d.Entity == entity);
}

/// <summary>O texto de um nome já validado e de onde ele veio (o cenário ou o provedor). Só para a tela. <paramref name="Female"/>: a forma
/// feminina, quando quem escreveu a deu.</summary>
public sealed record NameLabel(string Text, string Source, string? Female = null)
{
    /// <summary>A chave do nome que o autor do mundo escreveu: vale para todas as culturas.</summary>
    public static string AuthoredKey(string entity) => $"authored|{entity}";
}

/// <summary>O que um nome proposto precisa ser para o motor o aceitar: curto, só letras do alfabeto do período e único. Quem propõe nunca
/// decide: recusado, fica o nome composto pelo motor.</summary>
public static class ProposedNameRules
{
    public const int MinLength = 3, MaxLength = 32, MaxWords = 3;

    /// <summary>O nome pronto para guardar, ou nulo e o motivo em <paramref name="error"/>.</summary>
    /// <param name="periodNames">Os nomes que o período já escreve: dizem o alfabeto dele.</param>
    /// <param name="taken">Os nomes que já têm dono (sem distinção de caixa).</param>
    public static string? Accept(string? proposed, IEnumerable<string> periodNames, IEnumerable<string> taken, out string error)
    {
        string text = (proposed ?? "").Trim().Trim('"', '“', '”', '\'', '.', '!').Trim();
        error = "";
        if (text.Length < MinLength || text.Length > MaxLength) { error = $"tamanho: de {MinLength} a {MaxLength} letras"; return null; }
        string[] words = text.Split(' ');
        if (words.Length > MaxWords || words.Any(w => w.Length == 0)) { error = $"palavras: até {MaxWords}, separadas por um espaço"; return null; }
        var alphabet = periodNames.SelectMany(n => n).Where(char.IsLetter).Select(ScriptOf).ToHashSet();
        if (alphabet.Count == 0) alphabet.Add(0);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLetter(c))
            {
                if (alphabet.Contains(ScriptOf(c))) continue;
                error = "idioma: letra fora do alfabeto do período";
                return null;
            }
            bool between = i > 0 && i < text.Length - 1 && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1]);
            if (c is ' ' or '-' or '\'' && between) continue;
            error = "caractere: só letras, espaço, hífen e apóstrofo entre letras";
            return null;
        }
        text = char.ToUpperInvariant(text[0]) + text[1..];
        if (taken.Any(t => string.Equals(t, text, StringComparison.OrdinalIgnoreCase))) { error = "único: o nome já existe"; return null; }
        return text;
    }

    /// <summary>A escrita de uma letra: o latim inteiro (com acentos) é uma só; as outras, por bloco de 256.</summary>
    private static int ScriptOf(char c) => c < 0x250 || c is >= '\u1E00' and < '\u1F00' ? 0 : c >> 8;
}
