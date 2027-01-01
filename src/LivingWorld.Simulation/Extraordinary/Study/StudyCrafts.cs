using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a oficina. Cada peça leva madeira (comprada na cidade, ou colhida do mato onde ninguém a vende) e uma parte que uma fera viva dá; quem trabalhou ontem faz as de hoje. Sem gente, sem
/// madeira ou sem fera, a prateleira esvazia, e quem quer a peça espera.</summary>
internal static class StudyCrafts
{
    /// <summary>A prateleira da peça; no primeiro dia ela já está cheia.</summary>
    private static List<string> Shelf(WorldState world, StudyCraft craft)
    {
        var shelves = StudySocietyLife.Commons(world).Shelves ??= new(StringComparer.Ordinal);
        if (shelves.TryGetValue(craft.Artifact, out var shelf)) return shelf;
        shelf = [];
        for (int i = 0; i < craft.Keep; i++) shelf.Add(craft.Parts.Count == 0 ? "" : craft.Parts[i % craft.Parts.Count].Name);
        return shelves[craft.Artifact] = shelf;
    }

    internal static int Ready(WorldState world, StudyCraft craft) =>
        world.PowerStudy?.Commons?.Shelves?.TryGetValue(craft.Artifact, out var shelf) == true ? shelf.Count : craft.Keep;

    /// <summary>Por que não há nenhuma para levar; nulo se há, ou se esta peça não sai de oficina (ou o mundo não tem a dela, e a encomenda vem de fora).</summary>
    internal static string? Missing(WorldState world, string artifact)
    {
        if (StudySocietyLife.Rules(world)?.Craft(artifact) is not { } craft || Ready(world, craft) > 0 || Shop(world, craft) is not { } shop) return null;
        return shop.Employees.Count == 0 ? "a prateleira está vazia, e não há ninguém na oficina para fazer outra"
            : Living(world, craft).Count == 0 && craft.Parts.Count > 0 ? "a prateleira está vazia, e falta a parte que só uma fera viva dá" : "a prateleira está vazia; a próxima sai amanhã";
    }

    /// <summary>Tira uma da prateleira e diz a parte que ela leva; nulo se a peça não sai de oficina.</summary>
    internal static string? Take(WorldState world, TickContext ctx, string artifact, long buyer)
    {
        if (StudySocietyLife.Rules(world)?.Craft(artifact) is not { } craft || Shop(world, craft) is null || Shelf(world, craft) is not { Count: > 0 } shelf) return null;
        int at = (int)(ctx.OneShot($"study-shelf-{artifact}-{buyer}-{ctx.CurrentTick}").NextDouble() * shelf.Count);
        string part = shelf[at];
        shelf.RemoveAt(at);
        return part;
    }

    private static Workplace? Shop(WorldState world, StudyCraft craft)
    {
        foreach (var place in world.Workplaces) if (!place.Closed && place.LocationType.Id == craft.Place) return place;
        return null;
    }

    /// <summary>As partes que alguma fera viva ainda dá.</summary>
    private static List<StudyPart> Living(WorldState world, StudyCraft craft)
    {
        var alive = new HashSet<string>(StringComparer.Ordinal);
        foreach (var animal in world.Fauna) if (animal.IsAlive) alive.Add(animal.Species);
        return [.. craft.Parts.Where(p => alive.Contains(p.Beast))];
    }

    internal static void Daily(WorldState world, TickContext ctx, StudySociety society, List<Workplace> places)
    {
        foreach (var craft in society.Crafts ?? [])
        {
            if (places.Find(p => p.LocationType.Id == craft.Place) is not { } shop) continue;
            var shelf = Shelf(world, craft);
            int hands = shop.Employees.Count(e => StudyPeople.Of(world, e) is { Shift: > 0 });
            int make = Math.Min(hands * craft.PerDay, craft.Keep - shelf.Count);
            if (make <= 0) continue;
            var parts = Living(world, craft);
            if (craft.Parts.Count > 0 && parts.Count == 0) continue;
            var draw = ctx.OneShot($"study-craft-{craft.Artifact}-{ctx.CurrentTick}");
            for (int i = 0; i < make && Wood(world, craft, shop); i++) shelf.Add(parts.Count == 0 ? "" : parts[(int)(draw.NextDouble() * parts.Count)].Name);
        }
    }

    /// <summary>Uma medida da matéria: da própria loja, comprada de quem a vende na cidade, ou, num lugar em que ninguém a vende, um galho de planta viva.</summary>
    private static bool Wood(WorldState world, StudyCraft craft, Workplace shop)
    {
        var resource = new ResourceType(craft.Resource);
        if (craft.Resource > 0 && shop.Stock.GetValueOrDefault(resource) == 0)
        {
            var sellers = world.Workplaces.Where(w => w != shop && w.City == shop.City && !w.Closed && w.Stock.GetValueOrDefault(resource) > 0).OrderBy(w => w.Id.Value).ToList();
            if (sellers.Count == 0) return world.Flora.Count > 0;
            if (InputSupplySystem.Buy(world.EconomyRules, sellers, shop, resource, 1, shop.Treasury, out var paid) <= 0) return false;
            shop.TryDebitTreasury(paid);
        }
        else if (craft.Resource > 0) shop.Withdraw(resource, 1);
        else return world.Flora.Count > 0;
        world.RecordResourceConsumed(resource, 1);
        return true;
    }
}
