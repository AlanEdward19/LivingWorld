using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Players;

/// <summary>#1369: quem desconfia (<see cref="Percent"/> de 0 a 99) ou sabe (100) quem é o mascarado, e o dia em que isso cresceu por último.</summary>
public sealed record SecretKnower(long Npc, int Percent, long Day)
{
    /// <summary>Não guarda o segredo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Tells { get; init; }

    /// <summary>#1566: de quem soube, quando alguém lhe contou ou vendeu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? From { get; init; }
}

/// <summary>#1369: uma vida dupla: de quem é, como chamam o mascarado e de que lado ele diz estar.</summary>
public sealed record HiddenLife(long Npc, string Name, string Side)
{
    /// <summary>Protege os outros, ou vive fora da lei.</summary>
    public const string Vigilant = "vigilant", Outlaw = "outlaw";

    /// <summary>Está com a máscara agora (a da roupa; a da forma de poder é a própria forma).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Masked { get; init; }

    /// <summary>#1426: prometeu não matar: para antes, e segura o golpe que mataria.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Spares { get; init; }

    /// <summary>O que já fez de bom e de mau à vista de alguém, mascarado: a fama do nome, não a da pessoa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Good { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Bad { get; init; }

    /// <summary>Quem sabe ou desconfia, em ordem de id; nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<SecretKnower>? Knowers { get; init; }

    /// <summary>#1566: as cidades cujo jornal já disse quem é; nulo = nenhuma. Ali todos sabem; noutra, só quem leu ou ouviu a notícia .</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<Guid>? Public { get; init; }

    /// <summary>Quando se confere de novo quem olha; nulo = nada à mostra.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? LookMs { get; init; }
}
