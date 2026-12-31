namespace LivingWorld.Domain.Economy;

/// <summary>#168: para onde vai a moeda. Quatro peças, cada uma nula = como antes: o ferro das casas, a origem do ferro bruto, a fazenda
/// comum que fecha a conta e o que a cidade faz com o cofre. Nada aqui cria moeda nem estoque sem registro.</summary>
public sealed record CirculationRules
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HomeWaresRules? HomeWares { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OreRules? Ore { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CommonFarmRules? CommonFarm { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CityPurseRules? CityPurse { get; init; }

    public static readonly CirculationRules Default = new()
    {
        HomeWares = new HomeWaresRules(),
        Ore = new OreRules(),
        CommonFarm = new CommonFarmRules(),
        CityPurse = new CityPurseRules(),
    };

    /// <summary>Nulo se tudo cabe no domínio; senão o campo errado (o carregador de cenário devolve isto no erro).</summary>
    public string? Invalid()
    {
        if (HomeWares is { } w && !(w.KitPerHome >= 0 && w.KitPerAdult >= 0 && w.WearPerYear is >= 0 and <= 1 && w.KeepDays >= 0 && w.BareSpoilage >= 0))
            return "HomeWares";
        if (Ore is { } o && !(o.OrePerIron > 0 && o.DigPerWorkerDay > 0 && o.Deposit >= 0 && o.RegrowthPerYear >= 0 && o.SearchRadius >= 0
            && o.DigShareMin is > 0 and <= 1)) return "Ore";
        if (CommonFarm is { } f && !(f.PriceRecovery is >= 0 and <= 5 && f.KindShareMax is >= 0 and <= 1 && f.EmergencyMonths >= 0 && f.KindPantryPerMember >= 0)) return "CommonFarm";
        if (CityPurse is { } c && !(c.ReserveDaysPerResident >= 0 && c.ShareOutPerMonth is >= 0 and <= 1 && c.GranaryHoursPerThousand >= 0
            && c.GranaryLossCut is >= 0 and <= 1 && c.GranaryYears > 0 && c.PaybackYears > 0
            && c.GranaryRenewAt is >= 0 and <= 1 && c.GranaryEscrowCosts >= 1 && c.GranaryOfferRaises >= 0)) return "CityPurse";
        return null;
    }
}

/// <summary>Faca, panela e ferramenta de quintal da casa, em unidades de ferro (kg). A casa compra da oficina que faz ferramenta quando
/// tem moeda acima da reserva; sem elas perde mais comida no preparo e na guarda. Ordens de grandeza estimadas, sem fonte firme.</summary>
public sealed record HomeWaresRules
{
    /// <summary>A panela e o fogo da casa.</summary>
    public double KitPerHome { get; init; } = 3;
    /// <summary>A faca e a ferramenta de quintal de cada adulto.</summary>
    public double KitPerAdult { get; init; } = 1;
    /// <summary>Fração do jogo que se gasta por ano (afiar, furar, perder).</summary>
    public double WearPerYear { get; init; } = 0.12;
    /// <summary>Dias de jornal por morador que a casa guarda antes de comprar.</summary>
    public int KeepDays { get; init; } = 20;
    /// <summary>Quanto a mais a despensa perde sem peça nenhuma (1 = o dobro da perda), na proporção do que falta do jogo.</summary>
    public double BareSpoilage { get; init; } = 1.0;
}

/// <summary>O ferro vem do brejo da terra da cidade (minério de pântano): quem trabalha na oficina cava, traz e funde no mesmo dia. O
/// depósito é finito e recresce devagar.</summary>
public sealed record OreRules
{
    /// <summary>Minério por unidade de ferro (forno de lupa: 4 a 6 kg de minério por kg de ferro).</summary>
    public double OrePerIron { get; init; } = 5;
    /// <summary>Minério que uma pessoa cava num dia, com o brejo à porta (a ida come a jornada).</summary>
    public double DigPerWorkerDay { get; init; } = 40;
    public long Deposit { get; init; } = 200_000;
    public long RegrowthPerYear { get; init; } = 1_000;
    /// <summary>Raio, em células, em que se procura o brejo (a água mais perto da oficina).</summary>
    public int SearchRadius { get; init; } = 60;
    /// <summary>O menos da jornada que sobra para cavar, por longe que fique o brejo (a turma acampa lá).</summary>
    public double DigShareMin { get; init; } = 0.1;
}

/// <summary>A fazenda comum (sem dono) vende ao preço que paga a folha e, com o caixa curto, paga parte do salário em grão. A cidade só a
/// socorre quando não fecha <see cref="EmergencyMonths"/> meses de folha.</summary>
public sealed record CommonFarmRules
{
    /// <summary>Quanto o preço de custo sobe (ou desce) com o caixa vazio (ou cheio) em relação à reserva de giro: 1 = até o dobro.</summary>
    public double PriceRecovery { get; init; } = 1.0;
    /// <summary>O preço também paga o salário acima da tabela (#170). Falso: o preço cobre a folha da tabela, e a fazenda só paga mais com o
    /// caixa na reserva. Verdadeiro fecha um laço: o salário segue o preço, esvazia o caixa, e o caixa vazio sobe o preço outra vez.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PriceRecoversRaises { get; init; }
    /// <summary>Parte do salário que vai em grão com o caixa vazio (some com o caixa na reserva).</summary>
    public double KindShareMax { get; init; } = 0.5;
    /// <summary>Grão por morador (unidades, ~1 por dia) até onde a despensa recebe salário em espécie.</summary>
    public long KindPantryPerMember { get; init; } = 45;
    public double EmergencyMonths { get; init; } = 1;
}

/// <summary>O cofre da cidade: guarda a reserva de socorro; acima dela, gasta em obra que se paga (o celeiro que perde menos grão), não
/// cobra imposto e reparte o que sobra entre as casas, por morador (o rendimento do comum volta a quem é dele).</summary>
public sealed record CityPurseRules
{
    /// <summary>Dias de jornal por morador que o cofre guarda para a fome.</summary>
    public int ReserveDaysPerResident { get; init; } = 60;
    /// <summary>Fração do que passa da reserva repartida por mês.</summary>
    public double ShareOutPerMonth { get; init; } = 0.10;
    /// <summary>Horas de obra para reformar o celeiro, por mil unidades de grão guardadas.</summary>
    public double GranaryHoursPerThousand { get; init; } = 40;
    /// <summary>Parte da perda do celeiro que a reforma nova evita.</summary>
    public double GranaryLossCut { get; init; } = 0.5;
    /// <summary>Anos até a reforma se gastar toda.</summary>
    public int GranaryYears { get; init; } = 20;
    /// <summary>Anos de grão salvo que têm de pagar a obra.</summary>
    public int PaybackYears { get; init; } = 5;
    /// <summary>A reforma se decide quando o que a última trouxe já caiu a esta parte.</summary>
    public double GranaryRenewAt { get; init; } = 0.5;
    /// <summary>Quantas vezes o custo ao jornal de hoje a cidade separa para a obra: sem braço a oferta sobe; o que sobra volta ao cofre.</summary>
    public double GranaryEscrowCosts { get; init; } = 2;
    /// <summary>Quantas altas da oferta a cidade cobre de uma vez quando completa a obra em curso.</summary>
    public int GranaryOfferRaises { get; init; } = 4;
}

/// <summary>#168: a moeda do começo do mundo, repartida entre casas, oficinas e cidade em vez de sair do nada no caixa de duas oficinas.
/// A soma é a mesma que o cenário já declarava (caixas e bolsos): só muda de mão. Nulo: o caixa declarado fica onde estava.</summary>
public sealed record InitialCoinRules
{
    /// <summary>Meses de folha com que cada oficina começa.</summary>
    public double WorkshopPayrollMonths { get; init; } = 12;
    /// <summary>Parte do que sobra das oficinas que fica com a cidade; o resto é das casas.</summary>
    public double CityShare { get; init; } = 0.15;
    /// <summary>Desvio da poupança entre as casas (o desvio-padrão do logaritmo): 0 = iguais.</summary>
    public double HomeSpread { get; init; } = 0.8;
}
