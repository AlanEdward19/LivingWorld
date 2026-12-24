using LivingWorld.Domain.Health;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Health;

/// <summary>Nome da doença que o mundo criou (#166), sem LLM: o sinal mais marcante (<see cref="DiseaseForge.SignsOf"/>), a palavra
/// do cenário para ele, a de doença que mata muito, e de onde veio (o bicho ou a cidade que a viu primeiro). É o nome de reserva que a #61 pode trocar.</summary>
public static class DiseaseNaming
{
    /// <summary>Acima desta letalidade no auge da idade a palavra ganha a de <see cref="DiseaseEvolutionRules.FierceWord"/>.</summary>
    private const double Fierce = 0.15;

    public static string For(WorldState world, DiseaseStrain strain, CityId seenAt, DiseaseEvolutionRules rules)
    {
        string word = rules.SignWords[DiseaseForge.SignsOf(strain.Profile)[0]];
        if (strain.Profile.LethalityFor(25, 0) >= Fierce) word = $"{word} {rules.FierceWord}";
        string place = "";
        foreach (var city in world.Cities)
            if (city.Id == seenAt) place = city.Name;
        string from = strain.Species is { Length: > 0 } species ? rules.SpeciesWords.GetValueOrDefault(species, species) : place;
        string name = (from.Length == 0 ? word : $"{word} de {from}").Replace('|', ' '); // a palavra é do cenário e a cidade tem o nome que lhe deram: o separador do registro não entra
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
        return world.IsDiseaseNameInHistory(name); // a que já saiu do livro
    }

    private static string Roman(int n)
    {
        var text = new System.Text.StringBuilder();
        foreach (var (value, sign) in new[] { (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
            for (; n >= value; n -= value) text.Append(sign);
        return text.ToString();
    }
}
