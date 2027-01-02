using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Ecology;

/// <summary>Onde o bicho vive e se move (#1427).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnimalMedium>))]
public enum AnimalMedium : byte
{
    Land = 0,
    Air = 1,
    Water = 2,
}

/// <summary>#1427: o lugar da espécie: o meio, os terrenos de que gosta, até que distância do mar e quanto se afasta de onde dorme.</summary>
public sealed record SpeciesHabitat
{
    public AnimalMedium Medium { get; init; }

    /// <summary>Terrenos preferidos (vazio = qualquer um do seu meio).</summary>
    public IReadOnlyList<int> Terrains { get; init; } = [];

    /// <summary>Só até esta distância do mar, ou só a partir dela, em metros. Mundo sem mar: a espécie que exige mar perto não aparece.</summary>
    public double? MaxSeaDistanceM { get; init; }
    public double? MinSeaDistanceM { get; init; }

    /// <summary>O fundo de que a espécie da água precisa, em metros: o golfinho não vem ao raso. A água doce conta como <see cref="FreshDepthM"/>.</summary>
    public double MinWaterDepthM { get; init; }
    public const double FreshDepthM = 1;

    /// <summary>Células em volta da toca, do ninho ou do poleiro por onde anda no dia; 0 = pelo porte.</summary>
    public int HomeRangeCells { get; init; }

    /// <summary>O bando vai junto: quem dorme no mesmo lugar escolhe o mesmo pasto.</summary>
    public bool Herd { get; init; }

    /// <summary>Parte das horas acordadas que a ave passa no ar.</summary>
    public double FlyingShare { get; init; } = 0.5;

    /// <summary>#1371: os pedaços do mapa de onde a espécie não sai (a reserva das feras); nulo = o mapa todo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<HabitatArea>? Areas { get; init; }

    /// <summary>A célula está num dos <see cref="Areas"/>, ou a espécie anda no mapa todo.</summary>
    public bool Allows(int x, int y)
    {
        if (Areas is null) return true;
        for (int i = 0; i < Areas.Count; i++)
            if (Areas[i].Contains(x, y)) return true;
        return false;
    }

    internal string? Problem()
    {
        if (!Enum.IsDefined(Medium)) return "Medium: Land, Air ou Water";
        if (Areas is { } areas && (areas.Count is 0 or > 16 || areas.Any(a => a is null || a.X < 0 || a.Y < 0 || a.Width < 1 || a.Height < 1))) return "Areas: de 1 a 16 pedaços, com canto >= 0 e lado >= 1";
        if (Terrains is null) return "Terrains: lista de terrenos";
        if (MaxSeaDistanceM is { } far && !(far >= 0 && double.IsFinite(far))) return "MaxSeaDistanceM: deve ser >= 0";
        if (MinSeaDistanceM is { } near && !(near >= 0 && double.IsFinite(near))) return "MinSeaDistanceM: deve ser >= 0";
        if (MinWaterDepthM is not (>= 0 and <= 1000)) return "MinWaterDepthM: deve ficar em 0..1000";
        if (HomeRangeCells is < 0 or > 60) return "HomeRangeCells: deve ficar em 0..60";
        return FlyingShare is >= 0 and <= 1 ? null : "FlyingShare: deve ficar em 0..1";
    }
}

