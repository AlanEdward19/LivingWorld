using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>Poderes já lidos, com o que precisam para existir noutro mundo (<see cref="PowerParcel"/>).</summary>
public sealed record CarriedPowers(ExtraordinaryScenarioData Powers, WorldPresentation? Looks);

/// <summary>#1368: o recorte de um pacote com só o que um poder precisa para existir noutro mundo: ele, os poderes que as formas dele dão, o que o enfraquece,
/// a reação das culturas ao que se vê e a aparência. É um pedaço de cenário comum: os mesmos leitores do cenário o conferem.</summary>
public static class PowerParcel
{
    /// <summary>Recorta <paramref name="powerId"/> dos blocos do pacote. Nulo se o pacote não tem o poder.</summary>
    public static JsonObject? Cut(JsonObject blocks, string powerId, int nearTownCells)
    {
        if (blocks["Extraordinary"] is not JsonObject extra) return null;
        var all = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var power in Items(extra["Descriptors"]))
            if (IdOf(power) is { } id) all.TryAdd(id, power); // o repetido e o sem nome não valem (PowerCatalog avisa)
        if (!all.ContainsKey(powerId)) return null;
        var chosen = new List<string>();
        Take(powerId);

        var powers = chosen.Select(id => all[id]).ToList();
        var words = new HashSet<string>(powers.SelectMany(Texts), StringComparer.Ordinal);
        var weak = new HashSet<string>(words.Select(PowerCatalogData.Head), StringComparer.Ordinal); // "tipo:fator" nas fraquezas; o nome do tipo nas estrelas que adoecem
        var cut = new JsonObject { ["Enabled"] = true, ["Descriptors"] = Clone(powers.Select(p => Teachable(p, powers))), ["Mastery"] = PowerMasteryLoader.Node() }; // #1444: num mundo sem poderes, o treino chega com o primeiro
        Put(cut, "CulturalResponses", Items(extra["CulturalResponses"]).Where(r => words.Contains(Text(r["Manifestation"]) ?? "")));
        if (extra["Origins"] is JsonObject origins)
        {
            var kept = new JsonObject();
            var emitters = Items(origins["Emitters"]).Where(e => weak.Contains(Text(e["Type"]) ?? "") && !(Text(e["Source"]) ?? "").StartsWith("artifact:", StringComparison.Ordinal))
                .Select((e, i) => Settle(e, nearTownCells * (i + 1))).ToList();
            Put(kept, "Emitters", emitters);
            var forms = powers.SelectMany(p => Items(p["Forms"])).Select(f => Text(f["Id"])).ToHashSet();
            Put(kept, "Weaknesses", Items(origins["Weaknesses"]).Where(w => weak.Contains(Text(w["Type"]) ?? "")).Select(w => Narrow(w, chosen, forms)).OfType<JsonObject>());
            if (kept.Count > 0)
            {
                if (origins["WeaknessSum"] is { } sum) kept["WeaknessSum"] = sum.DeepClone();
                cut["Origins"] = kept;
            }
        }
        var parcel = new JsonObject { ["Extraordinary"] = cut };
        if (blocks["Presentation"] is JsonObject looks && Look(looks, words) is { Count: > 0 } look) parcel["Presentation"] = look;
        return parcel;

