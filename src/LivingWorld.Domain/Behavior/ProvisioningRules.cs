namespace LivingWorld.Domain.Behavior;

/// <summary>Como a casa se abastece no mercado (AD-148), dado de cenário com padrão. Snapshot ou cenário sem o bloco herda
/// <see cref="Default"/>; <see cref="Legacy"/> volta ao jeito de antes (cada pessoa vai sozinha, a qualquer hora, mesmo sem
/// dinheiro, e a banca sem a meta inteira não vende nada).</summary>
public sealed record ProvisioningRules
{
    /// <summary>A compra completa a meta de dias da casa, não soma a meta inteira por cima do que já há. Antes (fora dos freios
    /// do AD-145) cada ida trazia a água da meta de novo e as casas juntavam milhares de água, pagas com o dinheiro da comida.</summary>
    public bool TopUp { get; init; } = true;

    /// <summary>A banca com menos que a compra inteira vende o que tem; antes a transação falhava inteira e a pessoa voltava
    /// de mãos vazias.</summary>
    public bool BuyWhatIsThere { get; init; } = true;

    /// <summary>Só vai comprar comida quem pode pagar uma unidade dela (backlog 08, item 46); sem moeda a fome não leva ao
    /// mercado (a água sem moeda sai do poço, que continua valendo).</summary>
    public bool OnlyIfCanPay { get; init; } = true;

    /// <summary>Uma pessoa da casa faz a compra: com alguém da casa a caminho do mercado ou nele, os outros não vão (salvo a
    /// própria fome ou sede crítica).</summary>
    public bool OneShopperPerHousehold { get; init; } = true;

    /// <summary>No horário de trabalho a despensa só tira do turno quem a vê abaixo de tantos dias por morador (não dura até o
    /// fim do turno); acima disso a compra fica para depois do trabalho. Negativo = sem essa espera (como antes).</summary>
    public double RestockDuringWorkBelowDays { get; init; } = 0.5;

    /// <summary>Quem achou a banca de comida vazia não volta de hora em hora: a casa espera tantas horas, o dobro a cada ida
    /// vazia seguida, até <see cref="FoodStallMaxRetryHours"/> (a venda é reposta uma vez por dia). 0 = volta quando quiser.</summary>
    public int FoodStallRetryHours { get; init; } = 6;

    public int FoodStallMaxRetryHours { get; init; } = 48;

    /// <summary>AD-191 (2ª rodada): a casa com a comida abaixo da meta vai à banca mais perto que tem comida, não à mais perto que
    /// vende comida ou água. Na metrópole a fazenda mais perto ficava sem comida (o poço ainda vendia água), a casa ia lá, achava a
    /// banca vazia, esperava a volta e as crianças morriam com as outras bancas cheias (seed 2, ano 12). Falso = o de antes.</summary>
    public bool FoodFromAnyStall { get; init; } = true;

    /// <summary>AD-184 (metrópole seed 2, ano 10): a casa sem comida com uma criança com fome urgente em casa manda um crescido que pode
    /// pagar comprar, por cima do trabalho, do ócio ou da conversa (quem come no trabalho não sentia a fome e a meta de compra perdia
    /// para o ofício; as crianças morriam em casa com a carteira do avô cheia). Falso = o de antes.</summary>
    public bool ChildHungerSendsShopper { get; init; } = true;

    /// <summary>#1215: o mesmo para qualquer morador com fome urgente que não consegue comprar (o idoso sem moeda, quem está de cama, quem não aprendeu a comprar), onde quer
    /// que ele esteja: quem gosta muito do trabalho punha o turno acima da despensa e deixava o avô com fome por anos, com a carteira cheia.
    /// Falso = só a criança; nulo = sim (e fora do snapshot).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? DependentHungerSendsShopper { get; init; }

    public static ProvisioningRules Default { get; } = new();

    public static ProvisioningRules Legacy { get; } = new()
    {
        TopUp = false,
        BuyWhatIsThere = false,
        OnlyIfCanPay = false,
        OneShopperPerHousehold = false,
        RestockDuringWorkBelowDays = -1,
        FoodStallRetryHours = 0,
        DependentHungerSendsShopper = false,
    };
}
