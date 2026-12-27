using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#316: lê o bloco <c>Clothes</c> (tipos de roupa, motivos da troca, lavagem, compra e efeitos) com o caminho do campo em cada erro. Ausente = nulo (o mundo sem roupa como estado, byte a byte como antes).</summary>
public static class ClothesLoader
{
    private const string Root = "Clothes";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };
    private static readonly string[] TextKeys = ["bought", "boughtFor", "wornOut", "outgrown", "issued", "washed", "hurried", "ordered", "orderedFor", "delivered", "goShop", "noBuy"];

    public static Result<ClothesRules?> Parse(JsonNode? node, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<ClothesRules?>.Ok(null);
        if (node is not JsonObject) return Fail($"{Root}: precisa ser um objeto {{kinds, dressUse, moments, laundry, effects, shop?, fallback?, texts?}}");
        ClothesRules? r;
        try { r = node.Deserialize<ClothesRules>(Options); }
        catch (JsonException e) { return Fail($"{Root}: {e.Message}"); }
        if (r is null || r.Kinds is not { Count: > 0 }) return Fail($"{Root}.kinds: lista de tipos de roupa obrigatória");
        for (int i = 0; i < r.Kinds.Count; i++)
        {
            var k = r.Kinds[i];
            string at = $"{Root}.kinds[{i}]";
            if (string.IsNullOrWhiteSpace(k.Id) || k.Id.Length > 24 || string.IsNullOrWhiteSpace(k.Name) || k.Name.Length > 32) return Fail($"{at}: {{id (até 24), name (até 32)}}");
            if (r.Kinds.Count(x => x.Id == k.Id) > 1) return Fail($"{at}.id: '{k.Id}' repetido");
            if (!double.IsFinite(k.CleanHours) || k.CleanHours is <= 0 or > 720) return Fail($"{at}.cleanHours: horas de 0 a 720");
            if (k.Keep is < 0 or > 20) return Fail($"{at}.keep: de 0 a 20 peças");
            if (k.Color is not null && !Regex.IsMatch(k.Color, "^[0-9a-fA-F]{6}$")) return Fail($"{at}.color: 6 dígitos hexadecimais");
            if (!double.IsFinite(k.WarmthC) || k.WarmthC is < 0 or > 30) return Fail($"{at}.warmthC: graus de 0 a 30");
            if (!double.IsFinite(k.RewearUpTo) || k.RewearUpTo is < 0 or > 5 || k.RewearUpTo > 0 && k.Outer) return Fail($"{at}.rewearUpTo: sujeira de 0 a 5, e não na peça de cima (o agasalho já sai da roupa suja)"); // #384
        }

        bool Kind(string? id) => id is not null && r.Find(id) is not null;
        if (string.IsNullOrWhiteSpace(r.DressUse)) return Fail($"{Root}.dressUse: o uso do guarda-roupa que troca de roupa");
        if (r.Moments is not { } m) return Fail($"{Root}.moments: {{home, sleep, work, shiftLeadMin, careers?, cold?, coldBelowC?, freshAfter?}}");
        foreach (var (key, id) in new[] { ("home", m.Home), ("sleep", m.Sleep), ("work", m.Work) })
            if (!Kind(id)) return Fail($"{Root}.moments.{key}: tipo '{id}' não existe em kinds");
        if (m.Cold is not null && !Kind(m.Cold)) return Fail($"{Root}.moments.cold: tipo '{m.Cold}' não existe em kinds");
        if (m.Out is not null && !Kind(m.Out)) return Fail($"{Root}.moments.out: tipo '{m.Out}' não existe em kinds");
        if (m.ShiftLeadMin is < 0 or > 360) return Fail($"{Root}.moments.shiftLeadMin: minutos de 0 a 360");
        if (m.ColdBelowC is < -30 or > 35 || m.ColdMarginC is < 0 or > 10 || m.IndoorC is < 0 or > 30) return Fail($"{Root}.moments: coldBelowC de -30 a 35, coldMarginC de 0 a 10, indoorC de 0 a 30");
        if (m.Careers is { } careers)
            foreach (var (career, id) in careers)
                if (!Kind(id)) return Fail($"{Root}.moments.careers.{career}: tipo '{id}' não existe em kinds");
        foreach (var (key, id) in new[] { ("home", m.Home), ("work", m.Work), ("out", m.Out), ("cold", m.Cold) }.Concat(m.Careers?.Select(c => ($"careers.{c.Key}", (string?)c.Value)) ?? []))
            if (id is not null && r.Find(id)!.Indoors) return Fail($"{Root}.moments.{key}: o tipo '{id}' é indoors (não sai de casa); a roupa de casa, a de sair, a do turno e o agasalho saem"); // #375
        if (r.Laundry is not { Loads.Count: > 0 } laundry) return Fail($"{Root}.laundry.loads: {{uso: peças por lavagem}} obrigatório");
        foreach (var (use, load) in laundry.Loads)
            if (string.IsNullOrWhiteSpace(use) || load is < 1 or > 60) return Fail($"{Root}.laundry.loads.{use}: de 1 a 60 peças");
        if (laundry.DryHours is < 0 or > 72 || laundry.RainFactor is < 1 or > 6 || laundry.WearPerWash is < 0 or > 50) return Fail($"{Root}.laundry: dryHours 0-72, rainFactor 1-6, wearPerWash 0-50");
        if (!double.IsFinite(laundry.NeedAheadHours) || laundry.NeedAheadHours is < 0 or > 72) return Fail($"{Root}.laundry.needAheadHours: de 0 a 72 horas"); // #389
        if (!double.IsFinite(laundry.BedSlackPts) || laundry.BedSlackPts is < 0 or > 50) return Fail($"{Root}.laundry.bedSlackPts: de 0 a 50 pontos de sono"); // #150
        if (laundry.OuterOnDress is { } onDress)
            foreach (var id in onDress)
                if (!Kind(id)) return Fail($"{Root}.laundry.outerOnDress: tipo '{id}' não existe em kinds");
        if (r.Effects is not { } fx) return Fail($"{Root}.effects: obrigatório");
        if (fx.HygieneNeed is { } need && !knownNeed(need)) return Fail($"{Root}.effects.hygieneNeed: necessidade '{need}' não existe");
        if (fx.DirtyHygieneFactor is < 1 or > 5 || fx.DirtyInterview is < 0 or > 1 || fx.ShabbyInterview is < 0 or > 1 || fx.ShabbyBelow is < 0 or > 100 || Math.Abs(fx.DirtyBond) > 20 || Math.Abs(fx.ShabbyBond) > 20)
            return Fail($"{Root}.effects: dirtyHygieneFactor 1-5, dirtyInterview e shabbyInterview 0-1, shabbyBelow 0-100, dirtyBond e shabbyBond até 20");
        if (r.Shop is { } shop && (shop.Resource <= 0 || shop.Price < 0 || shop.MinAgeYears is < 0 or > 100 || shop.Reserve < 0)) return Fail($"{Root}.shop: {{locationType, resource (> 0), price (≥ 0), minAgeYears, reserve}}");
        if (r.Shop?.Store is { } store && (store.StayMin is < 1 or > 240 || store.SlackMin is < 0 or > 240 || store.WalkMin is < 1 or > 240)) return Fail($"{Root}.shop.store: stayMin, slackMin e walkMin em minutos (até 240)");
        if (r.Shop?.Online is { } web && (!double.IsFinite(web.Chance) || web.Chance is < 0 or > 1 || web.Fee < 0 || !double.IsFinite(web.DeliveryHours) || web.DeliveryHours is < 0 or > 720))
            return Fail($"{Root}.shop.online: chance 0-1, fee ≥ 0, deliveryHours 0-720");
        if (r.Fallback is { } fallback)
            foreach (var (key, list) in fallback)
            {
                if (!Kind(key)) return Fail($"{Root}.fallback.{key}: tipo não existe em kinds");
                foreach (var id in list)
                    if (!Kind(id)) return Fail($"{Root}.fallback.{key}: tipo '{id}' não existe em kinds");
            }

        if (r.HamperAt is <= 0 or > 1 || r.WornOutBelow is < 0 or > 100 || r.AdultAgeYears is < 0 or > 30 || r.OutgrowYears is < 1 or > 10 || r.RetryMin is < 1 or > 120)
            return Fail($"{Root}: hamperAt 0-1, wornOutBelow 0-100, adultAgeYears 0-30, outgrowYears 1-10, retryMin 1-120");
        if (!double.IsFinite(r.OuterWashAt) || r.OuterWashAt is < 0.1 or > 10 || !double.IsFinite(r.OuterWashAnywayAt) || r.OuterWashAnywayAt < r.OuterWashAt || r.OuterWashAnywayAt > 10)
            return Fail($"{Root}.outerWashAt/outerWashAnywayAt: sujeira de 0,1 a 10 (1 = suja), outerWashAnywayAt ≥ outerWashAt");
        if (r.OverUse is { Length: 0 }) return Fail($"{Root}.overUse: o id do uso que põe ou tira o agasalho");
        if (r.Layers is { } layers && (!double.IsFinite(layers.LookAheadHours) || layers.LookAheadHours is < 0 or > 24)) return Fail($"{Root}.layers.lookAheadHours: de 0 a 24 horas");
        if (r.StartCondition is { } sc && (sc.Count != 2 || sc[0] is < 1 or > 100 || sc[1] is < 1 or > 100 || sc[0] > sc[1])) return Fail($"{Root}.startCondition: [mínimo, máximo] de 1 a 100");
        if (r.Texts is { } texts)
            foreach (var key in texts.Keys)
                if (!TextKeys.Contains(key)) return Fail($"{Root}.texts.{key}: use {string.Join("|", TextKeys)}");
        return Result<ClothesRules?>.Ok(r);
    }

    private static Result<ClothesRules?> Fail(string error) => Result<ClothesRules?>.Fail(error);
}
