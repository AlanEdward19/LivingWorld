using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#427: lê o bloco <c>Repair</c> (quem conserta é uma pessoa) com o caminho do campo em cada erro. Ausente = nulo (o conserto chega pelo prazo do dado, o caminho de antes).</summary>
public static class RepairLoader
{
    private const string Root = "Repair";
    private static readonly string[] TextKeys = ["self", "pro", "failed", "called"];

    /// <param name="repairable">As peças que quebram e entram na lista de conserto da casa (os móveis de <c>Wear</c> com quebra e a guarda de <c>Spoilage</c> que quebra).</param>
    /// <param name="known">Os ids do catálogo: peça desconhecida é erro; peça conhecida que não quebra neste cenário fica de fora (nada a consertar).</param>
    public static Result<RepairRules?> Parse(JsonNode? node, NeedCatalog needs, IReadOnlySet<string> repairable, IReadOnlySet<string> known)
    {
        if (node is null) return Result<RepairRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: {{use, items, fail, hours, slackMin?, practicePerHour?, shop?, texts?}}");
        if (o["use"] is not JsonObject useNode) return Fail($"{Root}.use: o uso de consertar (id, name, durationMin, effects, pose)");
        var uses = HomeLifeLoader.ParseUses(new JsonArray(useNode.DeepClone()), Root, needs);
        if (!uses.IsSuccess) return Fail(uses.Error!);
        var use = uses.Value![0];
        if (use.Action is not null || use.Consumes is not null || use.Produces is not null || use.Toggle is not null) return Fail($"{Root}.use: o conserto é só o tempo na peça (sem action, consumes, produces nem toggle)");
        use = use with { Hidden = true }; // fora da roda do objeto e da escolha de quem cuida de si: começa pelo conserto
        if (o["items"] is not JsonArray list || list.Count == 0) return Fail($"{Root}.items: lista das peças que uma pessoa conserta");
        var items = new List<RepairItem>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"{Root}.items[{i}]";
            if (list[i] is not JsonObject it || !Text(it["object"], out var obj) || !known.Contains(obj)) return Fail($"{at}.object: id de peça do catálogo");
            if (items.Any(x => x.Object == obj)) return Fail($"{at}.object: '{obj}' repetido");
            if (!Number(it["skill"], out var skill) || skill < 0 || skill != Math.Floor(skill)) return Fail($"{at}.skill: id da habilidade do cenário");
            if (!Number(it["minSkill"], out var min) || min is < 0 or > 100) return Fail($"{at}.minSkill: de 0 a 100");
            if (!Number(it["part"], out var part) || part < 0 || part != Math.Floor(part)) return Fail($"{at}.part: moedas inteiras da peça (0 ou mais)");
            if (!Number(it["workMin"], out var work) || work is < 1 or > 1440) return Fail($"{at}.workMin: minutos de trabalho na peça, de 1 a 1440");
            string? name = null;
            if (it["name"] is { } nn)
            {
                if (!Text(nn, out var nameText) || nameText.Length is 0 or > 48) return Fail($"{at}.name: o texto dos avisos, de 1 a 48");
                name = nameText;
            }

            int? resource = null; // #428: a peça desta troca é outro recurso (a lâmpada, no mercado)
            if (it["resource"] is { } rn)
            {
                if (!Number(rn, out var r) || r < 1 || r != Math.Floor(r)) return Fail($"{at}.resource: id do recurso da peça de reposição");
                resource = (int)r;
            }

            double? failChance = null; // #428: a troca que não depende de saber
            if (it["fail"] is { } fnode)
            {
                if (!Number(fnode, out var fc) || fc is < 0 or > 1) return Fail($"{at}.fail: chance fixa de 0 a 1 de não dar certo");
                failChance = fc;
            }

            string? pose = null;
            if (it["pose"] is { } pnode && (!Text(pnode, out var poseText) || poseText.Length is 0 or > 24 || (pose = poseText) is null)) return Fail($"{at}.pose: a pose do uso nesta peça");
            if (repairable.Contains(obj)) items.Add(new RepairItem(obj, (int)skill, min, (long)part, (int)work, name, resource, failChance, pose)); // a peça que não quebra neste cenário (sem Wear.breakPerHour nem Spoilage.breakPerDay) não tem o que consertar
        }

        if (o["fail"] is not JsonObject f || !Number(f["atMin"], out var atMin) || atMin is < 0 or > 1 || !Number(f["atMax"], out var atMax) || atMax is < 0 or > 1)
            return Fail($"{Root}.fail: {{atMin, atMax}}, chances de 0 a 1 (no mínimo da peça e com 100 de habilidade)");
        if (o["hours"] is not JsonArray h || h.Count != 2 || !Number(h[0], out var from) || !Number(h[1], out var to) || from is < 0 or > 24 || to is < 0 or > 24 || from >= to)
            return Fail($"{Root}.hours: [de, até), horas do dia em que o morador começa um conserto");
        double slack = 30, practice = 0;
        if (o["slackMin"] is { } sn && (!Number(sn, out slack) || slack is < 0 or > 600)) return Fail($"{Root}.slackMin: minutos de 0 a 600");
        if (o["practicePerHour"] is { } pn && (!Number(pn, out practice) || practice is < 0 or > 100)) return Fail($"{Root}.practicePerHour: pontos de 0 a 100");
        RepairShop? shop = null;
        if (o["shop"] is { } shopNode) // #430: a ida à loja da peça antes do conserto
        {
            if (shopNode is not JsonObject so || !Number(so["resource"], out var res) || res < 1 || res != Math.Floor(res) || !Number(so["walkMin"], out var walk) || walk is < 1 or > 240
                || !Number(so["stayMin"], out var stay) || stay is < 1 or > 240)
                return Fail($"{Root}.shop: {{resource, walkMin, stayMin}} (o recurso da peça de reposição no estoque da loja; os minutos da ida e do balcão, de 1 a 240)");
            shop = new RepairShop((int)res, (int)walk, (int)stay);
        }

        if (shop is null && items.Any(x => x.Resource is not null)) return Fail($"{Root}.shop: a peça com resource própria é buscada na loja (os minutos da ida e do balcão vêm de shop)");
        Dictionary<string, string>? texts = null;
        if (o["texts"] is { } tnode)
        {
            if (tnode is not JsonObject to2) return Fail($"{Root}.texts: {{{string.Join(", ", TextKeys)}}}");
            texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, v) in to2.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 200) return Fail($"{Root}.texts.{key}: chave {string.Join("|", TextKeys)} com texto de 1 a 200");
                else texts[key] = text;
        }

        return Result<RepairRules?>.Ok(new RepairRules(use, items, new RepairFail(atMin, atMax), (int)from, (int)to, (int)slack, practice, texts, shop));
    }

    private static Result<RepairRules?> Fail(string error) => Result<RepairRules?>.Fail(error);

    private static bool Text(JsonNode? node, out string value)
    {
        value = "";
        if (node is JsonValue v && v.TryGetValue(out string? s) && s is not null) { value = s; return true; }
        return false;
    }

    private static bool Number(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue(out double d)) value = d;
        else if (v.TryGetValue(out int n)) value = n;
        else if (v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) value = parsed;
        else return false;
        return double.IsFinite(value);
    }
}
