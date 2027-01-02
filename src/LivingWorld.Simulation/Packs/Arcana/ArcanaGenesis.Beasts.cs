using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: as feras que só existem no mundo mágico. Entram no bloco <c>Wildlife</c> comum, presas à reserva: nascem, pastam, caçam, cruzam e morrem pelo mesmo motor dos outros bichos.</summary>
public static partial class ArcanaGenesis
{
    /// <summary>As espécies da receita no chão da reserva; a que o cenário já declara com o mesmo nome é a dele.</summary>
    private static void Beasts(JsonObject root, JsonObject recipe, Layout layout)
    {
        if (recipe["Beasts"] is not JsonObject beasts || layout.Reserve is not { } at) return;
        var wild = Child(root, "Wildlife", () => new JsonObject { ["Enabled"] = true, ["InitialPasture"] = 0, [nameof(Domain.Ecology.WildlifeRules.Hunting)] = new JsonObject { ["Enabled"] = false }, ["Species"] = new JsonArray(), ["Life"] = new JsonArray() }).AsObject();
        if (wild["Enabled"] is not JsonValue on || !on.TryGetValue(out bool lit) || !lit) return; // quem fez o mundo não quer bicho nele
        var species = Child(wild, "Species", () => JsonSerializer.SerializeToNode(Domain.Ecology.WildlifeRules.Default.Species)!).AsArray();
        var life = Child(wild, "Life", () => JsonSerializer.SerializeToNode(ScenarioRunner.WildAnimalSpeciesRules)!).AsArray();
        var known = species.Concat(life).Select(s => Text(s!["Species"])).ToHashSet(StringComparer.Ordinal);
        int before = species.Sum(s => Int(s!, "InitialCount")), born = 0;
        foreach (var beast in beasts["Species"]!.AsArray())
        {
            if (known.Contains(Text(beast!["Species"]))) continue;
            var body = beast.DeepClone().AsObject();
            var habitat = Child(body, "Habitat", () => new JsonObject()).AsObject();
            habitat["Areas"] = new JsonArray(new JsonObject { ["X"] = at.X, ["Y"] = at.Y, ["Width"] = at.Width, ["Height"] = at.Height });
            species.Add(body);
            life.Add(beasts["Life"]!.AsArray().First(l => Text(l!["Species"]) == Text(beast["Species"]))!.DeepClone());
            born += Int(body, "InitialCount");
        }

        // o pasto do começo se reparte entre todos os bichos: cresce na mesma conta, para ninguém de fora passar fome
        if (born == 0) return;
        int had = wild["InitialPasture"] is { } given ? Number(given) ?? 0 : Domain.Ecology.WildlifeRules.Default.InitialPasture, each = Math.Max(Int(beasts, "PasturePerBeast"), before > 0 ? had / before : 0);
        wild["InitialPasture"] = Math.Min(2000, each * (before + born));
    }

    /// <summary>No relevo contínuo a reserva é o maior quadrado de chão quase todo livre, longe da cidade e dos outros lugares.</summary>
    private static Rect? Wild(JsonObject recipe, IReadOnlyList<Domain.Geography.CellCoord> near, int width, int height, Func<Rect, int> bad, Func<Rect, bool> free)
    {
        if (recipe["Beasts"] is not JsonObject beasts) return null;
        for (int side = Int(beasts, "Side"); side >= Int(beasts, "Side") / 2; side -= 4)
            foreach (var c in near)
            {
                var square = new Rect(c.X, c.Y, side, side);
                if (c.X + side < width && c.Y + side < height && bad(square) * 2 <= side * side && free(square)) return square;
            }

        return null;
    }
}
