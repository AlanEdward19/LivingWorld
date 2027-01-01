using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#264: lê do cenário o bloco <c>Home</c> (móveis à venda, preços, beleza, pinturas e o custo da obra; ver <see cref="HomeCatalog"/>) e o junta ao catálogo padrão
/// <c>scenarios/catalog/home-build.json</c> que o cenário estende. O código não conhece nenhum móvel nem preço: tudo vem do dado.</summary>
public static class HomeLoader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip };
    private static readonly string[] PaintKinds = ["floor", "wall"];

    /// <summary>Junta o bloco do catálogo-base ao do cenário: categoria, móvel (por objeto) e pintura de mesmo id ficam como o cenário os tem; regras e obra do cenário vencem.</summary>
    public static void Merge(JsonObject root, JsonObject catalog)
    {
        if (catalog["Home"] is not JsonObject baseHome) return;
        if (root["Home"] is not JsonObject own) { root["Home"] = baseHome.DeepClone(); return; }
        if (baseHome["fragment"] is null) own.Remove("fragment"); // #316: o catálogo de compra completo chegou depois de um pedaço (a máquina e o guarda-roupa da roupa)
        foreach (var key in new[] { "rules", "build" })
            if (own[key] is null && baseHome[key] is { } value) own[key] = value.DeepClone();
        MergeList(own, baseHome, "categories", "id");
        MergeList(own, baseHome, "items", "object");
        MergeList(own, baseHome, "paints", "id");
        MergeHaul(own, baseHome);
    }

    /// <summary>#265: o bloco <c>haul</c> do cenário vence; o que ele não diz (mãos, entrega, alcance) vem do catálogo-base, e peso e veículos juntam por id.</summary>
    private static void MergeHaul(JsonObject own, JsonObject baseHome)
    {
        if (baseHome["haul"] is not JsonObject baseHaul) return;
        if (own["haul"] is not JsonObject haul) { own["haul"] = baseHaul.DeepClone(); return; }
        foreach (var key in new[] { "hands", "delivery", "reachM", "fleet", "pick" })
            if (haul[key] is null && baseHaul[key] is { } value) haul[key] = value.DeepClone();
        if (!haul.ContainsKey("choice") && baseHaul["choice"] is { } choice) haul["choice"] = choice.DeepClone(); // #422: "choice": null no cenário desliga a escolha (o plano sempre pede a entrega)
        MergeList(haul, baseHaul, "vehicles", "id");
        if (baseHaul["heft"] is JsonObject baseHeft)
        {
            var heft = haul["heft"] as JsonObject ?? (JsonObject)(haul["heft"] = new JsonObject());
            foreach (var (id, value) in baseHeft)
                if (!heft.ContainsKey(id) && value is not null) heft[id] = value.DeepClone();
        }
    }

    private static void MergeList(JsonObject own, JsonObject baseHome, string key, string idKey)
    {
        if (baseHome[key] is not JsonArray baseList) return;
        if (own[key] is not JsonArray list) { own[key] = baseList.DeepClone(); return; }
        var have = list.Select(o => o?[idKey]?.ToString()).ToHashSet();
        foreach (var item in baseList)
            if (item is JsonObject o && have.Add(o[idKey]?.ToString())) list.Add(o.DeepClone());
    }

    /// <summary>O bloco <c>Home</c>; ausente = nulo. Valida ids, objetos, categorias, recursos e números.</summary>
    public static Result<HomeCatalog?> Parse(JsonNode? node, IReadOnlyList<ObjectDescriptor> objects, RoomCatalog? rooms = null)
    {
        if (node is null) return Result<HomeCatalog?>.Ok(null);
        if (node is JsonObject piece && piece["fragment"] is JsonValue flag && flag.TryGetValue(out bool fragment) && fragment) return Result<HomeCatalog?>.Ok(null); // #316: só o pedaço (sem o catálogo de compra home-build): nada à venda, inerte
        HomeCatalog? catalog;
        try { catalog = node.Deserialize<HomeCatalog>(Options); }
        catch (JsonException e) { return Fail($"Home: {e.Message}"); }
        if (catalog is null) return Fail("Home: precisa ser um objeto");
        catalog = VehicleLoader.WithReadyModels(catalog);

        var rules = catalog.Rules;
        if (rules.ResalePercent is < 0 or > 100 || rules.DeliveryMin < 0 || rules.OrderMarkupPercent < 0 || rules.MaxPieces is < 1 or > 500) return Fail("Home.rules: números fora do limite");
        var build = catalog.Build;
        if (build.Wall < 0 || build.Door < 0 || build.Demolish < 0 || build.Cell < 0 || build.MaxExtraCells is < 0 or > 64) return Fail("Home.build: preço negativo ou MaxExtraCells fora de 0 a 64");
        if (BuildError(catalog, build, objects, rooms) is { } buildError) return Fail(buildError);
        for (int i = 0; i < catalog.Categories.Count; i++)
        {
            var c = catalog.Categories[i];
            if (string.IsNullOrWhiteSpace(c.Id) || c.Name.Length is 0 or > 24 || catalog.Categories.Count(x => x.Id == c.Id) > 1) return Fail($"Home.categories[{i}]: {{id único, name (1 a 24 caracteres)}}");
        }

        for (int i = 0; i < catalog.Items.Count; i++)
        {
            var item = catalog.Items[i];
            var at = $"Home.items[{i}]";
            if (objects.All(o => o.Id != item.Object)) return Fail($"{at}.object: '{item.Object}' não existe em Objects");
            if (catalog.Items.Count(x => x.Object == item.Object) > 1) return Fail($"{at}.object: '{item.Object}' duplicado");
            if (catalog.Items.Count(x => x.Resource == item.Resource) > 1) return Fail($"{at}.resource: {item.Resource} já é de outro móvel");
            if (catalog.Categories.All(c => c.Id != item.Category)) return Fail($"{at}.category: '{item.Category}' não existe em Home.categories");
            if (item.Price < 0 || !double.IsFinite(item.Beauty) || Math.Abs(item.Beauty) > 50) return Fail($"{at}: preço negativo ou beleza fora de -50 a 50");
            if (item.Craft is { } craft && (craft.Hours < 0 || craft.Materials.Any(m => !int.TryParse(m.Key, out _) || m.Value < 0))) return Fail($"{at}.craft: horas e materiais (recurso → quantidade) válidos");
        }

        for (int i = 0; i < catalog.Paints.Count; i++)
        {
            var p = catalog.Paints[i];
            var at = $"Home.paints[{i}]";
            if (string.IsNullOrWhiteSpace(p.Id) || p.Name.Length is 0 or > 24 || catalog.Paints.Count(x => x.Id == p.Id) > 1) return Fail($"{at}: {{id único, name (1 a 24 caracteres)}}");
            if (!PaintKinds.Contains(p.Kind) || p.Color.Length != 6 || !p.Color.All(Uri.IsHexDigit)) return Fail($"{at}: kind floor|wall e color com 6 dígitos hexadecimais");
            if (p.Price < 0 || !double.IsFinite(p.Beauty) || Math.Abs(p.Beauty) > 50) return Fail($"{at}: preço negativo ou beleza fora de -50 a 50");
        }

        if (catalog.Haul is { } haul && HaulError(catalog, haul) is { } haulError) return Fail(haulError);
        return Result<HomeCatalog?>.Ok(catalog.Items.Count == 0 && catalog.Paints.Count == 0 ? null : catalog);
    }

    /// <summary>#1365: a obra grande: janela, andar, telhados, cômodos prontos e o que a casa precisa ter.</summary>
    private static string? BuildError(HomeCatalog catalog, HomeBuild build, IReadOnlyList<ObjectDescriptor> objects, RoomCatalog? kinds)
    {
        static bool Beauty(double b) => double.IsFinite(b) && Math.Abs(b) <= 50;
        static bool Named(string? id, string? name) => !string.IsNullOrWhiteSpace(id) && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && name is { Length: > 0 and <= 24 };
        if (build.Window is { } w && (w.Price < 0 || w.Close < 0 || !Beauty(w.Beauty))) return "Home.build.window: preço negativo ou beleza fora de -50 a 50";
        if (build.Storey < 0 || build.MaxStoreys is < 0 or > 3 || build.UndoMin is < 0 or > 1440) return "Home.build: storey >= 0, maxStoreys de 0 a 3 e undoMin de 0 a 1440";
        bool Kind(string? id) => id is null || kinds is null || kinds.Kinds.Any(k => k.Id == id);
        if (!Kind(build.StoreyKind)) return $"Home.build.storeyKind: '{build.StoreyKind}' não existe em Rooms.kinds";
        for (int i = 0; i < (build.Roofs?.Count ?? 0); i++)
        {
            var r = build.Roofs![i];
            if (!Named(r.Id, r.Name) || r.Id == "original" || build.Roofs.Count(x => x.Id == r.Id) > 1 || string.IsNullOrWhiteSpace(r.Form) || r.Color is not { Length: 6 } || !r.Color.All(Uri.IsHexDigit) || r.Price < 0 || !Beauty(r.Beauty))
                return $"Home.build.roofs[{i}]: {{id único (menos 'original'), name (1 a 24), form, color com 6 dígitos hexadecimais, price >= 0, beauty de -50 a 50}}";
        }

        for (int i = 0; i < (build.Rooms?.Count ?? 0); i++)
        {
            var r = build.Rooms![i];
            if (!Named(r.Id, r.Name) || build.Rooms.Count(x => x.Id == r.Id) > 1 || string.IsNullOrWhiteSpace(r.Kind) || r.Width is < 1 or > 8 || r.Depth is < 1 or > 8)
                return $"Home.build.rooms[{i}]: {{id único, name (1 a 24), kind, width e depth de 1 a 8}}";
            if (!Kind(r.Kind)) return $"Home.build.rooms[{i}].kind: '{r.Kind}' não existe em Rooms.kinds";
            if (r.Floor is not null && catalog.Paint(r.Floor)?.Kind != "floor" || r.Wall is not null && catalog.Paint(r.Wall)?.Kind != "wall") return $"Home.build.rooms[{i}]: floor e wall são pinturas de Home.paints do tipo certo";
        }

        for (int i = 0; i < (build.Essentials?.Count ?? 0); i++)
        {
            var e = build.Essentials![i];
            if (!Named(e.Id, e.Name) || build.Essentials.Count(x => x.Id == e.Id) > 1 || e.PerResidents is < 0 or > 20 || e.Objects is not { Count: > 0 }) return $"Home.build.essentials[{i}]: {{id único, name (1 a 24), objects, perResidents de 0 a 20}}";
            if (e.Objects.FirstOrDefault(id => objects.All(o => o.Id != id)) is { } missing) return $"Home.build.essentials[{i}].objects: '{missing}' não existe em Objects";
            if (e.Elsewhere?.FirstOrDefault(k => !Kind(k)) is { } nowhere) return $"Home.build.essentials[{i}].elsewhere: '{nowhere}' não existe em Rooms.kinds";
        }

        return null;
    }

    private static string? HaulError(HomeCatalog catalog, HomeHaul haul)
    {
        if (haul.Hands is null || haul.Delivery is null || haul.Vehicles is null || haul.Fleet is null || haul.Heft is null) return "Home.haul: precisa de hands, delivery, vehicles, fleet e heft";
        var hands = haul.Hands;
        if (!double.IsFinite(hands.MaxKg) || hands.MaxKg <= 0 || !double.IsFinite(hands.MaxLiters) || hands.MaxLiters <= 0 || hands.SlowPercent is < 0 or > 90 || hands.HelperFactor < 1 || !double.IsFinite(hands.LiftKg) || hands.LiftKg < 0) return "Home.haul.hands: {maxKg, maxLiters > 0, slowPercent 0 a 90, helperFactor >= 1, liftKg >= 0}";
        var d = haul.Delivery;
        if (d.Fee is < 0 or > 1_000_000 || d.PerKg is < 0 or > 1_000_000 || d.PrepMin < 0 || !double.IsFinite(d.Mps) || d.Mps <= 0) return "Home.haul.delivery: {fee, perKg (0 a 1000000), prepMin >= 0, mps > 0}";
        if (!double.IsFinite(haul.ReachM) || haul.ReachM <= 0 || haul.ReachM > 30) return "Home.haul.reachM: de 0 a 30 m";
        if (haul.ParkSearchCells is < 0 or > 12 || !double.IsFinite(haul.ParkMinOverlap) || haul.ParkMinOverlap is <= 0 or > 1) return "Home.haul.parkSearchCells (0 a 12) e parkMinOverlap (de 0 exclusivo a 1)";
        if (haul.CurbSearchCells is < 0 or > 32) return "Home.haul.curbSearchCells: de 0 (sem vaga na rua) a 32";
        for (int i = 0; i < haul.Vehicles.Count; i++)
        {
            var v = haul.Vehicles[i];
            if (string.IsNullOrWhiteSpace(v.Id) || haul.Vehicles.Count(x => x.Id == v.Id) > 1 || v.Name.Length is 0 or > 24 || v.TrunkKg <= 0 || v.TrunkLiters <= 0 || !double.IsFinite(v.Mps) || v.Mps <= 0 || v.Color.Length != 6 || !v.Color.All(Uri.IsHexDigit))
                return $"Home.haul.vehicles[{i}]: {{id único, name, trunkKg e trunkLiters > 0, mps > 0, color com 6 dígitos hexadecimais}}";
            if (v.SizeM is { } size && (size.Count != 3 || size.Any(m => !double.IsFinite(m) || m <= 0 || m > 20)))
                return $"Home.haul.vehicles[{i}].sizeM: [comprimento, largura, altura] em metros, de 0 a 20";
            if (v.Style is { } style && style.Any(kv => kv.Value.Length != 6 || !kv.Value.All(Uri.IsHexDigit)))
                return $"Home.haul.vehicles[{i}].style: cor de 6 dígitos hexadecimais por papel";
        }

        for (int i = 0; i < haul.Vehicles.Count; i++)
            if (VehicleLoader.Error(haul.Vehicles[i], $"Home.haul.vehicles[{i}]") is { } wrong) return wrong;
        if (haul.Pick is { } pick && VehicleLoader.Error(pick) is { } odd) return odd;
        if (haul.Crash is { } crash && VehicleLoader.Error(crash) is { } bad) return bad;

        if (haul.Choice is { } c && (c.WalkMaxMin is < 0 or > 240 || !double.IsFinite(c.IdleCoinsPerHour) || c.IdleCoinsPerHour < 0 || c.StayMin is < 0 or > 120 || c.WaitHours is < 0 or > 24 * 14))
            return "Home.haul.choice: {walkMaxMin 0 a 240, idleCoinsPerHour >= 0, stayMin 0 a 120, waitHours 0 a 336}";
        if (haul.Daily is { } day)
        {
            if (haul.Fleet.Count == 0) return "Home.haul.daily: a casa precisa de um carro em Home.haul.fleet";
            if (!double.IsFinite(day.MinWalkMin) || day.MinWalkMin is < 0 or > 240) return "Home.haul.daily.minWalkMin: de 0 a 240 minutos a pé";
            if (!double.IsFinite(day.ShortWalkMin) || day.ShortWalkMin < 0 || day.ShortWalkMin > day.MinWalkMin) return "Home.haul.daily.shortWalkMin: de 0 a minWalkMin";
            if (day.LoadUnits is < 1 or > 1000) return "Home.haul.daily.loadUnits: de 1 a 1000 unidades";
            if (!double.IsFinite(day.ParkMin) || day.ParkMin is < 0 or > 30) return "Home.haul.daily.parkMin: de 0 a 30 minutos";
            if (!double.IsFinite(day.StreetMps) || day.StreetMps is <= 0 or > 40) return "Home.haul.daily.streetMps: maior que 0, até 40 m/s";
            if (day.CallWalkMin is < 0 or > 240) return "Home.haul.daily.callWalkMin: de 0 a 240 minutos a pé";
            if (day.SlackMin is < 0 or > 240) return "Home.haul.daily.slackMin: de 0 a 240 minutos";
            if (day.MinAgeYears is < 0 or > 120) return "Home.haul.daily.minAgeYears: de 0 a 120";
        }

        for (int i = 0; i < haul.Fleet.Count; i++)
            if (haul.Vehicle(haul.Fleet[i]) is null) return $"Home.haul.fleet[{i}]: veículo '{haul.Fleet[i]}' não existe em Home.haul.vehicles nem no catálogo pronto (scenarios/catalog/vehicles.json)";
        for (int i = 0; i < catalog.Items.Count; i++)
            if (haul.HeftOf(catalog.Items[i].Object) is not { } heft || !double.IsFinite(heft.Kg) || heft.Kg <= 0 || !double.IsFinite(heft.Liters) || heft.Liters <= 0)
                return $"Home.haul.heft.{catalog.Items[i].Object}: o móvel precisa de peso (kg) e volume (litros) maiores que zero";
        return null;
    }

    private static Result<HomeCatalog?> Fail(string error) => Result<HomeCatalog?>.Fail(error);
}
