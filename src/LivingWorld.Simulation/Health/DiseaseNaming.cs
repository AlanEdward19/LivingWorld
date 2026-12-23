using LivingWorld.Domain.Health;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Health;

/// <summary>Nome da doença que o mundo criou (#166), sem LLM: o sinal mais marcante (<see cref="DiseaseForge.SignsOf"/>), a palavra
/// do cenário para ele, "brava" quando mata, e de onde veio (o bicho ou o lugar). É o nome de reserva que a #61 pode trocar.</summary>
public static class DiseaseNaming
{
    /// <summary>Acima desta letalidade no auge da idade o povo a chama de brava.</summary>
    private const double Fierce = 0.15;

    public static string For(WorldState world, DiseaseStrain strain, DiseaseEvolutionRules rules)
    {
        string word = rules.SignWords.TryGetValue(DiseaseForge.SignsOf(strain.Profile)[0], out var sign) ? sign : "mal";
        if (strain.Profile.LethalityFor(25, 0) >= Fierce) word += " brava";
        string place = "";
        foreach (var city in world.Cities)
            if (city.Id == strain.BornCity) place = city.Name;
        string from = strain.Species is { Length: > 0 } species ? species : place;
        string name = from.Length == 0 ? word : $"{word} de {from}";
        string candidate = name;
        for (int n = 2; Taken(world, strain.Id, candidate); n++) candidate = $"{name} {Roman(n)}";
        return candidate;
    }

    private static bool Taken(WorldState world, int id, string name)
    {
        foreach (var profile in world.DiseaseRules.Diseases)
            if (profile.Name == name) return true;
        if (world.Diseases is not { } book) return false;
        foreach (var other in book.Living)
            if (other.Id != id && other.Profile.Name == name) return true;
        foreach (var gone in book.Extinct)
            if (gone.Name == name) return true;
        return false;
    }

    private static string Roman(int n)
    {
        var text = new System.Text.StringBuilder();
        foreach (var (value, sign) in new[] { (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
            for (; n >= value; n -= value) text.Append(sign);
        return text.ToString();
    }
}
