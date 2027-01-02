using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Organizations;

/// <summary>Regras de organização do cenário (#116, bloco <c>Organizations</c>). Sem o bloco nada roda e nada entra no snapshot. Os
/// tipos são dado: guilda, governo (#117), escola (#122) e facção usam o mesmo ciclo de vida, e o motor não conhece nome de tipo.</summary>
public sealed record OrganizationRules
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<OrganizationType> Types { get; init; } = MedievalOrganizations.Types;

    /// <summary>#1504: as que já existem quando o mundo abre. Nulo = nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<FoundedOrganization>? Founded { get; init; }

    public OrganizationType? Find(string id)
    {
        foreach (var type in Types) if (type.Id == id) return type;
        return null;
    }

    /// <summary>Erro com o caminho do campo, ou nulo.</summary>
    public string? Validate()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in Types)
        {
            string at = $"Types['{t.Id}']";
            if (string.IsNullOrWhiteSpace(t.Id)) return "Types: Id vazio";
            if (!seen.Add(t.Id)) return $"{at}: Id repetido";
            if (t.MinMembers < 1) return $"{at}.MinMembers: deve ser ao menos 1";
            if (t.Places < 0) return $"{at}.Places: negativo";
            if (t.MinAge < 0) return $"{at}.MinAge: negativo";
            if (t.Side is { } side && side is not ("vigilant" or "outlaw")) return $"{at}.Side: use vigilant ou outlaw";
            if (t.FoundingMembers < t.MinMembers) return $"{at}.FoundingMembers: menor que MinMembers";
            if (!Within(t.FoundingTrust, 0, 100)) return $"{at}.FoundingTrust: fora de [0,100]";
            if (!Within(t.AdmissionTrust, 0, 100)) return $"{at}.AdmissionTrust: fora de [0,100]";
            if (!Within(t.JoinPerMonth, 0, 1)) return $"{at}.JoinPerMonth: fora de [0,1]";
            if (!Within(t.DuesShare, 0, 1)) return $"{at}.DuesShare: fora de [0,1]";
            if (t.DuesReserveDays < 0) return $"{at}.DuesReserveDays: negativo";
            if (t.TreasuryTargetDays < 0) return $"{at}.TreasuryTargetDays: negativo";
            if (!Within(t.HiringWeight, 0, 10)) return $"{at}.HiringWeight: fora de [0,10]";
            if (!SuccessionRules.Known.Contains(t.Succession))
                return $"{at}.Succession: use {string.Join(", ", SuccessionRules.Known)}";
            if (!Within(t.Teaching, 0, 10)) return $"{at}.Teaching: fora de [0,10]";
            if (t.Guarantee is { } guarantee && !Within(guarantee.TreasuryShare, 0, 1)) return $"{at}.Guarantee.TreasuryShare: fora de [0,1]";
            if (t.Relief is { } relief && !Within(relief.TreasuryShare, 0, 1)) return $"{at}.Relief.TreasuryShare: fora de [0,1]";
            if (t.Racket?.Validate() is { } racket) return $"{at}.Racket.{racket}";
        }
        return null;
    }

    private static bool Within(double value, double min, double max) => value >= min && value <= max; // NaN reprova
}

/// <summary>Um tipo de organização. <see cref="SameProfession"/>: os membros são do mesmo ofício (<see cref="Professions"/> restringe
/// quais; vazio = qualquer um) e cada ofício tem a sua, uma por cidade.</summary>
public sealed record OrganizationType
{
    public string Id { get; init; } = "";

    /// <summary>Como o jogador lê o tipo ("irmandade dos padeiros"). Nulo = o próprio <see cref="Id"/>; o motor não o lê.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }
    public bool SameProfession { get; init; }
    public IReadOnlyList<int> Professions { get; init; } = [];

    /// <summary>Funda quando alguém tem em volta gente bastante (com ele, este tanto) em confiança mútua (0 a 100).</summary>
    public int FoundingMembers { get; init; } = 4;
    public double FoundingTrust { get; init; } = 40;

    /// <summary>#1504: quantas deste tipo cabem ao mesmo tempo numa cidade (com <see cref="SameProfession"/>, por ofício). Cada uma recebe quem a procura; a que acaba deixa lugar para outra.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Places { get; init; }
    [JsonIgnore] public int PerCity => Places == 0 ? 1 : Places;

