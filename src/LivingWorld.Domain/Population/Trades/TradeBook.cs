using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population.Trades;

/// <summary>Os trabalhos sem ofício nem lugar próprio de que um ofício pode nascer (#96).</summary>
public static class TradeActivity
{
    /// <summary>O jornal na obra: rua, casa, oficina, prédio da cidade.</summary>
    public const string SiteWork = "SiteWork";

    /// <summary>Tirar peixe da água com a peça que a casa fez.</summary>
    public const string Fishing = "Fishing";
}

/// <summary>A prática de uma pessoa que ainda não é (ou já é) um ofício: a chave diz qual (<see cref="EmergentTrade.PlaceKey"/>,
/// <see cref="EmergentTrade.ActivityKey"/>), os meses quanto, as horas as do mês em curso.</summary>
public sealed class TradePractice
{
    public long Npc { get; set; }
    public string Key { get; set; } = "";
    public int Months { get; set; }
    public int Hours { get; set; }
}

/// <summary>Um ofício que nasceu neste mundo. Só ids e números: o nome é apresentação (rótulo volátil).</summary>
public sealed class EmergentTrade
{
    public int ProfessionId { get; set; }
    public int SkillId { get; set; }
    public string Key { get; set; } = "";

    /// <summary>O lugar onde se trabalha; nulo = trabalho sem lugar próprio (<see cref="Activity"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? LocationTypeId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Activity { get; set; }

    /// <summary>O ofício do lugar de que este saiu; nulo sem lugar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? FromProfessionId { get; set; }

    /// <summary>As habilidades que ele junta, em ordem de id (vazio no trabalho sem lugar).</summary>
    public List<int> Skills { get; set; } = [];

    /// <summary>Quem o exercia primeiro (o mais hábil na prática), onde e quando.</summary>
    public long Founder { get; set; }
    public CityId City { get; set; }
    public int Culture { get; set; }
    public long FoundedTick { get; set; }

    /// <summary>Meses seguidos sem ninguém vivo que o exerça.</summary>
    public int IdleMonths { get; set; }

    /// <summary>Esquecido: ninguém o escolhe nem o exerce até a prática voltar.</summary>
    public bool Forgotten { get; set; }

    public static string PlaceKey(int locationType, IEnumerable<int> skills) => $"place:{locationType}|skills:{string.Join('+', skills)}";
    public static string ActivityKey(string activity) => $"activity:{activity}";
}

/// <summary>O livro dos ofícios que nascem (#96): quem pratica o quê e o que já virou ofício. Nulo no mundo sem o bloco.</summary>
public sealed class TradeBook
{
    /// <summary>Por pessoa e chave, nessa ordem.</summary>
    public List<TradePractice> Practices { get; set; } = [];

    /// <summary>Na ordem em que nasceram.</summary>
    public List<EmergentTrade> Trades { get; set; } = [];

    public EmergentTrade? Find(int professionId) => Trades.Find(t => t.ProfessionId == professionId);
    public EmergentTrade? FindKey(string key) => Trades.Find(t => t.Key == key);

    /// <summary>A prática da pessoa nesta chave, criada na primeira vez.</summary>
    public TradePractice Practice(long npc, string key)
    {
        int low = 0, high = Practices.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            var at = Practices[middle];
            int order = at.Npc != npc ? at.Npc.CompareTo(npc) : string.CompareOrdinal(at.Key, key);
            if (order == 0) return at;
            if (order < 0) low = middle + 1; else high = middle;
        }
        var practice = new TradePractice { Npc = npc, Key = key };
        Practices.Insert(low, practice);
        return practice;
    }
}
