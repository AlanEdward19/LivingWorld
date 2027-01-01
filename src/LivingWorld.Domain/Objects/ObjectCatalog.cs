namespace LivingWorld.Domain.Objects;

/// <summary>Parte primitiva de um objeto. <c>Shape</c>: box [x,y,z] · cylinder [raio,altura] · sphere [raio] · capsule [raio,altura].
/// <c>Symmetry</c>: none | x | z | xz (a parte é espelhada nos eixos citados). Só dado de forma: quem desenha é o cliente.</summary>
public sealed record ObjectPart(string Shape, IReadOnlyList<double> Size, IReadOnlyList<double> Offset, string Color, string Symmetry = "none",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Material = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<double>? Turn = null)
{
    /// <summary>#1369: de que a parte é feita (só aparência, quando <c>model.kind</c> é <c>parts</c>); <c>glow</c> e <c>screen</c> brilham.</summary>
    public static readonly IReadOnlyList<string> Materials = ["wood", "fabric", "metal", "ceramic", "glass", "screen", "glow", "leaf", "plastic"];
}

/// <summary>Onde o corpo encosta no objeto (offset local em metros, a partir da base) e para onde olha (graus em torno de Y).
/// <c>Action</c> (id de <c>ActionType</c>) é a ação que o ponto atende; <c>Pose</c> é a pose do NPC ali (vocabulário em <see cref="ObjectPoses"/>).
/// Sem <c>Action</c> o ponto não atrai ninguém; sem <c>Pose</c> vale a pose da ação (#47 fatia 2, ADR-0037).</summary>
public sealed record ObjectUsePoint(string Name, IReadOnlyList<double> Offset, double Facing, int? Action = null, string? Pose = null);

/// <summary>Poses que o cliente sabe desenhar (espelha <c>animation_catalog.gd</c>; um teste confere a paridade).</summary>
public static class ObjectPoses
{
    public static readonly IReadOnlyList<string> Known = ["idle", "walk", "sleep", "work", "eat", "socialize", "buy", "power"];
}

/// <summary>Ação que o objeto permite e quem pode fazê-la (#47 fatia 3, ADR-0038): <c>Action</c> é o id de <c>ActionType</c>;
/// <c>Profession</c> e <c>SkillId</c>+<c>SkillMin</c> são requisitos opcionais (o NPC precisa cumprir todos os declarados).</summary>
public sealed record ObjectInteraction(int Action, int? Profession = null, int? SkillId = null, double? SkillMin = null);

/// <summary>Efeito do uso no formato <c>alvo:magnitude</c> (Fase 16). Alvos: <see cref="ObjectEffectTargets"/>.
/// <c>Magnitude</c> &gt; -1: a duração da ação é dividida por (1 + magnitude).</summary>
public sealed record ObjectEffect(string Target, double Magnitude);

public static class ObjectEffectTargets
{
    public const string Sleep = "sleep";
    public const string Eat = "eat";

    /// <summary>Alvos de objetos de recurso (#47 fatia 4, ADR-0039): nível (0–100) a que a necessidade é restaurada ao consumir 1 unidade.</summary>
    public const string Hunger = "hunger";
    public const string Thirst = "thirst";

    public static readonly IReadOnlyList<string> Known = [Sleep, Eat];
    public static readonly IReadOnlyList<string> ResourceTargets = [Hunger, Thirst];
}

/// <summary>Descritor imutável de um objeto (#47 fatia 1, ADR-0034). <c>Category</c> é string do cenário, não enum.
/// <c>VariationSeed</c> 0 = sem variação (forma exatamente a declarada). <c>Interactions</c> e <c>Effects</c> (fatia 3) são
/// opcionais e omitidos do snapshot quando nulos, para o hash de catálogos antigos não mudar. <c>Name</c> (#252) é o nome que o cenário dá ao objeto
/// para quem joga ("Fogão"); sem ele, o id.</summary>
public sealed record ObjectDescriptor(
    string Id, string Category, IReadOnlyList<ObjectPart> Shape, int VariationSeed, IReadOnlyList<ObjectUsePoint> UsePoints,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ObjectInteraction>? Interactions = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ObjectEffect>? Effects = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ResourceId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ObjectUseDef>? Uses = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Rooms = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ObjectLight? Light = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? Footprint = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Near = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ObjectModel? Model = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Place = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ObjectPost? Post = null);

/// <summary>#1369: onde a gente do lugar trabalha nesta peça: a célula da pegada (<c>I</c> à direita, <c>J</c> à frente) e o uso do catálogo (<c>uses</c>)
/// que diz a pose e onde o corpo fica.</summary>
public sealed record ObjectPost(int I, int J, string Use);

