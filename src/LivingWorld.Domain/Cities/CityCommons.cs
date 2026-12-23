namespace LivingWorld.Domain.Cities;

/// <summary>#168: o que a cidade tem em comum além do cofre: as encomendas de ferro que as casas fizeram e o minério que resta no brejo.
/// Nulo na cidade enquanto nenhuma regra de circulação o usa (snapshot e hash de antes ficam iguais).</summary>
public sealed class CityCommons
{
    /// <summary>Peças de ferro (faca, panela, ferramenta de quintal) que as casas podem pagar e ainda esperam da oficina.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long WareOrders { get; set; }

    /// <summary>Minério que resta no brejo; nulo = nunca cavado (vale o depósito da regra).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? OreLeft { get; set; }

    /// <summary>Até quando o que recresce já foi contado.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long OreTick { get; set; }
}
