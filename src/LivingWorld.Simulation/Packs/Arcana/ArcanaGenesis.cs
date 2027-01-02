using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371 (ADR-0094): com <c>Arcana</c> ligado, o cenário ganha o mundo mágico inteiro antes de o mundo existir: terreno novo ao lado da cidade, a rua escondida, as escolas, o banco, o
/// conselho, a prisão, a estação com a plataforma e o trem, cada lugar com planta e móveis de uso. Função pura do texto e da semente do cenário; o que sai é um cenário comum. O que
/// existe e como se chama é dado (<c>scenarios/catalog/arcana.json</c>): aqui só se escolhe, se vira e se encaixa.</summary>
public static partial class ArcanaGenesis
{
    private const string Catalog = "arcana";

    /// <summary>O cenário com o mundo mágico dentro; o mesmo texto, byte a byte, se ele não está ligado.</summary>
    public static Result<string> Expand(string json)
    {
        if (!json.Contains($"\"{ArcanaPackBlock.Key}\"", StringComparison.Ordinal) || JsonNode.Parse(json) is not JsonObject root) return Result<string>.Ok(json);
        if (root[ArcanaPackBlock.Key] is JsonObject off && (off["Enabled"] is null || (off["Enabled"] is JsonValue on && on.TryGetValue(out bool lit) && !lit)))
        {
            root.Remove(ArcanaPackBlock.Key); // desligada: o que ficou editado não pode impedir um mundo sem magia de nascer
            return Result<string>.Ok(root.ToJsonString());
        }
        var read = ArcanaEdits.Read(root[ArcanaPackBlock.Key]);
        if (!read.IsSuccess) return Result<string>.Fail(read.Error!);
        root.Remove(ArcanaPackBlock.Key); // uma vez só: o que sai já é o mundo pronto
        if (!read.Value!.Enabled) return Result<string>.Ok(root.ToJsonString()); // sem o bloco: «Arcana» era só o nome de alguma coisa do cenário
        if (root["Extraordinary"]?["Study"] is not JsonObject study) return Result<string>.Fail($"{ArcanaPackBlock.Key}.Enabled: o mundo mágico precisa do bloco Extraordinary.Study (os feitiços, as turmas e as escolas)");
        var extended = HomeLifeLoader.Extend(root);
        if (!extended.IsSuccess) return Result<string>.Fail(extended.Error!);
        var recipe = Recipe();
        var map = MapScenarioLoader.Load(root.ToJsonString());
        if (!map.IsSuccess) return Result<string>.Fail(map.Error!);
        var draw = new Draw(map.Value!.Seed);
        var places = Choose(recipe, draw, read.Value.Shops);
        if (!read.Value.Own) Renumber(root, recipe, places);
        if (!read.Value.Own && Clash(root, places) is { } clash) return Result<string>.Fail(clash);
        var layout = root["Relief"] is null ? Annex(root, map.Value, recipe, places, draw.Flag()) : Scatter(root, map.Value, recipe, places);
        if (layout is null) return Result<string>.Fail($"{ArcanaPackBlock.Key}.Enabled: não há chão plano livre fora da vila para todos os lugares; use um mapa maior ou com menos relevo");
        Settle(root, map.Value);
        Build(root, study, recipe, layout, draw, read.Value);
        return Result<string>.Ok(root.ToJsonString());
    }

    internal static JsonObject Recipe() => HomeLifeLoader.Embedded(Catalog)?[ArcanaPackBlock.Key]?.AsObject() ?? throw new InvalidOperationException($"catálogo {Catalog} ausente");

    private static bool IsLate(JsonNode? entry) => entry!["late"]?.GetValue<bool>() == true;
    internal static bool IsExtra(JsonNode? place) => place!["extra"]?.GetValue<bool>() == true;

    /// <summary>Os sorteios deste mundo: um fluxo próprio da semente, para não deslocar nenhum outro.</summary>
    private sealed class Draw(ulong seed)
    {
        private readonly WorldRng _rng = new(seed ^ 0xA2CA_7A13_71D0_0D1EUL);
        private Draw? _late;

        /// <summary>O fluxo do que entrou depois na receita (<c>late</c>): o mundo de uma semente conserva os nomes e o feitio que já tinha.</summary>
        public Draw Late => _late ??= new Draw(seed ^ 0x3C6E_F372_FE94_F82BUL);

