using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#427: quem sabe consertar uma peça quebrada da casa (<c>Repair.items</c>): a habilidade (<c>Skill</c>, id do cenário) e o mínimo dela (<c>MinSkill</c>) para tentar, o preço da peça
/// (<c>Part</c>, a parte do conserto que vai à loja que a vende; o resto é a mão de obra) e o tempo de trabalho na peça (<c>WorkMin</c>). Vale para os móveis gastos (<c>Wear</c>) e para a geladeira e o
/// freezer (<c>Spoilage.storage</c>): a mesma lista de conserto da casa. <c>Name</c>: o texto dos avisos ("a geladeira"); sem ele, o da parte que gasta (<c>Wear</c>) ou o do objeto.
/// #428 (AD-359): <c>Resource</c>, a peça desta troca é outro recurso, em outra loja (a lâmpada no mercado), no lugar do de <c>Repair.shop</c>; <c>Fail</c>, a chance fixa de não dar certo
/// (trocar a lâmpada não falha) no lugar da curva da habilidade; <c>Pose</c>, a pose do uso nesta peça (em pé no abajur, não ajoelhado).</summary>
public sealed record RepairItem(string Object, int Skill, double MinSkill, long Part, int WorkMin, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Resource = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Fail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pose = null);

/// <summary>#427: a chance de o conserto não dar certo pela habilidade: <c>AtMin</c> com a habilidade no mínimo da peça, caindo em linha até <c>AtMax</c> com 100.</summary>
public sealed record RepairFail(double AtMin, double AtMax);

/// <summary>#430 (AD-351): onde o morador busca a peça (<c>Repair.shop</c>): a peça de reposição é uma unidade do recurso <c>Resource</c> no estoque da loja que o tem (o preço é o
/// <c>part</c> da peça), a ida a pé leva <c>WalkMin</c> (sem as portas, a conta da rota) e o balcão <c>StayMin</c>. Sem o bloco, a compra é na hora (o caminho de antes).</summary>
public sealed record RepairShop(int Resource, int WalkMin, int StayMin);

/// <summary>#427 (AD-332): o bloco <c>Repair</c> do catálogo: quem conserta é uma pessoa. O morador com a habilidade compra só a peça e conserta (no horário <c>Hours</c> [de, até), com folga <c>SlackMin</c>
/// antes do próximo compromisso); sem ele, o ofício que atende chamados (<c>CareerDef.Calls</c>) vai à casa no horário dele e recebe a mão de obra. <c>Use</c>: o uso de consertar (pose, efeito no
/// corpo; o lugar é o do primeiro uso da peça), oculto do menu. <c>PracticePerHour</c>: o que a hora de conserto treina da habilidade. Textos: <c>self</c>, <c>pro</c>, <c>failed</c>, <c>called</c>
/// (<c>{who}</c>, <c>{item}</c>, <c>{coins}</c>, <c>{part}</c>, <c>{labor}</c>). #430: <c>Shop</c>, a ida à loja da peça antes do conserto.</summary>
public sealed record RepairRules(ObjectUseDef Use, IReadOnlyList<RepairItem> Items, RepairFail Fail, int FromHour, int ToHour, int SlackMin = 30, double PracticePerHour = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RepairShop? Shop = null)
{
    /// <summary>Quem sabe consertar o objeto <paramref name="obj"/>, ou nulo (a peça só tem o conserto pelo prazo, o caminho de antes).</summary>
    /// <summary>#428: o recurso da peça de reposição de <paramref name="item"/> na loja: o dela, senão o de <c>Shop</c>.</summary>
    public int? PartResource(RepairItem item) => item.Resource ?? Shop?.Resource;

    public RepairItem? Item(string obj)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Object == obj) return Items[i];
        return null;
    }

    /// <summary>A chance de falhar de quem tem <paramref name="skill"/> pontos na peça <paramref name="item"/>.</summary>
    public double FailChance(RepairItem item, double skill)
    {
        if (item.Fail is { } fixedChance) return fixedChance; // #428: a troca que não depende de saber (a lâmpada)
        double span = Math.Max(1, 100 - item.MinSkill);
        double t = Math.Clamp((skill - item.MinSkill) / span, 0, 1);
        return Fail.AtMin + (Fail.AtMax - Fail.AtMin) * t;
    }
}