/// <summary>#1371: um retângulo de células em que a espécie vive.</summary>
public sealed record HabitatArea(int X, int Y, int Width, int Height)
{
    public bool Contains(int x, int y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

/// <summary>#1427: a aparência da espécie como dado. O cliente monta a malha com estas medidas: bicho novo não pede código. Medidas em metros;
/// as partes do corpo em fração do comprimento.</summary>
public sealed record AnimalLook
{
    /// <summary>O plano do corpo: <c>quadruped</c>, <c>turtle</c> (casco e nadadeiras), <c>serpent</c> (comprido e baixo, de escamas; asas curtas se tem <c>WingspanM</c>), <c>bird</c> ou <c>fish</c>.</summary>
    public string Body { get; init; } = "quadruped";

    /// <summary>Do focinho à anca (sem a cauda), e a altura na cernelha (na ave, das patas ao dorso).</summary>
    public double LengthM { get; init; } = 0.8;
    public double HeightM { get; init; } = 0.5;

    /// <summary>Grossura do tronco, tamanho da cabeça, do focinho (ou bico), do pescoço, da orelha, da cauda e da perna, em fração do comprimento.</summary>
    public double Girth { get; init; } = 0.3;
    public double Head { get; init; } = 0.2;
    public double Snout { get; init; } = 0.14;
    public double Neck { get; init; } = 0.2;
    public double Ears { get; init; } = 0.1;
    public double Tail { get; init; } = 0.3;
    public double TailWidth { get; init; } = 0.06;
    public double Leg { get; init; } = 0.06;

    /// <summary>Quanto o pescoço sobe: 0 = na linha do dorso, 1 = para o alto.</summary>
    public double NeckUp { get; init; } = 0.5;

    /// <summary><c>none</c>, <c>antlers</c>, <c>curved</c> ou <c>tusks</c>, e o tamanho.</summary>
    public string Horns { get; init; } = "none";
    public double HornSize { get; init; } = 0.3;

    /// <summary>Envergadura da ave (m), a altura a que voa e a velocidade de passeio e de fuga (m/s).</summary>
    public double WingspanM { get; init; }
    public double FlightM { get; init; } = 8;
    public double WalkMps { get; init; } = 0.9;
    public double RunMps { get; init; } = 5;

    /// <summary>Anda aos saltos (coelho, pardal no chão).</summary>
    public bool Hops { get; init; }

    /// <summary>Cores RRGGBB: o dorso, a barriga e a marca (ponta da cauda, da asa, bico, patas).</summary>
    public string Coat { get; init; } = "8a6a4a";
    public string Belly { get; init; } = "b89a78";
    public string Mark { get; init; } = "3a2e26";

    internal string? Problem()
    {
        if (Body is not ("quadruped" or "turtle" or "serpent" or "bird" or "fish")) return "Body: quadruped, turtle, serpent, bird ou fish";
        if (Horns is not ("none" or "antlers" or "curved" or "tusks")) return "Horns: none, antlers, curved ou tusks";
        foreach (var (name, v, lo, hi) in new[]
                 {
                     ("LengthM", LengthM, 0.02, 40.0), ("HeightM", HeightM, 0.01, 30), ("Girth", Girth, 0.02, 2), ("Head", Head, 0.02, 1), ("Snout", Snout, 0, 1),
                     ("Neck", Neck, 0, 3), ("Ears", Ears, 0, 1), ("Tail", Tail, 0, 3), ("TailWidth", TailWidth, 0, 1), ("Leg", Leg, 0.005, 0.5), ("NeckUp", NeckUp, 0, 1),
                     ("HornSize", HornSize, 0, 2), ("WingspanM", WingspanM, 0, 40), ("FlightM", FlightM, 0, 200), ("WalkMps", WalkMps, 0.01, 40), ("RunMps", RunMps, 0.01, 80),
                 })
            if (!(v >= lo && v <= hi)) return $"{name}: deve ficar em {lo}..{hi}";
        foreach (var (name, color) in new[] { ("Coat", Coat), ("Belly", Belly), ("Mark", Mark) })
            if (!PlantLook.IsColor(color)) return $"{name}: cor RRGGBB";
        return null;
    }
}

/// <summary>#1427: a mesma aparência para um ou mais nomes de espécie (<c>rabbit</c>, <c>coelho</c>), sem mexer no corpo nem no ciclo de vida.</summary>
public sealed record SpeciesLook
{
    public IReadOnlyList<string> Species { get; init; } = [];
    public AnimalLook Look { get; init; } = new();

    internal string? Problem() =>
        Species is not { Count: > 0 } || Species.Any(string.IsNullOrWhiteSpace) ? "Species: um ou mais nomes"
        : Look is null ? "Look: obrigatório"
        : Look.Problem() is { } bad ? $"Look.{bad}" : null;

    /// <summary>A aparência que a lista dá à espécie; nulo = a lista não a cita.</summary>
    public static AnimalLook? Find(IReadOnlyList<SpeciesLook>? looks, string species)
    {
        foreach (var known in looks ?? [])
            foreach (string name in known.Species)
                if (string.Equals(name, species, StringComparison.OrdinalIgnoreCase)) return known.Look;
        return null;
    }
}

/// <summary>#1427: uma planta de chão como dado: forma, tamanho, cores, onde nasce e em que estação floresce. Só aparência: o pasto que o bicho
/// come e a árvore que se corta continuam os do motor.</summary>
public sealed record PlantLook
{
    public string Id { get; init; } = "";

    /// <summary><c>grass</c> (touceira), <c>flower</c>, <c>fern</c>, <c>bush</c>, <c>reed</c> ou <c>creeper</c> (rasteira de folha grossa).</summary>
    public string Form { get; init; } = "grass";
    public double HeightM { get; init; } = 0.4;
    public double WidthM { get; init; } = 0.4;
    public string Color { get; init; } = "6a8a3a";

    /// <summary>A flor, a espiga ou o fruto, e as estações em que aparece (0 = inverno … 3 = outono; vazio = sempre).</summary>
    public string Accent { get; init; } = "e8d27a";
    public IReadOnlyList<int> BloomSeasons { get; init; } = [];

    /// <summary>Terrenos em que nasce (vazio = todos) e a distância da água doce e do mar, em metros.</summary>
    public IReadOnlyList<int> Terrains { get; init; } = [];
    public double? MaxWaterDistanceM { get; init; }
    public double? MinSeaDistanceM { get; init; }
    public double? MaxSeaDistanceM { get; init; }

    /// <summary><c>open</c> (longe das copas), <c>wood</c> (à sombra) ou <c>any</c>.</summary>
    public string Light { get; init; } = "any";

    /// <summary>Pés por célula onde nasce, e o tamanho das manchas (m); 0 = espalhada por igual.</summary>
    public double Density { get; init; } = 0.5;
    public double PatchM { get; init; } = 8;

    /// <summary>O verde fica no inverno.</summary>
    public bool Evergreen { get; init; }

    internal static bool IsColor(string? text) => text is { Length: 6 } && text.All(Uri.IsHexDigit);

    internal string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id)) return "Id: obrigatório";
        if (Form is not ("grass" or "flower" or "fern" or "bush" or "reed" or "creeper")) return "Form: grass, flower, fern, bush, reed ou creeper";
        if (Light is not ("open" or "wood" or "any")) return "Light: open, wood ou any";
        if (!(HeightM is >= 0.02 and <= 6)) return "HeightM: deve ficar em 0.02..6";
        if (!(WidthM is >= 0.02 and <= 6)) return "WidthM: deve ficar em 0.02..6";
        if (!IsColor(Color)) return "Color: cor RRGGBB";
        if (!IsColor(Accent)) return "Accent: cor RRGGBB";
        if (Terrains is null) return "Terrains: lista de terrenos";
        if (BloomSeasons is null || BloomSeasons.Any(s => s is < 0 or > 3)) return "BloomSeasons: estações de 0 a 3";
        if (!(Density is >= 0 and <= 12)) return "Density: deve ficar em 0..12";
        return PatchM is >= 0 and <= 500 ? null : "PatchM: deve ficar em 0..500";
    }

    /// <summary>O primeiro problema da lista, com o índice e o campo.</summary>
    public static string? Problem(IReadOnlyList<PlantLook> plants)
    {
        if (plants.Count > 64) return ": até 64 plantas";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < plants.Count; i++)
        {
            if (plants[i]?.Problem() is { } bad) return $"[{i}].{bad}";
            if (plants[i] is null || !seen.Add(plants[i].Id)) return $"[{i}].Id: sem repetir";
        }
        return null;
    }
}