        public int Next(int count) => Math.Min(count - 1, (int)(_rng.NextDouble() * count));
        public bool Flag() => _rng.NextDouble() < 0.5;
        public string Text(JsonNode? bank) => bank!.AsArray()[Next(bank.AsArray().Count)]!.GetValue<string>();

        public List<T> Shuffled<T>(IEnumerable<T> items)
        {
            var list = items.ToList();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }

            return list;
        }
    }

    /// <summary>Um lugar já escolhido: o papel na receita, o canto dele no terreno novo e o tamanho.</summary>
    private sealed record Place(JsonObject Rule, string Role, int Type, int X, int Y, int Turn, int Width, int Depth, int Floors);

    /// <summary>Todo papel obrigatório da receita, mais alguns dos opcionais; a ordem das lojas na rua e o tamanho de cada prédio são deste mundo.</summary>
    private static List<Place> Choose(JsonObject recipe, Draw draw, IReadOnlyList<string> wanted)
    {
        var all = recipe["Places"]!.AsArray().Select(p => p!.AsObject()).ToList();
        var extras = draw.Shuffled(all.Where(IsExtra)).DistinctBy(p => (Int(p["at"]!, 0), Int(p["at"]!, 1))).Take(Int(recipe, "Extras")).ToHashSet();
        foreach (var shop in all.Where(p => IsExtra(p) && wanted.Contains(Text(p["role"]))))
        {
            extras.RemoveWhere(e => Int(e["at"]!, 0) == Int(shop["at"]!, 0) && Int(e["at"]!, 1) == Int(shop["at"]!, 1)); // a pedida toma o lugar da sorteada
            extras.Add(shop);
        }
        var places = all.Where(p => !IsExtra(p) || extras.Contains(p)).Select(p =>
        {
            int cut = IsLate(p) ? 0 : draw.Next(2), width = Math.Max(5, Int(p["shape"]!, 0) - cut), depth = Int(p["shape"]!, 1);
            return new Place(p, Text(p["role"]), Int(p, "type"), Int(p["at"]!, 0), Int(p["at"]!, 1), Int(p, "turn"), width, depth, Int(p["shape"]!, 2));
        }).ToList();
        var street = Area(recipe["Hidden"]!.AsArray().First(h => Text(h!["Key"]) == "street")!);
        foreach (int turn in new[] { 0, 180 })
        {
            // cada calçada é uma fila: as lojas trocam de lugar, encostadas à testada
            var row = draw.Shuffled(places.Where(p => p.Turn == turn && street.Contains(p.X, p.Y)));
            if (row.Count == 0) continue;
            int front = row.Max(p => turn == 0 ? p.Y + p.Depth : -p.Y), x = street.X + 1, slack = street.Width - 2 - row.Sum(p => p.Width);
            for (int i = 0; i < row.Count; i++)
            {
                int gap = i == 0 ? 0 : Math.Min(1 + draw.Next(3), Math.Max(1, slack / Math.Max(1, row.Count - 1)));
                x += gap;
                places[places.IndexOf(row[i])] = row[i] with { X = x, Y = turn == 0 ? front - row[i].Depth : -front };
                x += row[i].Width;
            }
        }

        return places;
    }

    /// <summary>A loja sorteada cujo número o cenário já usa ganha um livre: nada no pacote a chama pelo número, e sem isto só algumas sementes abririam o mundo. Os lugares obrigatórios
    /// são chamados pelo número (escola, banco, oficina de varinhas), e deles quem cuida é <see cref="Clash"/>.</summary>
    private static void Renumber(JsonObject root, JsonObject recipe, List<Place> places)
    {
        var labels = root["Descriptors"];
        IEnumerable<int> Used(JsonNode? list, string field) => (list as JsonArray ?? []).OfType<JsonObject>().Select(e => Int(e, field));
        var scenario = Used(labels?["LocationType"], "Id").Concat(Used(labels?["BuildingType"], "Id")).Concat(Used(root["Workplaces"], "LocationTypeId")).Concat(Used(root["Buildings"], "BuildingTypeId")).ToHashSet();
        var taken = scenario.Concat(Used(recipe["Places"], "type")).Concat(Used(root["Careers"]?["careers"], "employerType")).Concat((root["LocationTypeIds"] as JsonArray ?? []).Select(n => Number(n) ?? 0)).ToHashSet();
        for (int i = 0; i < places.Count; i++)
        {
            if (!IsExtra(places[i].Rule) || !scenario.Contains(places[i].Type)) continue;
            int free = taken.Max() + 1;
            taken.Add(free);
            places[i] = places[i] with { Type = free };
        }
    }

    /// <summary>O número de tipo de lugar que a receita usa e que o cenário já deu a outra coisa: trocar o sentido dele estragaria os prédios do cenário.</summary>
    private static string? Clash(JsonObject root, IReadOnlyList<Place> places)
    {
        var labels = root["Descriptors"]?["LocationType"] as JsonArray ?? [];
        var works = root["Workplaces"] as JsonArray ?? [];
        foreach (var place in places)
        {
            var label = labels.FirstOrDefault(d => d?["Name"] is not null && Int(d, "Id") == place.Type);
            if (label is not null || works.Any(w => Int(w!, "LocationTypeId") == place.Type))
                return $"{ArcanaPackBlock.Key}.Enabled: o tipo de lugar {place.Type}{(label is null ? "" : $" («{Text(label["Name"])}»)")} já é do cenário, e o mundo mágico precisa dele; dê outro número ao seu";
        }

        return null;
    }

    private readonly record struct Rect(int X, int Y, int Width, int Height)
    {
        public bool Contains(int x, int y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
    }

    /// <summary>O mundo mágico já no mapa, em células dele: os lugares, o que cada nome de área esconde, as duas paradas e as pontas do trilho.</summary>
    private sealed record Layout(IReadOnlyList<Place> Places, IReadOnlyList<(string Key, Rect At)> Hidden, (int X, int Y) From, (int X, int Y) To, (int X, int Y) Start, (int X, int Y) End, IReadOnlyList<Rect> Water)
    {
        /// <summary>O chão das feras, e as casas de quem só vive aqui.</summary>
        public Rect? Reserve { get; init; }
        public (int X, int Y)? Meet { get; init; } // o largo da vila escondida
        public IReadOnlyList<Place> Homes { get; init; } = [];
    }

    /// <summary>As casas da vila escondida, ainda nas células da receita.</summary>
    private static IEnumerable<Place> Cottages(JsonObject recipe) => recipe["Hamlet"] is not JsonObject hamlet ? [] : hamlet["Homes"]!.AsArray().Select((h, i) =>
        new Place(hamlet, "home", -1 - i, Int(h!, 0), Int(h!, 1), Int(h!, 2), hamlet["Plan"]!["Floors"]![0]!["Rows"]![0]!.GetValue<string>().Length, hamlet["Plan"]!["Floors"]![0]!["Rows"]!.AsArray().Count, 1));

    private static Rect Area(JsonNode node) => new(Int(node, "X"), Int(node, "Y"), Int(node, "Width"), Int(node, "Height"));

    /// <summary>Abre o terreno: o mapa cresce para o leste, de pé ou de cabeça para baixo, sem mudar uma célula do que já havia. A plataforma fica do lado da cidade e a escola no fundo.</summary>
    private static Layout Annex(JsonObject root, WorldMap map, JsonObject recipe, IReadOnlyList<Place> places, bool flipped)
    {
        int width = Int(recipe, "Width"), tall = Math.Max(map.Height, Int(recipe, "Height"));
        int Top(int y, int high) => flipped ? Int(recipe, "Height") - y - high : y;
        Rect At(Rect r) => new(map.Width + r.X, Top(r.Y, r.Height), r.Width, r.Height);
        (int, int) Point(string field, int index = 0) => (map.Width + Int(recipe["Line"]![field]!, index), Top(Int(recipe["Line"]![field]!, index + 1), 1));
        int land = (root["TerrainIds"] as JsonArray)?.Any(i => Number(i) == Int(recipe, "Ground")) == true ? Int(recipe, "Ground") : Commonest(map.Cells.Select(c => c.Terrain.Id)), biome = Commonest(map.Cells.Select(c => c.Biome.Id));
        var water = recipe["Water"]!.AsArray().Select(w => At(new Rect(Int(w!, 0), Int(w!, 1), Int(w!, 2), Int(w!, 3)))).ToList();
        var cells = new JsonArray();
        for (int y = 0; y < tall; y++)
            for (int x = 0; x < map.Width + width; x++)
            {
                bool known = map.TryGetCell(new CellCoord(x, y), out var old);
                var cell = new JsonObject { ["X"] = x, ["Y"] = y, ["Terrain"] = known ? old.Terrain.Id : land, ["Biome"] = known ? old.Biome.Id : biome, ["Altitude"] = known ? old.Altitude : 0 };
                if (known ? old.HasWater : water.Exists(w => w.Contains(x, y))) cell["Water"] = true;
                if (known && old.Resources.Count > 0) cell["Resources"] = new JsonArray([.. old.Resources.Select(r => (JsonNode)r.Id)]);
                cells.Add(cell);
            }

        (root["Cells"], root["Width"], root["Height"]) = (cells, map.Width + width, tall);
        // o que se abre aqui é em metros: no mapa esquemático, em que cada célula custa horas, ninguém chegaria ao trabalho nem à escola
        double pace = recipe["CellHours"]?.GetValue<double>() ?? 0;
        if (pace > 0 && map.Cost.Base > pace * 100)
        {
            var cost = Child(root, "CostWeights", () => new JsonObject());
            (cost["Base"], cost["AltitudeWeight"]) = (pace, pace);
        }

        return new Layout([.. places.Select(p => p with { X = map.Width + p.X, Y = Top(p.Y, p.Depth), Turn = flipped ? 180 - p.Turn : p.Turn })], [.. recipe["Hidden"]!.AsArray().Select(h => (Text(h!["Key"]), At(Area(h))))],
            Point("From"), Point("To"), Point("Track"), Point("Track", 2), water)
        {
            Reserve = recipe["Beasts"] is null ? null : At(Area(recipe["Hidden"]!.AsArray().First(h => Text(h!["Key"]) == "reserve")!)),
            Meet = recipe["Hamlet"]?["Meet"] is { } meet ? (map.Width + Int(meet, 0), Top(Int(meet, 1), 1)) : null,
            Homes = [.. Cottages(recipe).Select(p => p with { X = map.Width + p.X, Y = Top(p.Y, p.Depth), Turn = flipped ? 180 - p.Turn : p.Turn })],
        };

        static int Commonest(IEnumerable<int> ids) => ids.GroupBy(id => id).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
    }

    private const int Yard = 2;

    /// <summary>No relevo contínuo o mapa não cresce (a serra é uma conta só): cada lugar se esconde sozinho num canto da serra, no chão de obra inteiro mais perto da cidade, os maiores primeiro.</summary>
    private static Layout? Scatter(JsonObject root, WorldMap map, JsonObject recipe, IReadOnlyList<Place> places)
    {
        int apart = Int(recipe, "TownCells");
        var bad = new int[map.Width + 1, map.Height + 1]; // a soma, do canto até cada célula, das que não dão obra: um prédio inteiro se confere em quatro leituras
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                bad[x + 1, y + 1] = bad[x, y + 1] + bad[x + 1, y] - bad[x, y] + (map.TryGetCell(new CellCoord(x, y), out var cell) && map.IsBuildable(cell) ? 0 : 1);
        var town = map.Settlements.Count > 0 ? map.Settlements[0].Cell : new CellCoord(Int(root, "VillageX"), Int(root, "VillageY"));
        var near = map.Cells.Select(c => c.Coord).OrderBy(c => Math.Max(Math.Abs(c.X - town.X), Math.Abs(c.Y - town.Y))).ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
        var done = new List<Place>();
        foreach (var place in places.OrderByDescending(p => p.Width * p.Depth).ThenBy(p => p.Type))
        {
            Place? found = null;
            // serra apertada: antes de desistir, aceita chegar mais perto da vila, até a metade da distância
            for (apart = Int(recipe, "TownCells"); found is null && apart >= Int(recipe, "TownCells") / 2; apart -= 3)
                for (int cut = 0; found is null && Math.Min(place.Width, place.Depth) - cut >= 5; cut++)
                    found = near.Select(c => place with { X = c.X, Y = c.Y, Width = place.Width - cut, Depth = place.Depth - cut }).FirstOrDefault(Clear);
            if (found is null) return null;
            done.Add(found);
        }

        var areas = recipe["Hidden"]!.AsArray().Select(h => (Key: Text(h!["Key"]), At: Area(h))).ToList();
        var hidden = places.Select(p => (areas.Find(a => a.At.Contains(p.X, p.Y)).Key, Of(p.Type))).Where(h => h.Key is not null).Select(h => (h.Key, Around(h.Item2))).ToList();
        Place station = Of(places.First(p => p.Role == "station").Type), school = Of(places.First(p => p.Role == "school").Type);
        (int X, int Y) from = Door(station), to = Door(school);
        // da segunda fileira em diante: a soleira da estação é de todos
        hidden.Add(("platform", station.Turn == 0 ? new Rect(from.X - 1, from.Y, 3, 2) : new Rect(from.X - 1, Math.Max(0, from.Y - 1), 3, Math.Min(2, from.Y + 1))));
        var homes = new List<Place>();
        foreach (var cottage in Cottages(recipe))
        {
            if (near.Select(c => cottage with { X = c.X, Y = c.Y, Turn = 0 }).FirstOrDefault(Clear) is not { } lot) break; // serra sem canto livre: a vila escondida é menor
            done.Add(lot);
            homes.Add(lot);
            hidden.Add(("hamlet", Around(lot)));
        }

        var reserve = Wild(recipe, near, map.Width, map.Height, r => bad[r.X + r.Width, r.Y + r.Height] - bad[r.X, r.Y + r.Height] - bad[r.X + r.Width, r.Y] + bad[r.X, r.Y],
            r => (r.X > town.X + apart || r.X + r.Width < town.X - apart || r.Y > town.Y + apart || r.Y + r.Height < town.Y - apart)
                && done.TrueForAll(o => r.X >= o.X + o.Width + Yard || o.X >= r.X + r.Width + Yard || r.Y >= o.Y + o.Depth + Yard || o.Y >= r.Y + r.Height + Yard));
        if (reserve is { } wild) hidden.Add(("reserve", wild));
        return new Layout([.. places.Select(p => Of(p.Type))], hidden, from, to, from, to, []) { Reserve = reserve, Homes = homes };

        Place Of(int type) => done.Find(d => d.Type == type)!;
        static Rect Around(Place p) => new(Math.Max(0, p.X - Yard), Math.Max(0, p.Y - Yard), p.Width + 2 * Yard, p.Depth + 2 * Yard);
        static (int X, int Y) Door(Place p) => (p.X + p.Width / 2, p.Turn == 0 ? p.Y + p.Depth + 1 : Math.Max(0, p.Y - 2));
        bool Clear(Place p)
        {
            var yard = Around(p);
            int right = yard.X + yard.Width, low = yard.Y + yard.Height;
            return right <= map.Width && low <= map.Height && bad[right, low] - bad[yard.X, low] - bad[right, yard.Y] + bad[yard.X, yard.Y] == 0
                && (p.X > town.X + apart || p.X + p.Width < town.X - apart || p.Y > town.Y + apart || p.Y + p.Depth < town.Y - apart)
                && done.TrueForAll(o => p.X >= o.X + o.Width + 2 * Yard || o.X >= p.X + p.Width + 2 * Yard || p.Y >= o.Y + o.Depth + 2 * Yard || o.Y >= p.Y + p.Depth + 2 * Yard);
        }
    }

    /// <summary>Prédio precisa de uma cidade dona: o cenário sem nenhuma ganha a da vila dele.</summary>
    private static void Settle(JsonObject root, WorldMap map)
    {
        if (root["Cities"] is JsonArray { Count: > 0 }) return;
        var anchor = map.Settlements.Count > 0 ? map.Settlements[0] : null;
        root["Cities"] = new JsonArray(new JsonObject
        {
            ["Name"] = anchor?.Name ?? "Vila",
            ["X"] = anchor?.Cell.X ?? Int(root, "VillageX"),
            ["Y"] = anchor?.Cell.Y ?? Int(root, "VillageY"),
            ["FoundedAtTick"] = 0,
            ["Treasury"] = 0,
            ["AggregatePool"] = new JsonObject { ["Count"] = 0, ["WealthSum"] = 0, ["HealthSum"] = 0 },
        });
    }

    private static int Int(JsonNode node, string field) => node[field] is { } value ? Number(value) ?? 0 : 0;
    private static int Int(JsonNode node, int index) => Number(node.AsArray()[index]) ?? 0;
    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue(out int n) ? n : null;
    private static string Text(JsonNode? node) => node!.GetValue<string>();
}
