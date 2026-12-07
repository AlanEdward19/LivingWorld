using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Objects;

/// <summary>#322: um lote de comida fresca da despensa: o recurso, as unidades, o desgaste (fração da validade vivida) assentado em <c>AtMs</c> e o custo por unidade
/// (milésimos de moeda: o desperdício vira dinheiro na conta da casa). O desgaste de agora é calculado na leitura (preguiçoso), pelo lugar de guarda da casa.</summary>
public sealed class FoodLot
{
    public long Seq { get; set; }
    public int Resource { get; set; }
    public long Units { get; set; }
    public double Wear { get; set; }
    public long AtMs { get; set; }
    public long UnitCostMilli { get; set; }
}

/// <summary>#322: a comida que estraga de uma casa: o lugar de guarda de agora (<c>room</c>, <c>fridge</c>...), os lotes frescos (o resto do estoque são mantimentos secos, que
/// duram) e a conta da comida desde <c>SinceMs</c>: comprado (unidades e moeda), comido, jogado fora (unidades e valor) e quantas vezes alguém passou mal. <c>Pending*</c>: o
/// que o fogão em uso gastou (o desgaste pior e o custo), para a refeição que sai dele herdar.</summary>
public sealed class HouseFood
{
    public long Household { get; set; }
    public string Storage { get; set; } = LivingWorld.Domain.Objects.SpoilageRules.Room;
    public long SinceMs { get; set; }
    public List<FoodLot> Lots { get; set; } = [];
    public long Bought { get; set; }
    public long BoughtCoins { get; set; }
    public long Eaten { get; set; }
    public long EatenMilli { get; set; }
    public long Wasted { get; set; }
    public long WastedMilli { get; set; }
    public long Sick { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? PendingBy { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double PendingWear { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PendingCostMilli { get; set; }
}

/// <summary>#322: a comida que estraga no mundo, por casa (ordenadas por id). Nulo no mundo sem o bloco <c>Spoilage</c>: fora do snapshot e do hash.</summary>
public sealed class FoodLedger
{
    public long NextSeq { get; set; }
    public List<HouseFood> Houses { get; set; } = [];

    public HouseFood? Of(long household)
    {
        int lo = 0, hi = Houses.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = Houses[mid].Household;
            if (id == household) return Houses[mid];
            if (id < household) lo = mid + 1;
            else hi = mid - 1;
        }

        return null;
    }

    internal HouseFood Add(long household, long nowMs, string storage)
    {
        var house = new HouseFood { Household = household, SinceMs = nowMs, Storage = storage };
        int at = Houses.FindIndex(h => h.Household > household);
        if (at < 0) Houses.Add(house);
        else Houses.Insert(at, house);
        return house;
    }
}
