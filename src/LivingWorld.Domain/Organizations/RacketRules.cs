namespace LivingWorld.Domain.Organizations;

/// <summary>#1504: o que faz de um tipo de organização uma família do crime (<c>Organizations.Types[].Racket</c>). Cobra proteção das lojas da sua área, castiga quem recusa, paga os seus e compra a vista
/// grossa da guarda. A moeda só muda de mão. Nulo = organização comum.</summary>
public sealed record RacketRules
{
    /// <summary>A parte do que entrou no caixa no mês, e nunca mais do que sobra acima do giro e da folha da loja; quem tem menos que <see cref="MinTill"/> de sobra não é cobrado.</summary>
    public double ProtectionShare { get; init; } = 0.12;
    public long MinTill { get; init; } = 50;

    /// <summary>Os tipos de lugar de trabalho que não se cobra (<c>Workplaces[].LocationTypeId</c>): a prefeitura, o presídio, o hospital.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? Spares { get; init; }

    /// <summary>A chance de o dono mais corajoso recusar; a de quem tem medo cai até zero. Recusou: esta parte do estoque é quebrada e a cobrança do mês se perde.</summary>
    public double RefuseChance { get; init; } = 0.35;
    public double SmashShare { get; init; } = 0.3;

    /// <summary>A parte da caixa da família repartida por mês entre os membros (o chefe leva <see cref="LeaderParts"/> partes).</summary>
    public double WageShare { get; init; } = 0.5;
    public int LeaderParts { get; init; } = 3;

    /// <summary>A parte da caixa que vai por mês aos guardas que aceitam, e quanto, com todos comprados, isso corta da chance de uma queixa de proteção andar.</summary>
    public double BribeShare { get; init; } = 0.15;
    public double HushPower { get; init; } = 0.8;

    /// <summary>Um guarda aceita quando a retidão dele (média de Conscientiousness e Altruism, 0 a 100) fica abaixo disto.</summary>
    public double BribeBelow { get; init; } = 50;

    /// <summary>Procura a família quem está sem emprego e com menos moeda que tantos dias do próprio gasto, ou já vive fora da lei. Nunca antes de <see cref="MinAge"/>.</summary>
    public int RecruitWalletDays { get; init; } = 20;
    public int MinAge { get; init; } = 18;

    /// <summary>Empréstimo a juro alto; nulo = não empresta.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public SharkLoanRules? Loans { get; init; }

    public string? Validate()
    {
        if (Loans?.Validate() is { } loans) return $"Loans.{loans}";
        foreach (var (name, value) in new[] { (nameof(ProtectionShare), ProtectionShare), (nameof(RefuseChance), RefuseChance), (nameof(SmashShare), SmashShare), (nameof(HushPower), HushPower) })
            if (!(value >= 0 && value <= 1)) return $"{name}: fora de [0,1]";
        if (!(WageShare >= 0 && BribeShare >= 0 && WageShare + BribeShare <= 1)) return "WageShare/BribeShare: somam mais que 1 ou são negativos";
        if (!(BribeBelow >= 0 && BribeBelow <= 100)) return "BribeBelow: fora de [0,100]";
        if (MinAge < 18) return "MinAge: menor que 18";
        return MinTill < 0 || RecruitWalletDays < 0 || LeaderParts < 1 ? "MinTill/RecruitWalletDays/LeaderParts: valor inválido" : null;
    }
}

/// <summary>#1504: uma organização que já existe quando o mundo abre (<c>Organizations.Founded[]</c>). Os nomes são de <c>AuthoredHouseholds</c>, todos da mesma cidade; o primeiro é o chefe.</summary>
public sealed record FoundedOrganization
{
    public string Type { get; init; } = "";
    public IReadOnlyList<string> Members { get; init; } = [];
    public long Treasury { get; init; }

    /// <summary>Os negócios dela: o tipo de cada lugar de trabalho (<c>Workplaces[].LocationTypeId</c>), da mesma cidade e sem dono. O chefe é o dono: paga salário, tira o lucro na medida de <c>SurplusDrawShare</c> do cenário (zero = o lucro fica na loja), e quem herda é a família dele.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? Businesses { get; init; }
}