    /// <summary>#1504: os nomes das cidades em que este tipo existe. Nulo = qualquer uma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Cities { get; init; }

    /// <summary>#1504: a idade mínima do membro (0 = quem já não é criança), e, se declarado, de que lado é a vida dupla de quem entra (<c>vigilant</c> ou <c>outlaw</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int MinAge { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Side { get; init; }

    /// <summary>Abaixo disto a organização se dissolve.</summary>
    public int MinMembers { get; init; } = 3;

    /// <summary>Quem entra depois: ao menos um membro que ele conhece confia nele este tanto, em média entre os que o conhecem; a chance
    /// por mês de querer entrar é esta, na reputação neutra, e cresce com o bom nome da organização.</summary>
    public double AdmissionTrust { get; init; } = 30;
    public double JoinPerMonth { get; init; } = 0.25;

    /// <summary>Quem assume quando o líder sai (<see cref="SuccessionRules"/>).</summary>
    public string Succession { get; init; } = SuccessionRules.Trusted;

    /// <summary>Cota do mês: esta parte do que a carteira tem além de <see cref="DuesReserveDays"/> dias do próprio gasto.</summary>
    public double DuesShare { get; init; }
    public int DuesReserveDays { get; init; } = 30;

    /// <summary>A cota para quando a caixa cobre estes dias do gasto de todos os membros: moeda parada no baú não circula.</summary>
    public int TreasuryTargetDays { get; init; } = 60;

    /// <summary>Benefício: socorro ao membro em aperto. Nulo = não socorre.</summary>
    public OrganizationRelief? Relief { get; init; }

    /// <summary>Benefício (#786): a caixa avaliza o empréstimo sem garantia do membro. Nulo = não avaliza.</summary>
    public OrganizationGuarantee? Guarantee { get; init; }

    /// <summary>Benefício (#786): quem aprende com um mestre membro aprende este tanto mais rápido (0 = igual; 0,5 = 50% a mais).</summary>
    public double Teaching { get; init; }

    /// <summary>Quanto o nome da organização pesa na fila da contratação (0 = nada): soma até isto ao bom nome do membro (−1 a 1).</summary>
    public double HiringWeight { get; init; }

    /// <summary>#1504: é uma família do crime. Nulo = não é.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RacketRules? Racket { get; init; }
}

/// <summary>Socorro: a casa de um membro que não tem com que comprar recebe do tesouro o que falta para a semana, até
/// <see cref="TreasuryShare"/> do que há em caixa por pedido (o resto fica para o próximo).</summary>
public sealed record OrganizationRelief
{
    public double TreasuryShare { get; init; } = 0.5;
}

/// <summary>Aval: quando ninguém empresta ao membro só pela palavra dele, a caixa comum responde pela dívida, e o credor a aceita como
/// aceita uma oficina em garantia. Tudo o que ela avaliza ao mesmo tempo, no pior caso, cabe em <see cref="TreasuryShare"/> do que tem.
/// Quem deixa a organização pagar por ele é expulso.</summary>
public sealed record OrganizationGuarantee
{
    public double TreasuryShare { get; init; } = 0.5;
}

/// <summary>Regras de sucessão que o motor sabe aplicar.</summary>
public static class SuccessionRules
{
    /// <summary>O membro que está há mais tempo.</summary>
    public const string Oldest = "oldest";
    /// <summary>O mais hábil no próprio ofício.</summary>
    public const string Skilled = "skilled";
    /// <summary>Aquele em quem os outros membros mais confiam.</summary>
    public const string Trusted = "trusted";

    public static IReadOnlyList<string> Known { get; } = [Oldest, Skilled, Trusted];
}

/// <summary>Preset medieval: a guilda de ofício. É o único arquivo do motor que conhece o nome de um tipo (teste de arquitetura). As
/// magnitudes são suposição declarada: a guilda socorria o irmão em aperto com a caixa comum feita das cotas.</summary>
public static class MedievalOrganizations
{
    public static IReadOnlyList<OrganizationType> Types { get; } =
    [
        new()
        {
            Id = "guilda", SameProfession = true, DuesShare = 0.02, HiringWeight = 0.5, Relief = new OrganizationRelief(),
            Guarantee = new OrganizationGuarantee(), Teaching = 0.5,
        },
    ];
}
