using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Favors;

/// <summary>#1444: o que alguém respondeu a um pedido.</summary>
public enum OathState : byte
{
    /// <summary>Quem o jogador conduz ainda não respondeu.</summary>
    Asked = 0,
    Promised = 1,
    Refused = 2,
    /// <summary>Disse que não podia, e podia.</summary>
    Excused = 3,
    /// <summary>Disse que já tinha feito, e não fez.</summary>
    Claimed = 4,
    Kept = 5,
    Broken = 6,
    /// <summary>A mentira apareceu.</summary>
    Caught = 7,
    /// <summary>Não precisou mais: já se resolveu, ou quem pediu ou prometeu saiu do mundo.</summary>
    Freed = 8,
}

/// <summary>#1444: um pedido feito a uma pessoa e o que ela respondeu.</summary>
public sealed class FavorOath
{
    public long Npc { get; set; }
    public OathState State { get; set; }
    public long AtTick { get; set; }

    /// <summary>Até quando prometeu.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ByTick { get; set; }

    /// <summary>As moedas que quem pediu dá quando estiver feito.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Reward { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Haggled { get; set; }
}

/// <summary>#1444: uma necessidade real que alguém pôs em palavras. <c>Subject</c> é do que se trata (a casa, a dívida, o morto, de quem se tem medo). O pedido só vive
/// enquanto a necessidade existe (<see cref="FavorNeeds"/>); acabado, fica <c>QuietDays</c> no livro, para não se repetir e para quem participou ver no que deu.</summary>
public sealed class Favor
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public long From { get; set; }
    public long Subject { get; set; }
    public long Amount { get; set; }
    public long AtTick { get; set; }
    public long UntilTick { get; set; }
    public List<FavorOath> Oaths { get; set; } = [];

    /// <summary>Quando acabou; nulo = de pé.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EndTick { get; set; }

    [JsonIgnore] public bool Open => EndTick is null;

    public FavorOath? Of(long npc)
    {
        foreach (var oath in Oaths) if (oath.Npc == npc) return oath;
        return null;
    }
}

/// <summary>Os pedidos do mundo, em ordem de número. Nulo no mundo enquanto ninguém pediu nada.</summary>
public sealed class FavorLedger
{
    public long NextId { get; set; } = 1;
    public List<Favor> Entries { get; set; } = [];
}
