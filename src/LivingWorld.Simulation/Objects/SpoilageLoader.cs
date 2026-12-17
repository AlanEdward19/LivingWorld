using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#322: lê o bloco <c>Spoilage</c> (validade da comida) com o caminho do campo em cada erro. Ausente = nulo (a despensa não estraga, como antes).</summary>
public static class SpoilageLoader
{
    private const string Root = "Spoilage";
    private static readonly string[] TextKeys = ["threw", "sick", "ateAnyway"];

    /// <param name="objects">os objetos do catálogo (a peça de guarda e o recurso precisam existir)</param>
    /// <param name="knownCause">a causa de episódio do bloco <c>Symptoms</c> (a intoxicação)</param>
    public static Result<SpoilageRules?> Parse(JsonNode? node, IReadOnlyList<ObjectDescriptor> objects, Func<string, bool> knownCause)
    {
        if (node is null) return Result<SpoilageRules?>.Ok(null);
        if (node is not JsonObject o) return Fail($"{Root}: precisa ser um objeto {{items, storage, states, notice, sick, desperate, texts?}}");
        if (o["items"] is not JsonArray itemsNode || itemsNode.Count == 0) return Fail($"{Root}.items: lista de alimentos obrigatória");
        var items = new List<SpoilItem>();
        for (int i = 0; i < itemsNode.Count; i++)
        {
            string at = $"{Root}.items[{i}]";
            if (itemsNode[i] is not JsonObject it || !Number(it["resource"], out var res) || objects.All(x => x.ResourceId != (int)res)) return Fail($"{at}.resource: recurso com descritor em Objects");
            if (items.Any(x => x.Resource == (int)res)) return Fail($"{at}.resource: {res} repetido");
            if (!Text(it["name"], out var name) || name.Length is 0 or > 32) return Fail($"{at}.name: texto de 1 a 32");
            if (!Number(it["share"], out var share) || share is < 0 or > 1) return Fail($"{at}.share: fração fresca de cada compra, de 0 (mantimento seco, #360) até 1");
            if (it["lifeHours"] is not JsonObject lo || lo[SpoilageRules.Room] is null) return Fail($"{at}.lifeHours: {{room: horas, fridge?: horas, ...}}");
            var life = new SortedDictionary<string, double>(StringComparer.Ordinal);
            foreach (var (kind, v) in lo)
            {
                if (!Number(v, out var hours) || hours is < 1 or > 87600) return Fail($"{at}.lifeHours.{kind}: horas de 1 a 87600");
                life[kind] = hours;
            }

            double seed = 0;
            if (it["seedPerMember"] is { } sn && (!Number(sn, out seed) || seed is < 0 or > 1000)) return Fail($"{at}.seedPerMember: unidades de 0 a 1000");
            double ready = 0; // #295: a refeição pronta vai antes da crua
            if (it["ready"] is { } rn && (!Number(rn, out ready) || ready is < 1 or > 10)) return Fail($"{at}.ready: peso de 1 a 10 do que gasta este alimento bom na escolha do que comer");
            double serves = 0; // #362: a refeição pronta vai no prato de quem come sem cozinhar, no lugar da comida crua
            if (it["serves"] is { } sv && (!Number(sv, out serves) || serves == res || objects.All(x => x.ResourceId != (int)serves))) return Fail($"{at}.serves: outro recurso com descritor em Objects, que este alimento substitui no prato");
            double perEater = 0; // #358: o fogão cozinha para quantos comem
            if (it["perEater"] is { } pe && (!Number(pe, out perEater) || perEater is <= 0 or > 10)) return Fail($"{at}.perEater: porções por morador, acima de 0 até 10, que o uso que produz este alimento faz (até o que rende)");
            List<FoodKind>? kinds = null; // #420: os tipos de comida do alimento (a compra comum, o preço, o fogão, a prateleira)
            if (it["kinds"] is { } kn)
            {
                if (kn is not JsonArray ka || ka.Count == 0) return Fail($"{at}.kinds: lista de {{id, name, share, price, cook, shelf}}");
                kinds = [];
                for (int k = 0; k < ka.Count; k++)
                {
                    string kat = $"{at}.kinds[{k}]";
                    if (ka[k] is not JsonObject ko || !Text(ko["id"], out var kid) || kid.Length is 0 or > 24 || kinds.Any(x => x.Id == kid)) return Fail($"{kat}.id: texto de 1 a 24, sem repetir");
                    if (!Text(ko["name"], out var kname) || kname.Length is 0 or > 32) return Fail($"{kat}.name: texto de 1 a 32");
                    if (!Number(ko["share"], out var kshare) || kshare is < 0 or > 1) return Fail($"{kat}.share: parte da compra comum de 0 (só a compra avulsa) a 1");
                    if (!Number(ko["price"], out var kprice) || kprice is < 0.1 or > 10) return Fail($"{kat}.price: fator do preço do mercado de 0,1 a 10");
                    if (ko["cook"] is not JsonValue kc || !kc.TryGetValue(out bool kcook)) return Fail($"{kat}.cook: verdadeiro (vai ao fogão) ou falso (come-se como está)");
                    if (!Number(ko["shelf"], out var kshelf) || kshelf is < 0 or > 1) return Fail($"{kat}.shelf: fração do estoque do balcão de 0 a 1");
                    // #505 (AD-365): a validade, a saciedade, a diversão, a dieta e o gosto pelo tipo, todos opcionais
                    double? klife = null, ksate = null, kdiet = null;
                    double kfun = 0, ktaste = 0;
                    if (ko["life"] is { } kl) { if (!Number(kl, out var v) || v is < 0.05 or > 100) return Fail($"{kat}.life: fator da validade de 0,05 a 100"); klife = v; }
                    if (ko["sate"] is { } ks) { if (!Number(ks, out var v) || v is < 0.1 or > 3) return Fail($"{kat}.sate: saciedade de 0,1 a 3"); ksate = v; }
                    if (ko["diet"] is { } kd) { if (!Number(kd, out var v) || v is < 0 or > 1) return Fail($"{kat}.diet: valor na dieta de 0 a 1"); kdiet = v; }
                    if (ko["fun"] is { } kf && (!Number(kf, out kfun) || kfun is < 0 or > 50)) return Fail($"{kat}.fun: diversão por unidade de 0 a 50");
                    if (ko["taste"] is { } kt && (!Number(kt, out ktaste) || ktaste is < 0 or > 1)) return Fail($"{kat}.taste: variação do gosto de pessoa para pessoa de 0 a 1");
                    kinds.Add(new FoodKind(kid, kname, kshare, kprice, kcook, kshelf, klife, ksate, kfun, kdiet, ktaste));
                }

                if (kinds.Sum(x => x.Share) <= 0) return Fail($"{at}.kinds: ao menos um tipo com share > 0 (a compra comum da casa)");
                if (share is <= 0 or >= 1) return Fail($"{at}.kinds: só no alimento que a compra traz em parte fresco (share entre 0 e 1)");
                if (items.Any(x => x.Kinds is not null)) return Fail($"{at}.kinds: só um alimento com tipos");
            }

            double? diet = null; // #505: o valor na dieta do que não tem tipo (o básico seco)
            if (it["diet"] is { } dn) { if (!Number(dn, out var v) || v is < 0 or > 1) return Fail($"{at}.diet: valor na dieta de 0 a 1"); diet = v; }
            items.Add(new SpoilItem((int)res, name, share, life, (int)seed, ready, (int)serves, perEater, kinds, diet));
        }

        var storage = new List<SpoilStorage>();
        if (o["storage"] is { } storageNode)
        {
            if (storageNode is not JsonArray sa) return Fail($"{Root}.storage: lista de {{object, kind, power?}}");
            for (int i = 0; i < sa.Count; i++)
            {
                string at = $"{Root}.storage[{i}]";
                if (sa[i] is not JsonObject s || !Text(s["object"], out var obj) || objects.All(x => x.Id != obj)) return Fail($"{at}.object: objeto de Objects");
                if (!Text(s["kind"], out var kind) || kind.Length is 0 or > 16 || kind == SpoilageRules.Room) return Fail($"{at}.kind: tipo de guarda (chave de lifeHours, não room)");
                string? power = null;
                if (s["power"] is { } pn && (!Text(pn, out power) || power.Length == 0)) return Fail($"{at}.power: o uso ou toggle que a conta cortada bloqueia");
                double capacity = 0, meter = 0; // #298: capacidade e consumo de luz
                if (s["capacity"] is { } cap && (!Number(cap, out capacity) || capacity is < 0 or > 100000)) return Fail($"{at}.capacity: unidades frescas de 0 (sem limite) a 100000");
                if (s["meterPerHour"] is { } mp && (!Number(mp, out meter) || meter is < 0 or > 100)) return Fail($"{at}.meterPerHour: horas medidas por hora ligada, de 0 a 100");
                if (s["breakPerDay"] is not null || s["repair"] is not null) return Fail($"{at}.breakPerDay: saiu (#428): a peça de guarda quebra pelo desgaste das horas ligada (Wear.items com run: on), com o conserto de lá");
                storage.Add(new SpoilStorage(obj, kind, power, (long)capacity, meter));
            }
        }

        if (o["states"] is not JsonObject st || !Number(st["passingAt"], out var passing) || !Number(st["spoiledAt"], out var spoiled) || !Number(st["obviousAt"], out var obvious)
            || passing <= 0 || spoiled <= passing || obvious <= spoiled || obvious > 10)
            return Fail($"{Root}.states: {{passingAt, spoiledAt, obviousAt}} em fração da validade, crescentes (0 < passando < estragado < claro ≤ 10)");
        double useFirst = 0; // #298: o que está para vencer vai primeiro no prato misto
        if (st["useFirstAt"] is not null && (!Number(st["useFirstAt"], out useFirst) || useFirst < 0 || useFirst > passing)) return Fail($"{Root}.states.useFirstAt: de 0 a passingAt");
        if (o["notice"] is not JsonObject no || !Number(no["base"], out var noticeBase) || noticeBase is < 0 or > 1) return Fail($"{Root}.notice.base: chance de 0 a 1 de perceber o estragado");
        var traits = new SortedDictionary<string, double>(StringComparer.Ordinal);
        if (no["traits"] is { } tn)
        {
            if (tn is not JsonObject to) return Fail($"{Root}.notice.traits: {{traço: peso -1 a 1}}");
            foreach (var (trait, v) in to)
            {
                if (!Number(v, out var w) || w is < -1 or > 1) return Fail($"{Root}.notice.traits.{trait}: peso de -1 a 1");
                traits[trait] = w;
            }
        }

        if (o["sick"] is not JsonObject so || !Number(so["passing"], out var sickPassing) || !Number(so["spoiled"], out var sickSpoiled) || sickPassing is < 0 or > 1 || sickSpoiled is < 0 or > 1)
            return Fail($"{Root}.sick: {{passing, spoiled}} chances de 0 a 1, cause?, onsetMin?: [mín, máx]");
        string? cause = null;
        if (so["cause"] is { } cn && (!Text(cn, out cause) || !knownCause(cause))) return Fail($"{Root}.sick.cause: causa de episódio (sem need) do bloco Symptoms");
        double onMin = 60, onMax = 360;
        if (so["onsetMin"] is { } on && (on is not JsonArray oa || oa.Count != 2 || !Number(oa[0], out onMin) || !Number(oa[1], out onMax) || onMin < 0 || onMax < onMin || onMax > 4320))
            return Fail($"{Root}.sick.onsetMin: [mínimo, máximo] em minutos, de 0 a 4320");
        if (o["desperate"] is not JsonObject de || !Number(de["hungerBelow"], out var desperate) || desperate is < 0 or > 100) return Fail($"{Root}.desperate.hungerBelow: fome de 0 a 100");
        double poor = desperate;
        if (de["poorHungerBelow"] is { } pn2 && (!Number(pn2, out poor) || poor is < 0 or > 100)) return Fail($"{Root}.desperate.poorHungerBelow: fome de 0 a 100");
        double taint = spoiled;
        if (o["taintWear"] is { } tw && (!Number(tw, out taint) || taint < 0 || taint > obvious)) return Fail($"{Root}.taintWear: desgaste de 0 ao claro");
        double eatFirst = 1;
        if (o["eatFirst"] is { } ef && (!Number(ef, out eatFirst) || eatFirst is < 1 or > 10)) return Fail($"{Root}.eatFirst: peso de 1 a 10 do que está passando na escolha do que comer");
        bool nightServes = false;
        if (o["nightServes"] is { } ns && (ns is not JsonValue nv || !nv.TryGetValue(out nightServes))) return Fail($"{Root}.nightServes: verdadeiro ou falso");
        DietRules? dietRules = null; // #505 (AD-365): a dieta pesa no corpo
        if (o["diet"] is { } dietNode)
        {
            const string shape = "{days, base, start, poorBelow, health, tired, bankMax, release}";
            if (dietNode is not JsonObject dg) return Fail($"{Root}.diet: {shape}");
            double D(string key, double fallback) => dg[key] is { } n && Number(n, out var v) ? v : dg[key] is null ? fallback : double.NaN;
            double days = D("days", 21), bas = D("base", 0.6), start = D("start", 0.7), poorBelow = D("poorBelow", 0.5), health = D("health", 0), tired = D("tired", 0), bankMax = D("bankMax", 0), release = D("release", 0.5);
            if (days is not (>= 1 and <= 365)) return Fail($"{Root}.diet.days: dias de 1 a 365 (a média móvel da dieta)");
            if (bas is not (>= 0 and <= 1) || start is not (>= 0 and <= 1) || poorBelow is not (>= 0 and <= 1)) return Fail($"{Root}.diet: base, start e poorBelow de 0 a 1");
            if (health is not (>= 0 and <= 50)) return Fail($"{Root}.diet.health: pontos do teto da saúde de 0 a 50");
            if (tired is not (>= 0 and <= 10)) return Fail($"{Root}.diet.tired: sono por hora de 0 a 10");
            if (bankMax is not (>= 0 and <= 100) || release is not (> 0 and <= 1)) return Fail($"{Root}.diet: bankMax de 0 a 100 e release acima de 0 até 1");
            dietRules = new DietRules(days, bas, start, poorBelow, health, tired, bankMax, release);
        }

        ThriftRules? thrift = null; // #505: a lista pelo gosto e pelo preço
        if (o["thrift"] is { } thriftNode)
        {
            if (thriftNode is not JsonObject bo || !Number(bo["comfort"], out var comfort) || comfort is < 1 or > 100) return Fail($"{Root}.thrift.comfort: vezes o custo da lista de 1 a 100 (acima, a casa compra pelo gosto)");
            thrift = new ThriftRules(comfort);
        }

        IReadOnlyDictionary<string, string>? texts = null;
        if (o["texts"] is { } textsNode)
        {
            if (textsNode is not JsonObject tx) return Fail($"{Root}.texts: {{{string.Join(", ", TextKeys)}}}");
            var words = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, v) in tx)
            {
                if (!TextKeys.Contains(key) || !Text(v, out var text) || text.Length is 0 or > 120) return Fail($"{Root}.texts.{key}: use {string.Join("|", TextKeys)} com texto de 1 a 120");
                words[key] = text;
            }

            texts = words;
        }

        return Result<SpoilageRules?>.Ok(new SpoilageRules(items, storage, passing, spoiled, obvious, noticeBase, traits, sickPassing, sickSpoiled, cause,
            (int)Math.Round(onMin), (int)Math.Round(onMax), desperate, poor, taint, texts, eatFirst, useFirst, nightServes, dietRules, thrift));
    }

    private static Result<SpoilageRules?> Fail(string error) => Result<SpoilageRules?>.Fail(error);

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
