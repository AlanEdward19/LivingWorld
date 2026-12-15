using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#424: o que a peça gasta (<c>worn</c>) ou quebrada (<c>broken</c>) faz com quem a usa, em dado. <c>Rate</c>: multiplica o que o uso sobe nas necessidades (o sofá rasgado distrai menos;
/// a cama gasta descansa menos: o fator da noite, <c>BedQuality</c>); <c>Slow</c>: multiplica o tempo do uso (o fogão gasto cozinha mais devagar; o banho frio é rápido); <c>Block</c>: o uso é recusado
/// (o fogão quebrado não cozinha); <c>Moment</c>: o momento do humor (gatilho <c>wear</c>) ao fim do uso (o banho frio); <c>LeakPerHour</c>: horas medidas por hora na conta que mede os usos da peça
/// (a torneira que pinga, a descarga que vaza: a conta de água). 1/1/falso/nulo/0 = nada muda.</summary>
public sealed record WearEffect(double Rate = 1, double Slow = 1, bool Block = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Moment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double LeakPerHour = 0)
{
    public static readonly WearEffect None = new();
}

/// <summary>#424: o desgaste de um objeto da casa pelo uso (<c>Wear.items</c>). <c>Name</c>: a parte que gasta (o texto do aviso: "a resistência do chuveiro"). <c>Uses</c>: os usos que gastam a peça;
/// <c>Sleep</c>: a noite na cama também gasta (horas de quem dorme nela). O desgaste é a fração da vida já usada (<c>LifeHours</c> de uso); a partir de <c>WornAt</c> a peça está gasta e vale <c>Worn</c>;
/// a chance de quebrar por hora de uso sobe com o quadrado do desgaste (<c>BreakPerHour</c> no fim da vida, e passa dela); quebrada vale <c>Broken</c> até o conserto, que chega <c>RepairHours</c> depois,
/// custa <c>RepairCost</c> (pago pela casa a quem conserta, o mesmo caminho da geladeira, #298) e deixa o desgaste em <c>RepairTo</c> (a resistência nova é nova; o fogão consertado segue velho).
/// <c>StartAge</c>: a peça de partida da casa já veio usada, de 0 até essa fração da vida (um sorteio fixo por peça); a comprada chega nova.
/// #428 (AD-359): <c>Run</c> soma também o tempo ligado, de hora em hora: <c>lit</c>, as horas com a luz da peça acesa (a lâmpada queima); <c>on</c>, as horas em que a peça de guarda
/// (<c>Spoilage.storage</c>) está gelando (a geladeira e o freezer). <c>Texts</c>: os avisos desta peça no lugar dos do bloco (<c>broke</c>, <c>blocked</c>: "a lâmpada queimou").</summary>
public sealed record WearItem(string Object, string Name, IReadOnlyList<string> Uses, double LifeHours, double WornAt, double BreakPerHour, double StartAge,
    WearEffect Worn, WearEffect Broken, double RepairHours = 0, long RepairCost = 0, double RepairTo = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Sleep = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Run = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null)
{
    /// <summary>#428: soma as horas com a luz da peça acesa.</summary>
    public const string Lit = "lit";

    /// <summary>#428: soma as horas em que a peça de guarda está ligada e gelando.</summary>
    public const string On = "on";
}

/// <summary>#424 (AD-331): o bloco <c>Wear</c> do catálogo: os objetos que gastam pelo uso e os textos dos avisos (<c>broke</c>, <c>fixed</c>, <c>blocked</c>: <c>{who}</c>, <c>{item}</c>, <c>{coins}</c>).</summary>
public sealed record WearRules(IReadOnlyList<WearItem> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null)
{
    /// <summary>#428: o texto do aviso <paramref name="key"/> da peça (o dela, senão o do bloco), ou nulo.</summary>
    public string? Text(WearItem item, string key) => item.Texts?.GetValueOrDefault(key) ?? Texts?.GetValueOrDefault(key);

    /// <summary>O desgaste do objeto <paramref name="obj"/>, ou nulo se ele não gasta.</summary>
    public WearItem? Item(string obj)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Object == obj) return Items[i];
        return null;
    }
}
