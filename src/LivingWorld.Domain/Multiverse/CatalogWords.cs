namespace LivingWorld.Domain.Multiverse;

/// <summary>O que os números de catálogo deste mundo querem dizer (bloco <c>Multiverse.Words</c>, #756): a chave é a mesma em qualquer período,
/// o número não. Sem isto, entre períodos diferentes, ofício, habilidade e carga não se traduzem.</summary>
public sealed record CatalogWords
{
    public IReadOnlyList<CatalogWord> Professions { get; init; } = [];
    public IReadOnlyList<CatalogWord> Skills { get; init; } = [];
    public IReadOnlyList<CatalogWord> Resources { get; init; } = [];

    /// <summary>Os dois nulos valem para o que só o cenário inteiro sabe: se aquele ofício ou recurso existe nele.</summary>
    public string? Validate(Func<int, bool>? isProfession = null, Func<int, bool>? isResource = null) =>
        Check(nameof(Professions), Professions, 0, isProfession) ?? Check(nameof(Skills), Skills, 0, null) ?? Check(nameof(Resources), Resources, 1, isResource);

    private static string? Check(string list, IReadOnlyList<CatalogWord>? words, int first, Func<int, bool>? exists)
    {
        string at = $"Multiverse.Words.{list}";
        if (words is null) return $"{at}: lista";
        var ids = new HashSet<int>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < words.Count; i++)
        {
            var word = words[i];
            if (word is null || word.Id < first) return $"{at}[{i}].Id: inteiro a partir de {first}";
            if (!ids.Add(word.Id)) return $"{at}[{i}].Id: repetido";
            if (exists is not null && !exists(word.Id)) return $"{at}[{i}].Id: {word.Id} não existe neste mundo";
            if (!IsKey(word.Key)) return $"{at}[{i}].Key: de 1 a 60 letras";
            if (!keys.Add(word.Key)) return $"{at}[{i}].Key: repetida";
            if (word.Name is { } name && !IsKey(name)) return $"{at}[{i}].Name: de 1 a 60 letras";
        }
        for (int i = 0; i < words.Count; i++)
            for (int j = 0; j < (words[i].Nearest?.Count ?? 0); j++)
            {
                string foreign = words[i].Nearest![j];
                if (!IsKey(foreign)) return $"{at}[{i}].Nearest[{j}]: de 1 a 60 letras";
                if (!keys.Add(foreign)) return $"{at}[{i}].Nearest[{j}]: {foreign} já tem par nesta lista";
            }
        return null;
    }

    private static bool IsKey(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 60;
}

/// <summary>O número <paramref name="Id"/> daqui é <paramref name="Key"/> em qualquer mundo; <paramref name="Name"/>: como se diz a quem joga (nulo =
/// a chave). <paramref name="Nearest"/>: as chaves de fora que aqui não existem e viram isto, por ser o mais parecido.</summary>
public sealed record CatalogWord(int Id, string Key, string? Name = null, IReadOnlyList<string>? Nearest = null);