/// <summary>#1369: como a peça se arruma no cômodo (<c>place</c>): <c>head</c> = no meio da parede do fundo (o altar, o quadro, o balcão); <c>rows</c> = em fileiras com a
/// frente para ela (o banco da igreja, a poltrona); <c>rows-back</c> = em fileiras com o fundo para ela (a mesa com a cadeira atrás). <c>spread</c> (#1505) = solta no meio da sala, longe das outras (a vitrine do museu).</summary>
public static class ObjectPlaces
{
    public const string Head = "head", Rows = "rows", RowsBack = "rows-back", Spread = "spread";
    public static readonly IReadOnlyList<string> Known = [Head, Rows, RowsBack, Spread];
}

/// <summary>#266: o modelo procedural do móvel como dado: <c>Kind</c> escolhe o gerador genérico do cliente (cama, sofá, geladeira...), <c>SizeM</c> é [largura, profundidade, altura]
/// em metros (cabe na pegada: <see cref="ObjectFootprint"/>, célula de 1,5 m) <c>Style</c> dá as cores por material (madeira, tecido, metal, cerâmica, destaque) e <c>Align</c> diz onde o modelo fica na pegada (<c>back</c>: encostado no fundo, junto à parede; <c>center</c>: no meio). O código do cliente só
/// conhece os geradores; o que cada móvel é (tamanho, cor, tipo) vem do cenário. <c>With</c> (#304): outros modelos que vão em cima deste (a peça que nasceu de juntar duas).</summary>
public sealed record ObjectModel(string Kind, IReadOnlyList<double> SizeM, IReadOnlyDictionary<string, string>? Style = null, string Align = "back",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ObjectModel>? With = null);

/// <summary>#266: a pegada do móvel em células da planta (largura, profundidade), com a frente voltada para +z e o fundo para -z no giro 0; sem <c>Footprint</c> no descritor vale 1×1.
/// A célula de origem (<c>Spot.Cell</c>) é a de trás à esquerda (a que fica em (0,0) do móvel); o giro (0, 90, 180, 270) gira a pegada em volta dela. Funções puras.</summary>
public static class ObjectFootprint
{
    /// <summary>Largura e profundidade em células (mínimo 1 cada); 1×1 sem declaração.</summary>
    public static (int W, int D) SizeOf(ObjectDescriptor? descriptor) =>
        descriptor?.Footprint is { Count: >= 2 } f ? (Math.Max(1, f[0]), Math.Max(1, f[1])) : (1, 1);

    /// <summary>Deslocamento em células de um ponto local (i à direita, j à frente) para o mundo no giro dado.</summary>
    public static (double X, double Y) Turn(double i, double j, int facing) => facing switch
    {
        90 => (j, -i),
        180 => (-i, -j),
        270 => (-j, i),
        _ => (i, j),
    };

    /// <summary>As células que a peça ocupa com a origem em (<paramref name="ox"/>, <paramref name="oy"/>).</summary>
    public static IEnumerable<(int X, int Y)> Cells(int ox, int oy, int w, int d, int facing)
    {
        for (int j = 0; j < d; j++)
            for (int i = 0; i < w; i++)
            {
                var (dx, dy) = Turn(i, j, facing);
                yield return (ox + (int)dx, oy + (int)dy);
            }
    }

    /// <summary>O deslocamento do centro da pegada em relação ao centro da célula de origem, em células (o cliente desenha o modelo ali).</summary>
    public static (double X, double Y) CenterOffset(int w, int d, int facing) => Turn((w - 1) / 2.0, (d - 1) / 2.0, facing);

    /// <summary>A direção (dx, dy) para onde fica o fundo da peça no giro dado (a parede).</summary>
    public static (int X, int Y) Back(int facing) => facing switch { 90 => (-1, 0), 180 => (0, 1), 270 => (1, 0), _ => (0, -1) };
}

/// <summary>#260: o objeto dá luz (lâmpada, abajur): cor (hex), alcance em metros, intensidade relativa e altura da luz acima do chão em metros. O cliente a
/// acende quando o motor diz que é noite e a casa está ocupada; o objeto não tem estado de ligado e desligado ainda.</summary>
public sealed record ObjectLight(string Color, double RangeM, double Energy, double HeightM);

/// <summary>#516: as camas pela gente da casa (<c>FamilyBeds</c>, por tipo de prédio): quem não tem lugar nas camas da mobília ganha um <c>Object</c> (a enxerga), até <c>Max</c> por casa.
/// #182: <c>FloorRest</c> (0 a 1) é o quanto se recupera o sono de quem fica sem leito e dorme no chão de casa; nulo = descansa como se tivesse leito.</summary>
public sealed record FamilyBedRule(string Object, int Max,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? FloorRest = null);

