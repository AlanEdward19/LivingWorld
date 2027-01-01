using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Catalogs;

/// <summary>Caça e celeiro (#167) no cliente com nome e número: quem caçou o quê, quem se feriu, o que o dono do celeiro resolveu. Nulo para os outros eventos.</summary>
public static class WildlifeEventNarrator
{
    public static string? Describe(WorldState world, WorldEvent evt)
    {
        var f = evt.Payload.Split('|');
        string Who(int i) => i < f.Length && long.TryParse(f[i], out long id)
            ? world.FindNpc(new NpcId(id))?.Name ?? world.ColdArchive.Lookup(id)?.Name ?? $"#{id}" : "alguém";
        return evt.Kind switch
        {
            WorldEventKind.AnimalHunted when f.Length >= 4 => $"{Who(1)} caçou {Species(world, f[2])}: {f[3]} {(f[3] == "1" ? "porção" : "porções")} de carne",
            WorldEventKind.HuntingAccident when f.Length >= 2 => $"{Who(0)} voltou da caça com ferimentos, perdeu {f[1]} de saúde",
            WorldEventKind.GranarySale when f.Length >= 5 && long.TryParse(f[1], out long kept) =>
                $"O celeiro guardou {(kept == 0 ? "só até a próxima colheita" : $"{(kept * 12 / 1000.0).ToString("0", CultureInfo.InvariantCulture)} meses além da próxima colheita")}; "
                + $"vendeu {f[3]} às casas e {f[4]} para ração e cerveja",
            _ => null,
        };
    }

    private static string Species(WorldState world, string id) =>
        LivingWorld.Simulation.Wildlife.AnimalBody.BodyOf(world, id)?.Title ?? id switch { "rabbit" => "um coelho", "wolf" => "um lobo", _ => id };
}
