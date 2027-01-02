using System.Text.Json.Nodes;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Api.Periods;

/// <summary>UX pass 3 (feedback do usuário: "permitir usar algum dos templates que temos" no
/// wizard de criar mundo) — o repositório de períodos (`IPeriodTemplateRepository`) começa
/// vazio em todo processo novo (sqlite `:memory:`), então "os templates que temos" não existiam
/// de fato até este seeder rodar. Semeia 3 variações do mesmo cenário válido (mesmo shape testado
/// em `ScenarioLoaderV2Tests.FullValidRoot`), só variando tamanho de mapa/população — idempotente
/// (não sobrescreve se o operador já registrou algo com esses ids via <c>POST /periods</c>).
/// AD-175: cada preset declara o bloco <c>Presentation</c> (nome, época, descrição e tecnologia de partida do cartão do
/// menu). Um preset gravado por este seeder antes disso (mesma fonte, sem o bloco) ganha uma versão nova com o payload
/// gravado intacto mais o bloco — nada que o motor lê muda, e o cadastro de um operador (outra fonte) nunca é tocado.</summary>
public static class DefaultPeriodSeeder
{
    private sealed record Preset(string Id, string Name, int Width, int Height, ulong Seed, int InitialPopulation, string CardName, string Description);

    /// <summary>Os três presets são a mesma época em três tamanhos: o cartão diz isso, sem prometer outra época.</summary>
    private const string Era = "Aldeia agrícola";
    private const string Technology = "Ferramentas de mão e fogo. O resto os moradores inventam com o tempo.";
    private const string FormerEra = "Aldeias agrícolas, antes da indústria"; // o cartão de antes da #1435

    private static readonly Preset[] Presets =
    [
        new("vila-pequena", "Vila pequena", Width: 10, Height: 10, Seed: 1, InitialPopulation: 40, "Vila",
            "Uma vila de lavradores com uma ferraria. Dá para conhecer cada morador pelo nome."),
        new("cidade-media", "Cidade média", Width: 20, Height: 20, Seed: 2, InitialPopulation: 150, "Cidade",
            "Uma cidade cercada de lavouras, com ferraria e gente na rua. Viva como um morador qualquer ou só observe."),
        new("grande-metropole", "Grande metrópole", Width: 32, Height: 32, Seed: 3, InitialPopulation: 400, "Metrópole",
            "O maior lugar para começar, com gente por todo lado. Siga muitas vidas ao mesmo tempo. Pede um computador melhor."),
    ];

    /// <summary>#1435: os cartões que os presets tinham antes, por id. Quem ainda os tem gravados ganha os textos novos.</summary>
    private static readonly Dictionary<string, (string Name, string Era, string Description)[]> FormerCards = new()
    {
        ["vila-pequena"] = [("Vila pequena", FormerEra, "Poucas famílias num vale tranquilo. Dá para conhecer cada pessoa pelo nome.")],
        ["cidade-media"] = [("Vila", FormerEra, "Lavradores e artesãos lado a lado: vizinhos, ofícios e conversa."),
            ("Cidade", Era, "Uma cidade com várias lavouras e duas ferrarias. Dá para viver como um morador qualquer ou só observar.")],
        ["grande-metropole"] = [("Cidade", FormerEra, "Centenas de vidas ao mesmo tempo, para quem gosta de observar multidões."),
            ("Metrópole", Era, "O maior lugar para começar, com centenas de moradores. Dá para seguir muitas vidas ao mesmo tempo, e pede um computador melhor.")],
    };

    /// <summary>Ids dos períodos do menu, na ordem do cartão.</summary>
    public static IReadOnlyList<string> PresetIds { get; } = Presets.Select(p => p.Id).ToList();

    /// <summary>AD-179: o payload que o seeder grava para o período, sem banco (testes de cenário e diagnóstico).</summary>
    public static string PayloadFor(string periodId) =>
        BuildPayload(Presets.FirstOrDefault(p => p.Id == periodId) ?? throw new ArgumentException($"período desconhecido: {periodId}", nameof(periodId)));

    /// <summary>#252: períodos do menu que são só um arquivo de dados (<c>scenarios/periods/*.json</c>, embutido no assembly): id do período e do
    /// arquivo. O motor não sabe de nenhum; o conteúdo (casal, casa, móveis) é todo do arquivo. #812: achados sozinhos, em ordem de id: entra no menu
    /// o arquivo que tem um nome para mostrar (<c>Presentation.Name</c>); sem nome é cenário de exemplo.</summary>
    public static IReadOnlyList<string> DataPeriodIds { get; } = InMenu(Embedded());

    /// <summary>Quais arquivos de período vão para o menu, e em que ordem.</summary>
    public static IReadOnlyList<string> InMenu(IEnumerable<(string Id, string Json)> files) =>
        [.. files.Where(f => MenuName(f.Json) is { Error: null, Name.Length: > 0 }).Select(f => f.Id).Order(StringComparer.Ordinal)];

    /// <summary>O nome que o arquivo dá ao período (vazio: cenário de exemplo), ou por que o arquivo não se lê. Nunca lança: um arquivo ruim não derruba o servidor.</summary>
    private static (string Name, string? Error) MenuName(string json)
    {
        try
        {
            return (PeriodCards.NameOf("", "", json), null);
        }
        catch (Exception e) when (e is not OutOfMemoryException) // cortado, de outro tipo, com chave repetida
        {
            return ("", e.Message);
        }
    }

    /// <summary>Por que o arquivo não serve de período, ou nulo. Vale sozinho ou, se não, com os pacotes que pede. O que vale sozinho e pede um
    /// pacote que falta fica no menu: a prévia diz qual falta.</summary>
    private static string? Wrong(string json, LivingWorld.Api.Packs.PackLibrary? packs)
    {
        try
        {
            var asked = LivingWorld.Simulation.Packs.PeriodPacks.Split(json);
            if (!asked.IsSuccess) return asked.Error;
            var alone = PeriodDefinitionValidator.Validate(asked.Value.Json);
            if (alone.IsSuccess) return null;
            if (asked.Value.Ids.Count == 0 || packs is null) return alone.Error;
            var opened = packs.Open(json);
            return opened.IsSuccess ? PeriodDefinitionValidator.Validate(opened.Value!).Error : opened.Error;
        }
        catch (Exception e) when (e is not OutOfMemoryException) // alguns loaders lançam em vez de devolver erro
        {
            return e.Message;
        }
    }

    private const string ResourcePrefix = "period.", ResourceSuffix = ".json";

    private static IEnumerable<(string Id, string Json)> Embedded() => EmbeddedIds().Select(id => (id, DataPayloadFor(id)!));