/// <summary>Catálogo de objetos do cenário: descritores e a mobília por tipo de prédio (chave "default" ou o id numérico).
/// Nulo no mundo = cenário sem <c>Objects</c>: omitido do snapshot e do hash (opt-in). <c>LeftOut</c> (#300, <c>FurnishingsLeftOut</c>): por tipo de prédio, o objeto que a mobília
/// de partida deixa de fora e por quê (a banheira que não cabe no orçamento da casa): dado para o teste de todo uso da casa e para quem lê o cenário; o motor não o lê.</summary>
public sealed record ObjectCatalog(
    int Format, IReadOnlyList<ObjectDescriptor> Objects, IReadOnlyDictionary<string, IReadOnlyList<string>> Furnishings,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Domain.Cities.Buildings.RoomCatalog? Rooms = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] NeedCatalog? Needs = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SocialCatalog? Social = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] MoodCatalog? Moods = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CareerCatalog? Careers = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HomeCatalog? Home = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? LeftOut = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, FamilyBedRule>? FamilyBeds = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] MakingRules? Making = null)
{
    public const int CurrentFormat = 1;

    /// <summary>#1505: <c>FurnishingSwaps</c>: o móvel da lista e os que podem vir no lugar dele. Cada casa (e, no prédio, cada andar) fica com a sua escolha, tirada do id do prédio, no lugar que o plano
    /// deu ao móvel da lista (<c>swapped: false</c>): nenhum móvel de precisão perde o seu. Sem sorteio e sem
    /// nada gravado. Nulo = toda casa do mesmo tipo tem os mesmos móveis.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Swaps { get; init; }

    /// <summary>#1366: o celular do mundo; nulo = não há.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PhoneCatalog? Phone { get; init; }

    public ObjectDescriptor? Find(string id) => IndexOf(this).ById.GetValueOrDefault(id);

    /// <summary>Descritor do recurso do cenário (objeto com <c>ResourceId</c>), ou nulo se o recurso não tem descritor.</summary>
    public ObjectDescriptor? ForResource(int resourceId) => IndexOf(this).ByResource.GetValueOrDefault(resourceId);

    /// <summary>Ids de mobília do tipo de prédio; cai em "default"; vazio se nenhum dos dois existe.</summary>
    public IReadOnlyList<string> FurnishingFor(int buildingTypeId)
    {
        var index = IndexOf(this);
        return index.ByType.TryGetValue(buildingTypeId, out var own) ? own
            : Furnishings.TryGetValue("default", out var fallback) ? fallback
            : Array.Empty<string>();
    }

    /// <summary>A mobília de partida do prédio: a da planta desenhada (#46), senão a do tipo.</summary>
    public IReadOnlyList<string> FurnishingFor(LivingWorld.Domain.Cities.Buildings.Building building, bool swapped = true) =>
        building.Shape?.Plan?.FurnitureIds ?? Sized(building, FurnishingFor(building.BuildingTypeId), "", swapped, HouseChoice.Of(building.Id.Value, 0));

    /// <summary>#516: a mobília dos andares de cima (chave <c>"&lt;tipo&gt;@up"</c> ou <c>"default@up"</c>, como o plano dos cômodos); vazia sem ela.</summary>
    public IReadOnlyList<string> UpperFurnishingFor(int buildingTypeId)
    {
        var index = IndexOf(this);
        return index.ByTypeUp.TryGetValue(buildingTypeId, out var own) ? own
            : Furnishings.TryGetValue("default" + LivingWorld.Domain.Cities.Buildings.RoomCatalog.UpperSuffix, out var fallback) ? fallback
            : Array.Empty<string>();
    }

    /// <summary>#1369: a mobília que se repete em cada andar de cima (<c>"&lt;tipo&gt;@each"</c>); com <c>"@top"</c>, o último andar tem a dele. Vazia sem ela.</summary>
    public IReadOnlyList<string> RepeatedFurnishingFor(LivingWorld.Domain.Cities.Buildings.Building building, bool top, int floor = 1, bool swapped = true)
    {
        int choice = HouseChoice.Of(building.Id.Value, top ? 0 : HouseChoice.PlanOf(floor));
        if (building.Shape?.Plan is not null || !HasRepeated) return Array.Empty<string>();
        string type = building.BuildingTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (top && Furnishings.TryGetValue(type + LivingWorld.Domain.Cities.Buildings.RoomCatalog.TopSuffix, out var last)) return Sized(building, last, LivingWorld.Domain.Cities.Buildings.RoomCatalog.TopSuffix, swapped, choice);
        return Furnishings.TryGetValue(type + LivingWorld.Domain.Cities.Buildings.RoomCatalog.EachSuffix, out var each) ? Sized(building, each, LivingWorld.Domain.Cities.Buildings.RoomCatalog.EachSuffix, swapped, choice) : Array.Empty<string>();
    }

    /// <summary>#1369: algum objeto tem lugar de trabalho (<see cref="ObjectPost"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool HasPosts => IndexOf(this).Posts;

    private bool HasRepeated => IndexOf(this).Repeated;

    /// <summary>#516: a regra das camas pela gente da casa para o tipo de prédio; nula = só as camas da mobília.</summary>
    public FamilyBedRule? FamilyBedsFor(int buildingTypeId) => FamilyBeds is null ? null : IndexOf(this).Beds.GetValueOrDefault(buildingTypeId);

    /// <summary>#46: a planta desenhada diz todos os móveis de todos os andares: não ganha os dos andares de cima do tipo.</summary>
    public IReadOnlyList<string> UpperFurnishingFor(LivingWorld.Domain.Cities.Buildings.Building building, bool swapped = true) =>
        building.Shape?.Plan is not null ? Array.Empty<string>()
            : Sized(building, UpperFurnishingFor(building.BuildingTypeId), LivingWorld.Domain.Cities.Buildings.RoomCatalog.UpperSuffix, swapped, HouseChoice.Of(building.Id.Value, 0));

    /// <summary>#1505: o tamanho do andar, em células, do prédio com medida declarada; 0 = o de sempre, que não cresce.</summary>
    public static int CellsOf(LivingWorld.Domain.Cities.Buildings.Building building) => building.Shape is { Plan: null } shape ? shape.Width * shape.Depth : 0;

    /// <summary>A lista do dado com o que o tamanho do andar acrescenta e as trocas desta casa.</summary>
    private IReadOnlyList<string> Sized(LivingWorld.Domain.Cities.Buildings.Building building, IReadOnlyList<string> ids, string suffix, bool swapped, int choice)
    {
        var index = IndexOf(this);
        if (Rooms?.Growth is not null && ids.Count > 0 && CellsOf(building) is > 0 and var cells) ids = index.Grown(Rooms, ids, building.BuildingTypeId, suffix, cells);
        return swapped ? index.Swapped(ids, choice) : ids;
    }

    /// <summary>#46: na planta desenhada as camas são as que o jogador pôs, e não uma por pessoa da casa.</summary>
    public FamilyBedRule? FamilyBedsFor(LivingWorld.Domain.Cities.Buildings.Building building) =>
        building.Shape?.Plan is null ? FamilyBedsFor(building.BuildingTypeId) : null;

    // Índices derivados fora do record (a igualdade de record compararia campos privados): o motor consulta o catálogo a cada
    // decisão de dormir/comer, então busca por id e por tipo de prédio não pode alocar nem varrer texto.
    private sealed record Index(
        Dictionary<string, ObjectDescriptor> ById, Dictionary<int, IReadOnlyList<string>> ByType, Dictionary<int, ObjectDescriptor> ByResource,
        Dictionary<int, IReadOnlyList<string>> ByTypeUp, Dictionary<int, FamilyBedRule> Beds, bool Repeated, bool Posts, IReadOnlyDictionary<string, IReadOnlyList<string>>? Swaps)
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<(IReadOnlyList<string> List, int Choice), IReadOnlyList<string>> _swapped = new();

        private readonly System.Collections.Concurrent.ConcurrentDictionary<(int Type, string Suffix, int Cells), IReadOnlyList<string>> _grown = new();

        /// <summary>A lista com os móveis que o tamanho do andar pede, feita uma vez por tipo, andar e tamanho.</summary>
        public IReadOnlyList<string> Grown(LivingWorld.Domain.Cities.Buildings.RoomCatalog rooms, IReadOnlyList<string> ids, int type, string suffix, int cells)
        {
            if (_grown.TryGetValue((type, suffix, cells), out var known)) return known;
            var plan = rooms.WrittenPlan(type, suffix);
            string[] more = [.. rooms.Growth!.Where(g => LivingWorld.Domain.Cities.Buildings.RoomCatalog.Applies(g, plan, cells)).SelectMany(g => g.FurnitureFor(cells))];
            return _grown.GetOrAdd((type, suffix, cells), more.Length == 0 ? ids : [.. ids, .. more]);
        }

        /// <summary>A mesma lista, com as trocas desta escolha. Feita uma vez por lista e escolha; quem consulta não aloca.</summary>
        public IReadOnlyList<string> Swapped(IReadOnlyList<string> ids, int choice)
        {
            if (Swaps is null || ids.Count == 0) return ids;
            if (_swapped.TryGetValue((ids, choice), out var known)) return known;
            return _swapped.GetOrAdd((ids, choice), [.. ids.Select((id, slot) => Swaps.TryGetValue(id, out var others) && HouseChoice.Mix(choice, slot) % (uint)(others.Count + 1) is > 0 and var n ? others[(int)n - 1] : id)]);
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ObjectCatalog, Index> Indexes = new();

    private static Index IndexOf(ObjectCatalog catalog) => Indexes.GetValue(catalog, static c =>
    {
        var byId = new Dictionary<string, ObjectDescriptor>(c.Objects.Count);
        var byResource = new Dictionary<int, ObjectDescriptor>();
        for (int i = 0; i < c.Objects.Count; i++)
        {
            byId.TryAdd(c.Objects[i].Id, c.Objects[i]);
            if (c.Objects[i].ResourceId is int resourceId) byResource.TryAdd(resourceId, c.Objects[i]);
        }
        var byType = new Dictionary<int, IReadOnlyList<string>>();
        var byTypeUp = new Dictionary<int, IReadOnlyList<string>>();
        const string up = LivingWorld.Domain.Cities.Buildings.RoomCatalog.UpperSuffix;
        foreach (var (key, ids) in c.Furnishings)
            if (int.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int typeId))
                byType[typeId] = ids;
            else if (key.EndsWith(up, StringComparison.Ordinal)
                && int.TryParse(key.AsSpan(0, key.Length - up.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int upperId))
                byTypeUp[upperId] = ids;
        var beds = new Dictionary<int, FamilyBedRule>();
        if (c.FamilyBeds is not null)
            foreach (var (key, rule) in c.FamilyBeds)
                if (int.TryParse(key, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int bedType)) beds[bedType] = rule;
        bool repeated = false;
        foreach (var key in c.Furnishings.Keys)
            repeated |= key.EndsWith(LivingWorld.Domain.Cities.Buildings.RoomCatalog.EachSuffix, StringComparison.Ordinal) || key.EndsWith(LivingWorld.Domain.Cities.Buildings.RoomCatalog.TopSuffix, StringComparison.Ordinal);
        bool posts = false;
        foreach (var item in c.Objects) posts |= item.Post is not null;
        return new Index(byId, byType, byResource, byTypeUp, beds, repeated, posts, c.Swaps);
    });
}

/// <summary>#1505: a escolha de uma casa entre as que o dado oferece (móveis, estilo): sai do id do prédio e do andar, sempre a mesma.</summary>
public static class HouseChoice
{
    /// <summary>Quantas casas diferentes há por lista de móveis, e quantos andares diferentes num prédio de andares iguais.</summary>
    public const int Count = 24, Plans = 3;

    /// <summary>Qual das plantas mobiliadas do prédio vale neste andar de cima (0 a <see cref="Plans"/> - 1).</summary>
    public static int PlanOf(int floor) => Math.Max(0, floor - 1) % Plans;

    /// <summary>A escolha do prédio; os andares do mesmo prédio nunca caem na mesma.</summary>
    public static int Of(long building, int floor) => (int)((Mix((int)building, 0) + (uint)floor * 7) % Count);

    public static uint Mix(int a, int b)
    {
        unchecked
        {
            uint mixed = (uint)(a + 1) * 2654435761u ^ (uint)(b + 1) * 2246822519u;
            mixed ^= mixed >> 16;
            mixed *= 2246822507u;
            mixed ^= mixed >> 13;
            mixed *= 3266489909u;
            return mixed ^ mixed >> 16;
        }
    }
}

/// <summary>Variação determinística: mesma (seed, posição) → mesmo índice. Seed 0 nunca varia.</summary>
public static class ObjectVariation
{
    public const int Count = 4;

    public static int Index(int variationSeed, int slot)
    {
        if (variationSeed == 0) return 0;
        unchecked
        {
            uint mixed = (uint)variationSeed * 2654435761u ^ (uint)(slot + 1) * 2246822519u;
            mixed ^= mixed >> 16;
            mixed *= 2246822507u;
            mixed ^= mixed >> 13;
            mixed *= 3266489909u;
            mixed ^= mixed >> 16;
            return (int)(mixed % Count);
        }
    }
}
