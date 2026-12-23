namespace LivingWorld.Domain.Cosmos;

/// <summary>#688: o nome de cada astro, para quem lê a tela. O declarado no cenário vale; o resto é função pura da semente do universo e do id:
/// nada é guardado, e o mesmo astro tem sempre o mesmo nome. Em casa todo corpo tem nome próprio (é o céu de quem mora aqui); nos outros
/// sistemas o planeta leva o nome da estrela e um número romano, e a lua uma letra depois dele.</summary>
public static class CelestialNames
{
    /// <summary>Até esta magnitude aparente, vista de casa, a estrela se destaca a olho nu e aparece com nome na lista das vizinhas.</summary>
    public const double NamedToMagnitude = 2.5;

    private static readonly string[] Starts =
        ["Al", "Bre", "Ca", "Dal", "E", "Fe", "Gal", "Ha", "I", "Jo", "Ka", "Lu", "Ma", "Ne", "O", "Pel", "Que", "Ra", "Sol", "Ta", "U", "Va", "Xe", "Za"];

    private static readonly string[] Middles =
        ["ba", "ce", "di", "do", "fa", "ge", "la", "le", "li", "ma", "mi", "na", "ne", "ra", "re", "ri", "se", "ta", "ti", "ve"];

    private static readonly string[] Ends =
        ["bra", "dia", "dor", "gon", "lia", "lis", "mar", "mir", "na", "nor", "ra", "ria", "ron", "tis", "va", "xis"];

    public static string Universe(CosmosWorld cosmos) => Proper(cosmos, "universe");

    public static string Galaxy(CosmosWorld cosmos) => $"Espiral de {Proper(cosmos, "galaxy")}";

    /// <summary>Nome da estrela, que é também o do sistema dela.</summary>
    public static string System(CosmosWorld cosmos, StarAddress address) =>
        cosmos.NameOf(address) ?? (address.Declared == CosmosWorld.CoreId ? $"Coração de {Proper(cosmos, "galaxy")}" : Proper(cosmos, address.ToString()));

    public static string Body(CosmosWorld cosmos, PlanetarySystem system, CelestialBody body)
    {
        if (body.Name is { } declared) return declared;
        if (system.Id == cosmos.Home.Id || body.Kind == BodyKind.Comet) return Own(cosmos, system, body);
        int place = 1; // a posição entre os irmãos do mesmo pai
        foreach (var other in system.Bodies)
        {
            if (other.Id == body.Id) break;
            if (other.ParentId == body.ParentId && other.Kind != BodyKind.Comet) place++;
        }
        return body.ParentId is { } parent && system.Find(parent) is { } planet ? $"{Body(cosmos, system, planet)} {(char)('a' + place - 1)}"
            : $"{System(cosmos, system.Star.Address)} {Roman(place)}";
    }

    /// <summary>Nome próprio, sem repetir o da estrela nem o de outro corpo do sistema: quem vem depois na lista sorteia de novo.</summary>
    private static string Own(CosmosWorld cosmos, PlanetarySystem system, CelestialBody body)
    {
        var used = system.Bodies.Where(b => b.Name is not null).Select(b => b.Name!).Append(System(cosmos, system.Star.Address)).ToHashSet();
        foreach (var other in system.Bodies.Where(b => b.Name is null && (b.Kind == BodyKind.Comet || system.Id == cosmos.Home.Id)))
        {
            string prefix = other.Kind == BodyKind.Comet ? "Cometa " : "", id = other.Id, name;
            while (!used.Add(name = prefix + Proper(cosmos, id))) id += "'";
            if (other.Id == body.Id) return name;
        }
        throw new ArgumentException($"{body.Id} não é do sistema {system.Id}");
    }

    /// <summary>A estrela que se destaca no céu de casa, a de casa e as declaradas aparecem com nome na lista; as outras têm nome ao abrir o sistema.</summary>
    public static bool Stands(CosmosWorld cosmos, Star star)
    {
        if (star.Address.Declared is not null) return true;
        double ly = (star.PosLy - cosmos.Home.Star.PosLy).Length;
        return star.LuminositySolar > 0 && ApparentMagnitude(star.LuminositySolar, ly) <= NamedToMagnitude;
    }

    /// <summary>Magnitude aparente: 4,83 é a absoluta do Sol, a 10 parsecs (32,6 anos-luz).</summary>
    public static double ApparentMagnitude(double luminositySolar, double distanceLy) =>
        4.83 - 2.5 * CosmosMath.Log10(luminositySolar) + 5 * CosmosMath.Log10(Math.Max(distanceLy, 1e-6) / 32.6156);

    private static string Proper(CosmosWorld cosmos, string id)
    {
        ulong rng = CosmosMath.Mix(cosmos.Seed, 0x4A3E);
        foreach (char c in id) rng = CosmosMath.Mix(rng, c);
        string name = Pick(Starts, ref rng) + Pick(Middles, ref rng);
        if (Shared.WorldRng.NextDouble(ref rng) < 0.4) name += Pick(Middles, ref rng);
        return name + Pick(Ends, ref rng);
    }

    private static string Pick(string[] from, ref ulong rng) => from[(int)(Shared.WorldRng.NextDouble(ref rng) * from.Length)];

    private static string Roman(int n)
    {
        string text = "";
        foreach (var (value, sign) in new[] { (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
            for (; n >= value; n -= value) text += sign;
        return text;
    }
}