        void Take(string id)
        {
            if (chosen.Contains(id) || !all.TryGetValue(id, out var power)) return;
            chosen.Add(id);
            foreach (var form in Items(power["Forms"]))
                foreach (var given in form["Powers"] as JsonArray ?? []) Take(Text(given) ?? "");
        }
    }

    /// <summary>Um poder solto (o que o jogador criou): já é o recorte inteiro.</summary>
    public static JsonObject Of(JsonObject power) => new() { ["Extraordinary"] = new JsonObject { ["Enabled"] = true, ["Descriptors"] = new JsonArray(power.DeepClone()), ["Mastery"] = PowerMasteryLoader.Node() } };

    /// <summary>O id de um poder ainda não lido; nulo se não é um texto.</summary>
    internal static string? IdOf(JsonNode? power) => Text((power as JsonObject)?["Id"]) is { Length: > 0 } id ? id : null;

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>Por que o recorte não serve a mundo nenhum, ou nulo: os poderes e a aparência, lidos como <see cref="Bring"/> os lê.</summary>
    internal static string? Problem(JsonObject parcel) => Read(parcel) is { IsSuccess: false, Error: var error } ? error : PresentationLoader.Load(parcel).Error;

    /// <summary>Os poderes que o recorte traz, na ordem dele, ou por que não serve.</summary>
    public static Result<ExtraordinaryScenarioData> Read(JsonObject parcel) =>
        parcel["Extraordinary"] is JsonObject ? ExtraordinaryScenarioLoader.Load(parcel.ToJsonString())
            : Result<ExtraordinaryScenarioData>.Fail("poder: o recorte não traz nenhum");

    /// <summary>Traz ao mundo o que falta nele. O que o mundo já define vence, e nada do que chega dá poder a mais ninguém: sem prevalência, sem alelo na
    /// população, sem mutação. Confere tudo antes de escrever.</summary>
    internal static Result<Unit> Bring(WorldState world, JsonObject parcel)
    {
        var read = Read(parcel);
        if (!read.IsSuccess) return Result<Unit>.Fail(read.Error!);
        var looks = PresentationLoader.Load(parcel);
        if (!looks.IsSuccess) return Result<Unit>.Fail(looks.Error!);
        Bring(world, new CarriedPowers(read.Value!, looks.Value));
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>O recorte dos poderes dados a quem parte deste mundo, para existirem no outro; nulo se não lhe deram nenhum.</summary>
    internal static CarriedPowers? Pack(WorldState world, IReadOnlyCollection<string> gifts)
    {
        var chosen = new List<PowerDescriptor>();
        foreach (string id in gifts) Take(id);
        if (chosen.Count == 0) return null;
        var laws = world.Extraordinary;
        var words = new HashSet<string>(chosen.SelectMany(p => Texts(JsonSerializer.SerializeToNode(p))), StringComparer.Ordinal);
        var weak = new HashSet<string>(words.Select(PowerCatalogData.Head), StringComparer.Ordinal);
        var ids = chosen.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var forms = chosen.SelectMany(p => p.Forms ?? []).Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        PowerOriginRules? origins = null;
        if (laws.Origins is { } rules)
        {
            int near = PowerCatalogData.Embedded.NearTownCells;
            var emitters = rules.Emitters.Where(e => weak.Contains(e.Type) && !e.Source.StartsWith("artifact:", StringComparison.Ordinal))
                .Select((e, i) => e with { DosePerHour = 0, Source = e.Source.StartsWith("place:", StringComparison.Ordinal) ? Near(near * (i + 1)) : e.Source }).ToList();
            var weaknesses = (rules.Weaknesses ?? []).Where(w => weak.Contains(w.Type) && (w.Powers.Count == 0 || w.Powers.Any(ids.Contains)))
                .Select(w => w with { Powers = [.. w.Powers.Where(ids.Contains)], Form = w.Form is { } form && forms.Contains(form) ? form : null }).ToList();
            if (emitters.Count + weaknesses.Count > 0)
                origins = new PowerOriginRules(null, emitters, [], []) { Weaknesses = weaknesses.Count > 0 ? weaknesses : null, WeaknessSum = rules.WeaknessSum };
        }
        var own = (laws.InheritanceRules?.PerPower ?? new Dictionary<string, PowerGenetics>()).Where(g => ids.Contains(g.Key)).ToDictionary(StringComparer.Ordinal);
        return new CarriedPowers(new ExtraordinaryScenarioData(true, chosen, [.. laws.CulturalResponses.Where(r => words.Contains(r.Manifestation))], 0,
            own.Count > 0 ? new PowerInheritanceRules(null, own) : null)
        { Origins = origins, Mastery = laws.Mastery }, Looks());

        void Take(string id)
        {
            if (chosen.Any(p => p.Id == id) || PowerEffects.Find(world, id) is not { } power) return;
            chosen.Add(power);
            foreach (var form in power.Forms ?? [])
                foreach (string given in form.Powers ?? []) Take(given);
        }

        WorldPresentation? Looks()
        {
            if (world.Presentation is not { } looks) return null;
            var cited = new HashSet<string>(words.SelectMany(w => w.Split(':')), StringComparer.Ordinal);
            var seen = looks.Forms.Where(f => cited.Contains(f.Id)).ToList();
            cited.UnionWith(seen.Select(f => f.AuraId).OfType<string>());
            var (effects, runs) = (looks.Effects.Where(e => cited.Contains(e.Id)).ToList(), (looks.Runs ?? []).Where(r => cited.Contains(r.Id)).ToList());
            return effects.Count + seen.Count + runs.Count == 0 ? null : new WorldPresentation(effects, seen, runs.Count > 0 ? runs : null);
        }
    }

    private static string Near(int cells) => "near:town:" + cells.ToString(CultureInfo.InvariantCulture);

    internal static void Bring(WorldState world, CarriedPowers carried)
    {
        var (had, more) = (world.Extraordinary, carried.Powers);
        var news = more.Descriptors.Where(d => !had.Descriptors.Any(h => h.Id == d.Id)).ToList();
        var origins = Join(had.Origins, more.Origins);
        if (news.Count > 0 || !had.Enabled || !ReferenceEquals(origins, had.Origins))
            world.UseExtraordinary(new ExtraordinaryScenarioData(true, [.. had.Descriptors, .. news],
                [.. had.CulturalResponses, .. more.CulturalResponses.Where(r => !had.CulturalResponses.Any(h => h.CultureId == r.CultureId && h.Manifestation == r.Manifestation))],
                had.Enabled ? had.Prevalence : 0, Quiet(had, more, news))
            { Origins = origins, Afterlife = had.Afterlife, Conduct = had.Conduct, Mastery = had.Enabled ? had.Mastery : more.Mastery ?? had.Mastery });
        if (carried.Looks is { } look) world.UsePresentation(Join(world.Presentation, look));
    }

    /// <summary>A genética do mundo com os recém-chegados calados. Os de antes ficam com a frequência que tinham: ela divide a prevalência pelo número de
    /// poderes, e mudaria com mais um. Num mundo de poderes desligados, os que ele declarava seguem sem aparecer em ninguém.</summary>
    private static PowerInheritanceRules Quiet(ExtraordinaryScenarioData had, ExtraordinaryScenarioData more, IReadOnlyList<PowerDescriptor> news)
    {
        var rules = PowerInheritanceRules.Resolve(had.InheritanceRules);
        var each = new Dictionary<string, PowerGenetics>(rules.PerPower ?? new Dictionary<string, PowerGenetics>(), StringComparer.Ordinal);
        if (had.Enabled)
            foreach (var locus in PowerGenome.Layout(had))
                if (had.Prevalence > 0 && locus.Genetics.AlleleFrequency is null) each[locus.PowerId] = locus.Genetics with { AlleleFrequency = locus.FounderFrequency };
        if (!had.Enabled)
            foreach (var old in had.Descriptors) each[old.Id] = rules.For(old.Id) with { AlleleFrequency = 0, MutationRate = 0 };
        foreach (var power in news)
            each[power.Id] = more.InheritanceRules?.PerPower?.GetValueOrDefault(power.Id) is { } own
                ? own with { AlleleFrequency = 0, MutationRate = 0 }
                : new PowerGenetics(AlleleFrequency: 0, Penetrance: 0, MutationRate: 0); // não declarou genética: não passa aos filhos
        return new PowerInheritanceRules(rules.Genetics, each);
    }

    private static PowerOriginRules? Join(PowerOriginRules? had, PowerOriginRules? more)
    {
        if (more is null) return had;
        if (had is null) return more;
        var emitters = more.Emitters.Where(e => !had.Emitters.Any(h => h.Id == e.Id || h.Type == e.Type)).ToList();
        var weaknesses = (more.Weaknesses ?? []).Where(w => had.Weaknesses?.Any(h => h.Type == w.Type) != true).ToList();
        if (emitters.Count == 0 && weaknesses.Count == 0) return had;
        return had with
        {
            Emitters = [.. had.Emitters, .. emitters],
            Weaknesses = weaknesses.Count == 0 ? had.Weaknesses : [.. had.Weaknesses ?? [], .. weaknesses],
            WeaknessSum = had.WeaknessSum ?? more.WeaknessSum,
        };
    }

    private static WorldPresentation Join(WorldPresentation? had, WorldPresentation more)
    {
        if (had is null) return more;
        var runs = (more.Runs ?? []).Where(r => had.Runs?.Any(h => h.Id == r.Id) != true).ToList();
        return had with // os prédios e o trilho do mundo ficam como estão
        {
            Effects = [.. had.Effects, .. more.Effects.Where(e => had.Effect(e.Id) is null)],
            Forms = [.. had.Forms, .. more.Forms.Where(f => had.Form(f.Id) is null)],
            Runs = runs.Count == 0 ? had.Runs : [.. had.Runs ?? [], .. runs],
        };
    }

    // --- o recorte ---

    /// <summary>Uma forma que se aprende com quem já tem outra: se essa outra ficou no pacote, sobram os outros caminhos de aprender.</summary>
    private static JsonObject Teachable(JsonObject power, List<JsonObject> came)
    {
        var known = came.SelectMany(p => Items(p["Forms"])).Select(f => Text(f["Id"])).ToHashSet();
        var copy = (JsonObject)power.DeepClone();
        foreach (var form in Items(copy["Forms"]))
            foreach (var way in (form["Learn"] as JsonArray ?? []).ToList())
                if (Text(way) is { } token && token.StartsWith("contact:", StringComparison.Ordinal) && !known.Contains(token["contact:".Length..])) ((JsonArray)form["Learn"]!).Remove(way);
        return copy;
    }

    /// <summary>A célula que o pacote aponta é do mapa dele: noutro mundo o lugar fica perto da primeira cidade. A dose não vem: ninguém mais ganha poder.</summary>
    private static JsonObject Settle(JsonObject emitter, int near)
    {
        var copy = (JsonObject)emitter.DeepClone();
        if ((Text(copy["Source"]) ?? "").StartsWith("place:", StringComparison.Ordinal)) copy["Source"] = Near(near);
        copy["DosePerHour"] = 0;
        return copy;
    }

    /// <summary>A regra da fraqueza só com os poderes e a forma que vieram; nula se era só de quem ficou.</summary>
    private static JsonObject? Narrow(JsonObject rule, List<string> powers, HashSet<string?> forms)
    {
        var copy = (JsonObject)rule.DeepClone();
        if (copy["Powers"] is JsonArray { Count: > 0 } named)
        {
            var left = named.Select(p => Text(p) ?? "").Where(powers.Contains).ToList();
            if (left.Count == 0) return null;
            copy["Powers"] = new JsonArray([.. left.Select(p => (JsonNode)p)]);
        }
        if (copy["Form"] is { } form && !forms.Contains(Text(form))) copy.Remove("Form");
        return copy;
    }

    /// <summary>Só os efeitos, formas e rastros que o recorte cita (o rastro vem no fim do token), e as auras dessas formas.</summary>
    private static JsonObject Look(JsonObject looks, HashSet<string> words)
    {
        var cited = new HashSet<string>(words.SelectMany(w => w.Split(':')), StringComparer.Ordinal);
        var forms = Cited(looks["forms"]);
        cited.UnionWith(forms.SelectMany(Texts));
        var cut = new JsonObject();
        Put(cut, "effects", Cited(looks["effects"]));
        Put(cut, "forms", forms);
        Put(cut, "runs", Cited(looks["runs"]));
        return cut;

        List<JsonObject> Cited(JsonNode? list) => [.. Items(list).Where(i => cited.Contains(Text(i["id"]) ?? ""))];
    }

    private static IEnumerable<JsonObject> Items(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();

    private static JsonArray Clone(IEnumerable<JsonObject> items) => new([.. items.Select(i => i.DeepClone())]);

    private static void Put(JsonObject into, string key, IEnumerable<JsonObject> items)
    {
        if (Clone(items) is { Count: > 0 } list) into[key] = list;
    }

    private static IEnumerable<string> Texts(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Texts(p.Value)),
        JsonArray a => a.SelectMany(Texts),
        JsonValue v when v.TryGetValue(out string? text) => [text],
        _ => [],
    };
}
