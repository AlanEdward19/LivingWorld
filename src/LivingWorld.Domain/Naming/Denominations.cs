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

/// <summary>O texto de um nome já validado e de onde ele veio (o cenário; num save antigo, também a LLM, que hoje não dá nome a nada: #1458). Só para a tela. <paramref name="Female"/>: a forma
/// feminina, quando quem escreveu a deu.</summary>
public sealed record NameLabel(string Text, string Source, string? Female = null)
{
    /// <summary>A chave do nome que o autor do mundo escreveu: vale para todas as culturas.</summary>
    public static string AuthoredKey(string entity) => $"authored|{entity}";
}