    private static IEnumerable<string> EmbeddedIds() => typeof(DefaultPeriodSeeder).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(ResourceSuffix, StringComparison.Ordinal))
        .Select(n => n[ResourcePrefix.Length..^ResourceSuffix.Length]);

    /// <summary>O payload do período de dados (o arquivo embutido), ou nulo se o id não é um deles.</summary>
    public static string? DataPayloadFor(string periodId)
    {
        using var stream = typeof(DefaultPeriodSeeder).Assembly.GetManifestResourceStream($"{ResourcePrefix}{periodId}{ResourceSuffix}");
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>A fonte de um período gravado por aqui. É o arquivo, não o nome da tela: trocar o <c>Presentation.Name</c> não solta quem já jogou da versão nova.</summary>
    private static string SourceOf(string id) => $"scenarios/periods/{id}.json";

    /// <summary>Gravado por este seeder, e não por um operador. Antes da #812 a fonte era o nome do único período de dados que havia.</summary>
    private static bool IsOurs(PeriodTemplateRecord stored) =>
        stored.Source == SourceOf(stored.PeriodId) || stored is { PeriodId: "sandbox-casal", Source: "Sandbox: casal" };

    /// <summary>Grava os períodos de <paramref name="files"/> que têm nome para o menu. O que não se lê ou não vale fica de fora com o motivo no log, e os outros seguem.</summary>
    public static void SeedDataPeriods(IPeriodTemplateRepository repository, IEnumerable<(string Id, string Json)> files, LivingWorld.Api.Packs.PackLibrary? packs = null, ILogger? log = null)
    {
        foreach (var (id, payload) in files.OrderBy(f => f.Id, StringComparer.Ordinal))
        {
            var (name, error) = MenuName(payload);
            if (error is null && name.Length == 0) continue; // cenário de exemplo
            if ((error ?? Wrong(payload, packs)) is { } reason)
            {
                log?.LogError("Período {Id} fora do menu: scenarios/periods/{Id}.json não vale: {Reason}", id, id, reason);
                continue;
            }

            if (PeriodCards.UnknownMenu(payload) is { } place)
                log?.LogWarning("Período {Id}: Presentation.Menu '{Menu}' não existe (use {Career} ou {Hidden}); ele fica no Mundo livre", id, place, PeriodCards.Career, PeriodCards.Hidden);
            var latest = repository.FindLatestVersion(id);
            if (latest is null) Save(repository, id, SourceOf(id), 1, payload);
            else if (IsOurs(latest) && latest.PayloadJson != payload) Save(repository, id, SourceOf(id), latest.Version + 1, payload); // o arquivo mudou
        }
    }

    public static void SeedIfEmpty(IPeriodTemplateRepository repository, LivingWorld.Api.Packs.PackLibrary? packs = null, ILogger? log = null)
    {
        SeedDataPeriods(repository, Embedded(), packs, log);
        foreach (var preset in Presets)
        {
            var latest = repository.FindLatestVersion(preset.Id);
            if (latest is null)
            {
                Save(repository, preset, 1, BuildPayload(preset));
                continue;
            }
            if (latest.Source != preset.Name) continue; // cadastro do operador: nunca tocado
            var stored = JsonNode.Parse(latest.PayloadJson)?.AsObject();
            if (stored is null) continue;
            // AD-179: o preset gravado como fixture (economia desligada) vira o mundo completo, numa versão nova
            if (stored["EconomyEnabled"] is JsonValue economy && economy.TryGetValue<bool>(out bool on) && !on)
            {
                Save(repository, preset, latest.Version + 1, BuildPayload(preset));
                continue;
            }
            // AD-190: o clima gravado sem o desvio do ano de safra (faixa uniforme) ganha o do cenário de código
            bool oldClimate = stored["Climate"] is JsonObject climate && !climate.ContainsKey("StdDevMilli");
            // AD-197o2: o mundo gravado na escala antiga (0,05 h por célula) vai para a de metros (versão nova)
            bool oldScale = stored["CostWeights"] is JsonObject cost && cost["Base"] is JsonValue baseCost
                && baseCost.TryGetValue<double>(out double b) && Math.Abs(b - 0.05) < 1e-9;
            if (oldScale)
                stored["CostWeights"] = BuildPayloadNode(preset)["CostWeights"]!.DeepClone();
            // #282: o mundo gravado com a tabela global de horas (RoutineSlots) ganha o ritmo pessoal (versão nova)
            bool oldRoutine = stored.ContainsKey("RoutineSlots") && !stored.ContainsKey("Rhythm");
            if (oldRoutine)
            {
                stored.Remove("RoutineSlots");
                stored["Rhythm"] = RhythmOf();
            }
            // #594 (AD-403): o ritmo gravado sem a rua perto de casa (Outdoors) ganha a do dado (versão nova); o resto do ritmo fica como estava
            bool indoors = stored["Rhythm"] is JsonObject storedRhythm && !storedRhythm.ContainsKey("Outdoors");
            if (indoors)
                ((JsonObject)stored["Rhythm"]!)["Outdoors"] = RhythmOf()["Outdoors"]!.DeepClone();
            // #149: idem o calendário social e o turno que segue a luz (o turno só se é o do código, sem mudança)
            bool ordinary = stored["Rhythm"] is JsonObject plainRhythm && !plainRhythm.ContainsKey("Calendar");
            if (ordinary)
            {
                var (mine, code) = ((JsonObject)stored["Rhythm"]!, RhythmOf());
                mine["Calendar"] = code["Calendar"]!.DeepClone();
                var before = (JsonArray)code["Shifts"]!.DeepClone();
                foreach (var shift in before) shift!.AsObject().Remove("Season");
                if (JsonNode.DeepEquals(mine["Shifts"], before)) mine["Shifts"] = code["Shifts"]!.DeepClone();
            }
            // #606: o ritmo gravado em que a cama não olha a luz ganha a do dado (versão nova)
            bool blindToLight = stored["Rhythm"] is JsonObject litRhythm && !litRhythm.ContainsKey("Light");
            if (blindToLight)
                ((JsonObject)stored["Rhythm"]!)["Light"] = RhythmOf()["Light"]!.DeepClone();
            // #225: o preset gravado sem o nome dos locais de trabalho ganha "Lavoura" e "Ferraria" (versão nova)
            bool unnamedPlaces = stored["Descriptors"] is JsonObject known && !known.ContainsKey("LocationType");
            if (unnamedPlaces)
                ((JsonObject)stored["Descriptors"]!)["LocationType"] = LocationTypesOf();
            // #251: o preset gravado com duas famílias por casa ganha a casa de uma família só (versão nova)
            bool sharedHouses = !stored.ContainsKey("CityLayout");
            if (sharedHouses)
                stored["CityLayout"] = CityLayoutOf(); // e os cômodos e a mobília da casa de família do catálogo padrão de agora (sala, cozinha e quarto no térreo), logo abaixo
            // #195: o preset gravado sem o incômodo da ferraria ganha o do dado (versão nova); o traçado que alguém editou fica como está
            bool quietForge = !sharedHouses && UneditedButForTheForge(stored["CityLayout"]);
            if (quietForge) stored["CityLayout"] = CityLayoutOf();
            // #516: o preset gravado com uma cama para a família inteira ganha a cama de cada um e a mobília do quarto de cima (versão nova)
            // só se a mobília gravada for a do código de antes: o catálogo que alguém editou fica como está
            bool oneBed = !stored.ContainsKey(FamilyBedsKey) && UneditedButForTheBeds(stored);
            // #182: o preset com a cama de cada um, sem o descanso de quem dorme no chão, ganha o do dado (versão nova); o que alguém editou fica
            bool softFloor = !oneBed && UneditedButForTheFloor(stored);
            if (sharedHouses || oneBed || softFloor)
            {
                foreach (var key in new[] { "objectsFormat", "Objects", "Furnishings", "Rooms", FamilyBedsKey }) stored.Remove(key);
                LivingWorld.Simulation.Objects.DefaultObjects.AddTo(stored);
            }
            // #534: o preset gravado sem o ofício da mulher ganha "Lavradora" e "Artesã" do dado (versão nova); #646 (AD-414): idem o traje
            // do ofício (Outfit). Só quando o preset do código tem o campo e o gravado não: um ofício sem ele no código não gera versão nova
            // a cada partida.
            var codeTrades = BuildPayloadNode(preset)["Dynamics"]?["ProfessionBiases"] as JsonArray;
            bool maleTrades = stored["Dynamics"] is JsonObject && stored["Dynamics"]?["ProfessionBiases"] is JsonArray trades && codeTrades is not null
                && trades.OfType<JsonObject>().Any(t => codeTrades.OfType<JsonObject>().Any(c => (int?)c["ProfessionId"] == (int?)t["ProfessionId"]
                    && new[] { "NameFemale", "Outfit" }.Any(field => c.ContainsKey(field) && !t.ContainsKey(field))));
            if (maleTrades)
                ((JsonObject)stored["Dynamics"]!)["ProfessionBiases"] = HasHealer(stored) ? codeTrades!.DeepClone() : Without(codeTrades!, "ProfessionId", Healer); // o curandeiro que falta entra abaixo, com o ritual
            // #189: o preset gravado sem a casa aquecida ganha o bloco, o ofício e os nomes (versão nova); o que já estava gravado não muda
            bool coldHouses = !stored.ContainsKey("Hearth");
            if (coldHouses) WarmTheHouses(stored, BuildPayloadNode(preset));
            // #167: o preset gravado sem a mata, sem a decisão do celeiro ou sem o relento no contágio ganha os blocos e o nome da carne (versão nova)
            bool tame = !stored.ContainsKey("Wildlife");
            if (tame)
            {
                stored["Wildlife"] = On();
                stored["Granary"] = On();
                if (stored["Climate"] is JsonObject sky && sky["Weather"] is JsonObject weather)
                    foreach (var (key, value) in BodyInWinter) if (!weather.ContainsKey(key)) weather[key] = value;
                if (stored["Descriptors"] is JsonObject names && names["Resource"] is JsonArray goods && !goods.OfType<JsonObject>().Any(g => (int?)g["Id"] == Meat))
                    goods.Add(MeatName());
            }
            // #147: o preset gravado só com as quatro necessidades ganha o catálogo; #148: o gravado sem as aspirações ganha as do dado (versão nova)
            bool bodyOnly = !stored.ContainsKey(LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.Block);
            LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.AddTo(stored);
            if (coldHouses) LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.FeelTheCold(stored);
            bool noAspirations = !stored.ContainsKey(LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.Block);
            LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.AddTo(stored);
            // #1435: o cartão gravado com os textos de antes ganha os de hoje (versão nova); o que alguém escreveu fica
            bool oldCard = FormerCards[preset.Id].Any(c => JsonNode.DeepEquals(stored["Presentation"], CardOf(c.Name, c.Era, c.Description)));
            if (oldCard) stored["Presentation"] = PresentationOf(preset);
            bool incomplete = oldCard || !stored.ContainsKey("Presentation") || !stored.ContainsKey("Climate") || oldClimate || !stored.ContainsKey("Descriptors") || !stored.ContainsKey("StartHour");
            incomplete |= bodyOnly || noAspirations || ordinary;
            if (!stored.ContainsKey("StartHour")) stored["StartHour"] = StartOfDay; // #225: o preset gravado antes começava à meia-noite (versão nova)
            if (!stored.ContainsKey("Presentation")) stored["Presentation"] = PresentationOf(preset);
            if (!stored.ContainsKey("Descriptors")) stored["Descriptors"] = DescriptorsOf(); // #222: o nome do que se compra e se guarda
            if (!stored.ContainsKey("Climate") || oldClimate) stored["Climate"] = ClimateOf(planet: false); // AD-180: o tempo do lugar (versão nova); o planeta entra abaixo
            // #209: o preset gravado sem o bloco do jogador ganha o que o possuidor não sabe (versão nova)
            bool allKnowing = !stored.ContainsKey("Players");
            if (allKnowing) stored["Players"] = PlayersOf(rite: HasHealer(stored));
            bool fireless = !stored.ContainsKey("Fire"); // #210: o preset gravado antes não pegava fogo (versão nova)
            if (fireless) stored["Fire"] = FireOf();
            bool calm = !stored.ContainsKey("Emergencies"); // #1369: o preset gravado antes não tinha emergências (versão nova)
            if (calm) stored["Emergencies"] = On();
            // #208: o preset gravado sem o curandeiro ganha o ofício, a crença e o ritual (versão nova), só se os ofícios e o bloco do jogador forem os do código
            bool riteless = UneditedButForTheRite(stored);
            if (riteless)
            {
                var code = BuildPayloadNode(preset);
                foreach (var key in new[] { "Players", "ProfessionIds", "Dynamics", CultureKey }) stored[key] = code[key]!.DeepClone();
            }
            // #688, #311 e #192: o preset gravado sem o universo (ou com um que ele já teve), sem o planeta com clima ou sem o costume do casamento ganha o de hoje (versão nova), só se for o do código sem uma
            // vírgula mudada: o que alguém editou fica como está. Mundo já criado tem a cópia dele e também não muda.
            var completed = WithUniverse(stored, preset);
            bool skyless = !JsonNode.DeepEquals(completed, stored) && Unedited(completed, preset);
            if (skyless) stored = completed;
            if (!coldHouses && !tame && !calm && !fireless && !allKnowing && !riteless && !skyless && !blindToLight && !indoors && !maleTrades && !oldScale && !oldRoutine && !unnamedPlaces && !sharedHouses && !quietForge && !oneBed && !softFloor && !incomplete) continue;
            Save(repository, preset, latest.Version + 1, stored.ToJsonString());
        }
    }

    private const string FamilyBedsKey = "FamilyBeds";
    private const string CultureKey = "CultureValues";

    /// <summary>#208: o ofício de quem trata possessão e a habilidade dele nos mundos do menu.</summary>
    private const int Healer = 3, Healing = 9;

    /// <summary>#189: o lenhador nos mundos do menu; o 3, padrão do motor, aqui já é o curandeiro.</summary>
    private const int Woodcutter = 4;

    /// <summary>#189: soma ao preset gravado o bloco, o ofício, os recursos e o local da casa aquecida, sem trocar nada do que está lá.</summary>
    private static void WarmTheHouses(JsonObject stored, JsonObject code)
    {
        stored["Hearth"] = code["Hearth"]!.DeepClone();
        if (stored["ProfessionIds"] is JsonArray ids && !ids.Any(id => (int?)id == Woodcutter)) ids.Add(Woodcutter);
        Add("Dynamics", "ProfessionBiases", "ProfessionId");
        Add("Descriptors", "Resource", "Id");
        Add("Descriptors", "LocationType", "Id");

        void Add(string block, string list, string field)
        {
            if (stored[block]?[list] is not JsonArray known) return; // o que falta inteiro entra pelo caminho de cada um
            var all = (JsonArray)code[block]![list]!;
            for (int i = 0; i < all.Count; i++)
            {
                if ((int?)all[i]![field] is not { } id || !Ours(block, list, id) || known.Any(o => (int?)o![field] == id)) continue;
                var after = all.Skip(i + 1).Select(o => (int?)o![field]).ToHashSet(); // entra no lugar que tem no código: antes do primeiro que lá vem depois dele
                int at = known.TakeWhile(o => !after.Contains((int?)o![field])).Count();
                known.Insert(at, all[i]!.DeepClone());
            }
        }

        static bool Ours(string block, string list, int id) => (block, list) switch
        {
            ("Dynamics", _) => id == Woodcutter,
            (_, "Resource") => id == Hearth.FuelResourceId || id == Hearth.FibreResourceId || id == Hearth.LampResourceId,
            _ => id == Hearth.Yard.LocationTypeId,
        };
    }

    /// <summary>#208: os ofícios, os nomes e o bloco do jogador gravados são os do código de antes do curandeiro.</summary>
    private static bool UneditedButForTheRite(JsonObject stored)
    {
        var before = DynamicsOf();
        before["ProfessionBiases"] = Without((JsonArray)before["ProfessionBiases"]!, "ProfessionId", Healer);
        before["SkillBiases"] = Without((JsonArray)before["SkillBiases"]!, "SkillId", Healing);
        return !stored.ContainsKey(CultureKey) && Same(stored["Players"], PlayersOf(rite: false)) && Same(stored["ProfessionIds"], new JsonArray(1, 2, Woodcutter)) && Same(stored["Dynamics"], before);

        static bool Same(JsonNode? stored, JsonNode code) => JsonNode.DeepEquals(stored, JsonNode.Parse(code.ToJsonString()));
    }

    private static bool HasHealer(JsonObject stored) => stored["ProfessionIds"] is JsonArray ids && ids.Any(id => (int?)id == Healer);

    private static JsonArray Without(JsonArray list, string field, int id) => new([.. list.Where(o => (int?)o![field] != id).Select(o => o!.DeepClone())]);

    /// <summary>A mobília da casa de família do catálogo padrão antes da #516: por ela se reconhece o preset que ninguém editou.</summary>
    private static readonly JsonArray FamilyHouseOfBefore = ["bed", "table", "bench", "chest", "barrel", "shelf"];

    /// <summary>#516: os objetos, os cômodos e a mobília gravados são os do catálogo padrão, fora o que a cama de cada um mudou (as duas camas novas e a casa de família).</summary>
    private static bool UneditedButForTheBeds(JsonObject stored)
    {
        var code = new JsonObject();
        LivingWorld.Simulation.Objects.DefaultObjects.AddTo(code);
        var known = (stored["Objects"] as JsonArray)?.Select(o => (string?)o?["id"]).ToHashSet() ?? [];
        var objects = new JsonArray([.. code["Objects"]!.AsArray().Where(o => known.Contains((string?)o!["id"]) || (string?)o["id"] is not ("couple-bed" or "straw-bed")).Select(o => o!.DeepClone())]);
        return JsonNode.DeepEquals(objects, stored["Objects"]) && JsonNode.DeepEquals(code["Rooms"], stored["Rooms"])
            && JsonNode.DeepEquals(FamilyHouseOfBefore, stored["Furnishings"]?["-1"])
            && JsonNode.DeepEquals(WithoutFamilyHouse(code["Furnishings"]), WithoutFamilyHouse(stored["Furnishings"]));

        static JsonNode? WithoutFamilyHouse(JsonNode? furnishings)
        {
            if (furnishings?.DeepClone() is not JsonObject copy) return null;
            copy.Remove("-1");
            copy.Remove("-1@up");
            return copy;
        }
    }

    private const string CosmosKey = LivingWorld.Simulation.Cosmos.CosmosScenarioBlock.Key;

    private const string PresenceKey = "Presence";
    private const string DearthKey = "Dearth";
    private const string PoolLifeKey = "PoolLife";
    private const string TownHistoryKey = LivingWorld.Simulation.History.Towns.TownHistoryScenarioBlock.Key;

    private const string ExtraordinaryKey = "Extraordinary";

    private const int OldRegionCells = 5;

    /// <summary>#192: a aldeia agrícola antes da indústria casa tarde e serve antes (fontes em docs/domain/marriage-by-period.md); o resto do
    /// costume é o padrão do bloco. A vila de 40 pessoas tem poucos pares possíveis: o costume pesa menos, ou ela encolhe já no primeiro decênio.</summary>
    private static JsonObject MarriageOf(Preset preset) => new()
    {
        ["Common"] = preset.InitialPopulation < 100
            ? new JsonObject { ["UsualAgeWomen"] = 24, ["UsualAgeMen"] = 27, ["AgeNormWeight"] = 0.6, ["SingleLifeWeight"] = 0.2 }
            : new JsonObject { ["UsualAgeWomen"] = 25, ["UsualAgeMen"] = 27 },
    };

    private static bool UneditedButForTheFloor(JsonObject stored)
    {
        var code = new JsonObject();
        LivingWorld.Simulation.Objects.DefaultObjects.AddTo(code);
        foreach (var (_, rule) in code[FamilyBedsKey]!.AsObject()) ((JsonObject)rule!).Remove("floorRest");
        return code.All(p => JsonNode.DeepEquals(p.Value, stored[p.Key]));
    }

    /// <summary>A cópia com o universo, o planeta e os blocos que vieram depois nos lugares em que faltam ou são os de antes; o que alguém escreveu não muda.</summary>
    private static JsonObject WithUniverse(JsonObject stored, Preset preset)
    {
        var full = stored.DeepClone().AsObject();
        if (full[CosmosKey] is null || FormerSky(full[CosmosKey])) full[CosmosKey] = CosmosOf();
        if (!full.ContainsKey(PresenceKey)) full[PresenceKey] = PresenceOf(); // #202
        if (!full.ContainsKey(DearthKey)) full[DearthKey] = DearthOf(); // #191
        if (!full.ContainsKey(PoolLifeKey)) full[PoolLifeKey] = PoolLifeOf(); // #212
        if (!full.ContainsKey(TownHistoryKey)) full[TownHistoryKey] = new JsonObject(); // #827: com os números padrão de TownHistoryRules
        if (!full.ContainsKey(ExtraordinaryKey)) full[ExtraordinaryKey] = Embedded("extraordinary.menu.json", ExtraordinaryKey); // #697
        CrimeMenu.Complete(full); // #1022, #1020 e #1436
        if (full["Climate"]?["Weather"] is JsonObject weather && !weather.ContainsKey("Planet")) weather["Planet"] = PlanetOf();
        if (!full.ContainsKey("Marriage")) full["Marriage"] = MarriageOf(preset); // #192
        if (full["Climate"]?["Weather"]?["Planet"]?["Atmosphere"] is JsonObject air && !air.ContainsKey("Storms")) air["Storms"] = StormsOf(); // #317
        if (full["Climate"]?["Weather"]?["Planet"]?["Atmosphere"]?["Storms"] is JsonObject storms && (!storms.ContainsKey("Gale") || storms["Gale"] is JsonObject { Count: 0 })) storms["Gale"] = GaleOf(); // #317, #966
        return full;
    }

    private static bool Unedited(JsonObject completed, Preset preset)
    {
        var code = JsonNode.Parse(BuildPayload(preset))!.AsObject();
        // #469: até o AD-346 o próprio preset saía com regiões de 5 células; quem ainda as tem não editou nada (e continua com elas)
        if (completed["RegionSize"] is JsonValue region && region.TryGetValue<int>(out int cells) && cells == OldRegionCells) code["RegionSize"] = OldRegionCells;
        return JsonNode.DeepEquals(code, completed);
    }

    /// <summary>#202: a ajuda de água entre casas com os números padrão de <c>WaterAidRules</c>.</summary>
    private static JsonObject PresenceOf() => new() { ["Water"] = new JsonObject() };
    /// <summary>#191: a cozinha do celeiro e o furto que compensa, com os números padrão de <c>DearthRules</c>.</summary>
    private static JsonObject DearthOf() => new() { ["Kitchen"] = new JsonObject(), ["Theft"] = new JsonObject() };
    /// <summary>#212: famílias e lembranças do agregado com os números padrão de <c>PoolLifeRules</c>.</summary>
    private static JsonObject PoolLifeOf() => new() { ["Families"] = new JsonObject(), ["Memories"] = new JsonObject() };

    /// <summary>#311 e #312: o planeta do mundo do menu: placas, atmosfera e mar da Terra com a geografia da semente, e a vila na terra
    /// temperada mais próxima da latitude do tempo.</summary>
    private static JsonObject PlanetOf() => new()
    {
        ["Tectonics"] = new JsonObject(),
        ["Atmosphere"] = new JsonObject { ["Settlement"] = new JsonObject(), ["Storms"] = StormsOf() },
        ["Ocean"] = new JsonObject(),
    };

    /// <summary>#317: as tempestades da Terra, com o vento forte ferindo os prédios e mandando as pessoas para debaixo de teto.</summary>
    private static JsonObject StormsOf() => new() { ["WindDamage"] = new JsonObject(), ["Gale"] = GaleOf() };

    /// <summary>#966: o ciclone das latitudes médias também sopra na cidade, e o vendaval avisa três horas antes.</summary>
    private static JsonObject GaleOf() => new() { ["CycloneWindShare"] = 1.0, ["WarningHours"] = 3 };

    /// <summary>#225 (AD-333): a hora em que o mundo do menu começa: o nascer do sol que o motor calcula, não uma hora fixa.</summary>
    private const string StartOfDay = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.SunriseStart;

    private static void Save(IPeriodTemplateRepository repository, Preset preset, int version, string payload) =>
        Save(repository, preset.Id, preset.Name, version, payload);

    private static void Save(IPeriodTemplateRepository repository, string periodId, string source, int version, string payload) =>
        repository.Save(new PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = version,
            PayloadJson = payload,
            CreatedAtUtc = DateTime.UtcNow,
            Source = source,
        });

    /// <summary>AD-180: clima ligado com o tempo diário da Inglaterra baixa (o padrão de <c>WeatherRules</c>): estações, temperatura,
    /// chuva, neve, lama, seca e o ano de safra saindo do tempo. AD-190: o ano de safra com a média, o desvio, a persistência e a
    /// parte comum do cenário de código (<see cref="LivingWorld.Domain.Climate.ClimateRules.Default"/>, AD-135: 1000 ± 200, 2% dos
    /// anos abaixo de 600). Antes o bloco só tinha a faixa 500–1500, lida como uniforme: desvio de 289, sem persistência, um ano
    /// em 18 no piso de 500 — a cidade média e a vila pequena morriam de fome na quebra que a vila de código quase não vê.</summary>
    private static JsonObject ClimateOf(bool planet = true)
    {
        var d = LivingWorld.Domain.Climate.ClimateRules.Default;
        var weather = new JsonObject { ["Enabled"] = true };
        foreach (var (key, value) in BodyInWinter) weather[key] = value;
        if (planet) weather["Planet"] = PlanetOf();
        return new()
        {
            ["Enabled"] = true,
            ["MinMilli"] = d.MinMilli,
            ["MaxMilli"] = d.MaxMilli,
            ["MeanMilli"] = d.MeanMilli,
            ["StdDevMilli"] = d.StdDevMilli,
            ["Persistence"] = d.Persistence,
            ["SharedShare"] = d.SharedShare,
            ["Weather"] = weather,
        };
    }

    /// <summary>#189: lenha, roupa de inverno e luz da casa ligadas nos mundos do menu, com os números do padrão.</summary>
    private static JsonObject HearthOf() => new() { ["Enabled"] = true, ["Yard"] = new JsonObject { ["ProfessionId"] = Woodcutter } };

    /// <summary>#167: o relento e a estação no corpo, a mata com caça e a decisão do celeiro ligados nos mundos do menu, com os números do padrão.</summary>
    private static readonly (string Key, double Value)[] BodyInWinter =
        [(nameof(LivingWorld.Domain.Climate.WeatherRules.RoughSleepContagion), 3), (nameof(LivingWorld.Domain.Climate.WeatherRules.SeasonDeathPerC), 0.0215),
         (nameof(LivingWorld.Domain.Climate.WeatherRules.IndoorContagionPerC), 0.043)];
    private static readonly int Meat = new LivingWorld.Domain.Ecology.HuntingRules().MeatResourceId;
    private static JsonObject On() => new() { ["Enabled"] = true };
    private static JsonObject MeatName() => new() { ["Id"] = Meat, ["Name"] = "Carne" };

    /// <summary>#210: a aldeia de lareira e oficina, sem água encanada nem bombeiro: as causas e os números são os padrões de
    /// <see cref="LivingWorld.Domain.Fire.FireRules"/> (docs/domain/fire.md).</summary>
    private static JsonObject FireOf() => new() { ["Enabled"] = true };

    /// <summary>#222: os nomes dos recursos que a vila produz (comida e água da lavoura, ferramentas da oficina), para a banca, a
    /// despensa e o jogador dizerem "Comprar comida" e não "recurso 1". Só descritivo: o motor nunca decide por eles.</summary>
    private static JsonObject DescriptorsOf() => new()
    {
        ["Resource"] = new JsonArray(
            new JsonObject { ["Id"] = 1, ["Name"] = "Comida" },
            new JsonObject { ["Id"] = 2, ["Name"] = "Água" },
            new JsonObject { ["Id"] = 4, ["Name"] = "Ferramentas" },
            // #189: o que a casa queima, veste e acende
            new JsonObject { ["Id"] = Hearth.FuelResourceId, ["Name"] = "Lenha" },
            new JsonObject { ["Id"] = Hearth.FibreResourceId, ["Name"] = "Fibra" },
            new JsonObject { ["Id"] = Hearth.LampResourceId, ["Name"] = "Sebo" },
            MeatName()),
        // #225: o nome de cada tipo de local de trabalho (o motor decide só pelo id): 1 é a lavoura (CropSystem.DefaultFarmLocationTypeId,
        // a do lavrador), 2 é a forja do artesão, que faz e vende ferramentas. Antes o assistente e as fichas diziam "tipo 1/2".
        ["LocationType"] = LocationTypesOf(),
    };

    private static JsonArray LocationTypesOf() => new(
        new JsonObject { ["Id"] = LivingWorld.Simulation.Economy.Production.CropSystem.DefaultFarmLocationTypeId, ["Name"] = "Lavoura" },
        new JsonObject { ["Id"] = 2, ["Name"] = "Ferraria" },
        new JsonObject { ["Id"] = Hearth.Yard.LocationTypeId, ["Name"] = "Lenheiro" });

    private static LivingWorld.Domain.Hearth.HearthRules Hearth => LivingWorld.Domain.Hearth.HearthRules.Default;

    /// <summary>#282 (ADR-0065): o ritmo pessoal dos mundos do menu, o mesmo da vila de código, sem o turno do diarista (os períodos do menu
    /// nunca tiveram trabalho para o adulto sem ofício).</summary>
    private static JsonObject RhythmOf() =>
        System.Text.Json.JsonSerializer.SerializeToNode(LivingWorld.Simulation.Scenarios.ScenarioRunner.OfTheYear(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultLivingRhythm) with { DayLabour = null, Outdoors = LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultOutdoors, Light = LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultLight }, RhythmJson)!.AsObject();

    private static readonly System.Text.Json.JsonSerializerOptions RhythmJson = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>#251 (AD-368): o traçado dos mundos do menu é o padrão (ruas, lotes e casas em metros, #214), com a casa de uma família só:
    /// a família que sobra abre lote novo na rua (obra ou casa vazia) em vez de morar no andar de cima de outra, e a semeadura reserva o
    /// lote de cada família no alcance da vila que nasce. Antes a casa de dois andares abrigava duas famílias e só a primeira casa achava
    /// lote na rua (as outras nasciam soltas, fora do traçado). Com uma família por casa, a vila tem o dobro de casas para a mesma gente:
    /// o alcance dos lotes a partir do miolo (2,5 × √população, calibrado com duas famílias por casa) vai a 2,5 × √2 ≈ 3,5, a mesma área
    /// por casa; é ele que abre os lotes da borda quando a gente cresce (sem ele, a semeadura ocupava todos e ninguém mais achava lote).</summary>
    private static JsonObject CityLayoutOf() => new()
    {
        ["Sizes"] = new JsonObject { ["HouseholdsPerHouse"] = 1, ["ChainCellsPerSqrtPerson"] = FamilyHouseChain },
        // #195: a ferraria (tipo 2, LocationTypesOf) incomoda quem mora perto; o resto da rua é o padrão
        ["Streets"] = new JsonObject { ["Places"] = new JsonObject { ["NuisanceByLocationType"] = new JsonObject { ["2"] = 1.0 } } },
    };

    /// <summary>#195: o traçado gravado é o do código, fora a ferraria que ainda não incomodava ninguém.</summary>
    private static bool UneditedButForTheForge(JsonNode? layout)
    {
        var before = CityLayoutOf();
        before.Remove("Streets");
        return JsonNode.DeepEquals(before, layout);
    }

    /// <summary>#251: o alcance dos lotes por raiz da população com uma família por casa (ver <see cref="CityLayoutOf"/>).</summary>
    public const double FamilyHouseChain = 3.5;

    private static JsonObject PresentationOf(Preset preset) => CardOf(preset.CardName, Era, preset.Description);

    private static JsonObject CardOf(string name, string era, string description) => new()
    {
        ["Name"] = name,
        ["Era"] = era,
        ["Description"] = description,
        ["Technology"] = Technology,
    };

    /// <summary>AD-179: lado do mapa pela população, a mesma regra da vila de código (<c>InitialMapSideForPopulation</c>: lote de
    /// cada casa e oficina com folga). 10×10 para 40, 20×20 para 150 e 32×32 para 400 apertavam a cidade num quarteirão.</summary>
    private static int SideOf(Preset preset) =>
        Math.Max(Math.Max(preset.Width, preset.Height), LivingWorld.Simulation.Scenarios.ScenarioRunner.InitialMapSideForPopulation(preset.InitialPopulation));

    /// <summary>AD-179: uma fazenda e uma forja por centena de moradores, com as vagas e o caixa das da vila de código; o lote sai
    /// do traçado (<c>WorkplacePlacer</c>). AD-185: a forja (ofício) no miolo; com mais de uma fazenda, cada uma na borda da
    /// cidade, em direções diferentes (a lavoura fica fora do miolo, perto de quem a trabalha); antes todas no centro, e a casa ficava
    /// a 2,1–2,5 h do trabalho na metrópole.</summary>
    private static JsonArray WorkplacesOf(Preset preset)
    {
        int c = SideOf(preset) / 2;
        int sets = Math.Max(1, (preset.InitialPopulation + 99) / 100);
        // AD-185: acima da vila pequena, uma fazenda por 50 moradores (lavouras menores, cada uma perto de um bairro), na borda
        int farms = sets == 1 ? 1 : Math.Max(1, (preset.InitialPopulation + 49) / 50);
        int ring = sets == 1 ? 0 : SideOf(preset) / 5; // a borda da parte construída (a cidade inicial ocupa ~40% do lado)
        (int Dx, int Dy)[] directions = [(1, 1), (-1, -1), (1, -1), (-1, 1), (1, 0), (-1, 0), (0, 1), (0, -1)];
        var list = new JsonArray();
        for (int i = 0; i < farms; i++)
        {
            var (dx, dy) = directions[i % directions.Length];
            int r = dx != 0 && dy != 0 ? ring * 7 / 10 : ring; // na diagonal, o mesmo raio
            list.Add(new JsonObject
            {
                ["LocationTypeId"] = 1,
                ["X"] = c + dx * r,
                ["Y"] = c + dy * r,
                ["MaxVacancies"] = 160 * sets / farms,
                ["Treasury"] = 500_000 * sets / farms, // o mesmo caixa de antes, dividido entre as lavouras
                ["Stock"] = new JsonObject(),
                ["Prices"] = new JsonObject { ["1"] = 5, ["2"] = 5 },
            });
        }
        for (int i = 0; i < sets; i++)
        {
            list.Add(new JsonObject
            {
                ["LocationTypeId"] = 2,
                ["X"] = c,
                ["Y"] = c,
                ["MaxVacancies"] = 40,
                ["Treasury"] = 500_000,
                ["Stock"] = new JsonObject(),
                ["Prices"] = new JsonObject { ["4"] = LivingWorld.Simulation.Scenarios.ScenarioRunner.ForgeToolPrice },
            });
        }
        return list;
    }

    /// <summary>#688: o universo padrão, com a taxa real de cada evento do céu; o sistema de casa (cinturão de asteroides, gigante com anéis,
    /// cinturão de gelo) e um buraco negro com disco a 39 anos-luz são dado (<c>scenarios/cosmos/menu.json</c>, embutido).</summary>
    private static JsonNode CosmosOf() => Embedded("cosmos.menu.json", CosmosKey);

    private static JsonNode Embedded(string file, string block)
    {
        using var stream = typeof(DefaultPeriodSeeder).Assembly.GetManifestResourceStream(file)!;
        return JsonNode.Parse(stream)![block]!.DeepClone();
    }

    /// <summary>Os universos que o preset já teve: o primeiro (vazio, tudo da semente), o de antes de alguém poder vir de fora (#697), o de antes de a
    /// nave poder falhar (#1179) e o de antes de se ver a luz dela (#1181).</summary>
    private static bool FormerSky(JsonNode? sky)
    {
        if (sky is JsonObject { Count: 0 }) return true;
        var before = CosmosOf().AsObject();
        var flight = before["Events"]!["Exodus"]!.AsObject();
        flight["Craft"]!.AsObject().Remove("Glow");
        if (JsonNode.DeepEquals(before, sky)) return true;
        flight.Remove("Craft");
        if (JsonNode.DeepEquals(before, sky)) return true;
        before.Remove("Events");
        return JsonNode.DeepEquals(before, sky);
    }

    private static string BuildPayload(Preset preset) => BuildPayloadNode(preset).ToJsonString();

    /// <summary>#209: quem possui não sabe o nome, a casa nem o ofício da pessoa; pesos e textos são os padrões da regra.</summary>
    private static JsonObject PlayersOf(bool rite = true)
    {
        var possession = new JsonObject { ["Knowledge"] = new JsonObject() };
        if (rite) possession["Rite"] = new JsonObject { ["Profession"] = Healer, ["Skill"] = Healing, ["SeekBelief"] = 0.9 }; // #208
        return new JsonObject { ["Possession"] = possession };
    }

    /// <summary>#208: numa aldeia de antes da indústria quase todos creem em possessão, uns mais e outros menos. Um eixo só, com um só efeito: nada mais do mundo o lê.</summary>
    private static JsonObject CultureOf() => new()
    {
        ["Axes"] = new JsonArray(new JsonObject { ["Id"] = "crenca" }),
        ["Cultures"] = new JsonArray(new JsonObject { ["Culture"] = 1, ["Values"] = new JsonObject { ["crenca"] = 60 } }),
        ["Effects"] = new JsonArray(new JsonObject { ["Target"] = LivingWorld.Domain.Cultures.CultureTargets.PossessionBelief, ["Axis"] = "crenca", ["Weight"] = 1 }),
        ["Experiences"] = new JsonArray(),
        ["TemperamentShift"] = 0,
        ["PersonalSpread"] = 20,
        ["SplitDistance"] = 100, // uma crença só não faz um povo novo
    };

    private static JsonObject DynamicsOf() => new()
    {
        ["ProfessionBiases"] = new JsonArray(
            // #646 (AD-414): Outfit é o traje do ofício (índice de Appearance.OutfitNames): 0 Camponês, 1 Artesão
            new JsonObject { ["ProfessionId"] = 1, ["Weight"] = 1.0, ["Name"] = "Lavrador", ["NameFemale"] = "Lavradora", ["Outfit"] = 0 },
            new JsonObject { ["ProfessionId"] = 2, ["Weight"] = 1.0, ["Name"] = "Artesão", ["NameFemale"] = "Artesã", ["Outfit"] = 1 },
            // #208: uns 5 em cada 100; sem lugar de trabalho dele, tira o sustento da lavoura ou da oficina, como os outros
            new JsonObject { ["ProfessionId"] = Healer, ["Weight"] = 0.1, ["Name"] = "Curandeiro", ["NameFemale"] = "Curandeira", ["Outfit"] = 0 },
            new JsonObject { ["ProfessionId"] = Woodcutter, ["Weight"] = Hearth.Yard.InitialWeight, ["Name"] = "Lenhador", ["NameFemale"] = "Lenhadora", ["Outfit"] = 0 }), // #189
        ["SkillBiases"] = new JsonArray(
            new JsonObject { ["SkillId"] = 0, ["Weight"] = 1.0, ["Name"] = "Agricultura" },
            new JsonObject { ["SkillId"] = 7, ["Weight"] = 1.0, ["Name"] = "Artesanato" },
            new JsonObject { ["SkillId"] = Healing, ["Weight"] = 1.0, ["Name"] = "Curandeirismo" }),
    };

    private static JsonObject BuildPayloadNode(Preset preset)
    {
        var root = new JsonObject
        {
            ["Players"] = PlayersOf(),
            [CultureKey] = CultureOf(),
            // AD-175: o cartão do menu (só apresentação; nenhum sistema lê)
            ["Presentation"] = PresentationOf(preset),
            ["Descriptors"] = DescriptorsOf(),
            ["Climate"] = ClimateOf(),
            ["Fire"] = FireOf(),
            ["Emergencies"] = On(), // #1369
            [ExtraordinaryKey] = Embedded("extraordinary.menu.json", ExtraordinaryKey), // #697: de onde um poder pode vir; "Enabled": false desliga
            ["Hearth"] = HearthOf(),
            ["Wildlife"] = On(),
            ["Granary"] = On(),
            [PresenceKey] = PresenceOf(), // #202: a água entre casas só chega com alguém que a leva
            [DearthKey] = DearthOf(), // #191: na carestia o celeiro serve comida, e o furto procura o que compensa
            [PoolLifeKey] = PoolLifeOf(), // #212: quem sai do agregado traz a casa e o que a cidade viveu
            [TownHistoryKey] = new JsonObject(), // #827: os moradores contam a fundação, a fome e o surto da cidade
            [CosmosKey] = CosmosOf(),
            ["StartHour"] = StartOfDay, // #225: o mundo novo abre de manhã, pelo nascer do sol do lugar e da estação
            ["Width"] = SideOf(preset),
            ["Height"] = SideOf(preset),
            ["Seed"] = preset.Seed,
            ["RegionSize"] = LivingWorld.Domain.Geography.WorldScale.RegionCells, // #469 (AD-346): a região em metros, como o mapa da vila de código
            ["TerrainIds"] = new JsonArray(1, 2, 3),
            ["BiomeIds"] = new JsonArray(1),
            ["ResourceIds"] = new JsonArray(),
            ["CostWeights"] = new JsonObject
            {
                // AD-197o2 (ADR-0052): a escala única da grade, 1,5 m por célula a 1,4 m/s (~1,07 s); antes 0,05 h (3 min por célula)
                ["Base"] = LivingWorld.Domain.Geography.WorldScale.CellBaseHours,
                ["AltitudeWeight"] = LivingWorld.Domain.Geography.WorldScale.CellBaseHours,
                ["TerrainWeight"] = new JsonObject { ["1"] = 1.0, ["2"] = 1.5, ["3"] = 3.0 },
            },
            ["Settlements"] = new JsonArray(new JsonObject
            {
                ["Name"] = "vila",
                ["X"] = SideOf(preset) / 2,
                ["Y"] = SideOf(preset) / 2,
            }),

            ["InitialPopulation"] = preset.InitialPopulation,
            ["Culture"] = 1,
            ["VillageX"] = SideOf(preset) / 2,
            ["VillageY"] = SideOf(preset) / 2,
            ["CultureIds"] = new JsonArray(1),
            ["ProfessionIds"] = new JsonArray(1, 2, Healer, Woodcutter),
            ["LocationTypeIds"] = new JsonArray(),
            // Nomes são só rótulo para o cliente (GET /periods/{id}/catalog). Peso 1.0 = o mesmo
            // sorteio uniforme de antes (hash do mundo não muda). Habilidades 0 e 7 são as que
            // ScenarioRunner liga às profissões 1 e 2.
            ["Dynamics"] = DynamicsOf(),
            // Aparência herdada dos pais (#46 fatia 2, ADR-0032): os mundos criados pelo menu já nascem com genes de aparência.
            ["Appearance"] = new JsonObject { ["Heritability"] = 0.6 },
            ["Marriage"] = MarriageOf(preset),
            ["MaxLongevityYears"] = 90,
            ["LifeTableBrackets"] = new JsonArray(
                new JsonObject { ["MinAgeYears"] = 0, ["MaxAgeYears"] = 1, ["BaseAnnualMortality"] = 0.08 },
                new JsonObject { ["MinAgeYears"] = 2, ["MaxAgeYears"] = 14, ["BaseAnnualMortality"] = 0.01 },
                new JsonObject { ["MinAgeYears"] = 15, ["MaxAgeYears"] = 39, ["BaseAnnualMortality"] = 0.004 },
                new JsonObject { ["MinAgeYears"] = 40, ["MaxAgeYears"] = 59, ["BaseAnnualMortality"] = 0.01 },
                new JsonObject { ["MinAgeYears"] = 60, ["MaxAgeYears"] = 79, ["BaseAnnualMortality"] = 0.04 },
                new JsonObject { ["MinAgeYears"] = 80, ["MaxAgeYears"] = 89, ["BaseAnnualMortality"] = 0.15 }),
            ["FertilityMinAge"] = 16,
            ["FertilityMaxAge"] = 45,
            ["AnnualConceptionChance"] = 0.25,
            ["GestationDays"] = 270,
            ["MaxBytesPerNpcPerYear"] = 4000,

            ["UrgencyThreshold"] = 70,
            ["MaxActionSelectionSteps"] = 10,
            ["HysteresisEnabled"] = true,
            ["ContinuityBonus"] = 5.0,
            ["HomelessSleepEfficiency"] = 0.5,
            ["MaxDurationHours"] = new JsonObject
            {
                ["Eat"] = 2,
                ["Sleep"] = 8,
                ["Work"] = 8,
                ["Socialize"] = 3,
                ["Travel"] = 4,
                ["Idle"] = 2,
                ["Buy"] = 2,
                ["UsePower"] = 1,
            },
            ["Rhythm"] = RhythmOf(), // #282 (ADR-0065): o ritmo de cada pessoa, sem tabela global de horas
            ["DefaultAction"] = "Idle",

            // AD-179: os períodos do menu são mundos completos, com a economia da vila de código (ScenarioRunner): fazenda (trigo e
            // poço) e forja, salário, mercado, ferramenta, presença no trabalho, empreendimento e crédito. Antes eram fixture (economia
            // desligada, sem trabalho, mercado nem água da natureza): ninguém saía de casa e a metrópole morria de sede em 2 meses.
            ["EconomyEnabled"] = true,
            ["FoodResourceId"] = 1,
            ["WaterResourceId"] = 2,
            ["PriceSensitivity"] = 0.2,
            ["WageTaxRate"] = 0.05,
            ["SurplusDrawShare"] = 1.0,
            ["PresenceNeedsWork"] = true,
            ["Venture"] = new JsonObject { ["LocationTypeIds"] = new JsonArray(2), ["EquipmentResourceId"] = 4, ["EquipmentUnits"] = 40 },
            ["Credit"] = new JsonObject { ["Enabled"] = true, ["HiringPayrollMonths"] = 3 }, // #903
            ["Circulation"] = new JsonObject(), // #168: o destino da moeda, com o padrão do motor
            ["DayLabour"] = new JsonObject(), // #172: trabalho por dia, com o padrão do motor
            ["Reactive"] = new JsonObject(), // #170: salário, preço e quadro que reagem, com o padrão do motor
            ["CapacityByResourceLocation"] = new JsonObject { ["1,1"] = 1000, ["2,1"] = 1000, ["4,2"] = 1000 },
            ["SpoilagePerDayByResource"] = new JsonObject { ["1"] = 0.00045 },
            ["WageByProfession"] = new JsonObject { ["1"] = 90, ["2"] = 110 },
            ["PriceFloor"] = new JsonObject { ["1"] = 1, ["2"] = 1, ["4"] = 1 },
            ["PriceCeiling"] = new JsonObject { ["1"] = 20, ["2"] = 15, ["4"] = 80 },
            ["DemandBaselinePerNpc"] = new JsonObject { ["1"] = 0.5, ["2"] = 0.3 },
            ["Recipes"] = new JsonObject
            {
                ["1"] = new JsonObject
                {
                    ["Inputs"] = new JsonObject(),
                    ["Outputs"] = new JsonObject { ["1"] = 10, ["2"] = 8 },
                    ["RequiresCellResource"] = null,
                    ["MaxWorkersPerCycle"] = 80,
                    ["Tool"] = new JsonObject { ["ResourceId"] = 4, ["KitPerWorker"] = 3.0, ["WearPerWorkerYear"] = 2.0, ["UntooledOutput"] = 0.6 },
                },
                ["2"] = new JsonObject
                {
                    ["Inputs"] = new JsonObject(),
                    ["Outputs"] = new JsonObject { ["4"] = 5 },
                    ["RequiresCellResource"] = null,
                    ["MaxWorkersPerCycle"] = 40,
                },
            },
            ["MarketLocationTypeIds"] = new JsonArray(1, 2),
            ["LocationTypeByProfession"] = new JsonObject { ["1"] = 1, ["2"] = 2 },
            ["CraftLocationTypeIds"] = new JsonArray(2),
            ["Workplaces"] = WorkplacesOf(preset),
            // AD-179: a vila do menu pode descobrir como calçar a rua; veículos e embarcações vêm da invenção (#175)
            ["Paving"] = new JsonObject { ["Enabled"] = true },

            ["CitiesEnabled"] = true,
            ["CityLayout"] = CityLayoutOf(), // #251 (AD-368): casa de uma família só, lote de cada família no traçado
            ["FoodShortageThreshold"] = 0.1,
            ["HousingShortageThreshold"] = 0.1,
            ["SecurityShortageThreshold"] = 0.1,
            ["EmigrationRatePerDeficitUnit"] = 0.1,
            ["MigrationEmploymentWeight"] = 0.1,
            ["MigrationFoodWeight"] = 0.1,
            ["MigrationSecurityWeight"] = 0.1,
            ["MigrationFamilyTiesWeight"] = 0.1,
            ["FoundingConcentrationThreshold"] = 0.1,
            ["FoundingResourceThreshold"] = 0.1,
            ["FoundingRouteThreshold"] = 0.1,
            ["FoundingDefensibilityThreshold"] = 0.1,
            ["FoundingLeadershipThreshold"] = 0.1,
            ["OrganizationTicks"] = 1,
            ["MaterializationIdleTicksBeforeEligible"] = 1,
            ["BuildingRecipes"] = new JsonObject(),
            ["Cities"] = new JsonArray(),
        };

        // Mobília como dado de cenário (#47 fatia 1, ADR-0034): o interior sai do catálogo do mundo, não do assets.json do cliente.
        LivingWorld.Simulation.Objects.DefaultObjects.AddTo(root);
        // #147: as necessidades são dado do cenário: as do corpo (fome, sede, sono, convívio) e as de dentro (segurança, pertencer, estima, propósito, descanso, lazer)
        LivingWorld.Simulation.Behavior.Needs.DefaultNeeds.AddTo(root);
        LivingWorld.Simulation.Cognition.Aspirations.DefaultAspirations.AddTo(root); // #148: o que as pessoas podem querer da vida
        CrimeMenu.Complete(root); // #1022 e #1020: a visita ao preso e a ronda da guarda
        return root;
    }
}
