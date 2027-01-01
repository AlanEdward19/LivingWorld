using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Catalogs;

/// <summary>Caça e celeiro (#167) no cliente com nome e número: quem caçou o quê, quem se feriu, o que o dono do celeiro resolveu; e a batida de veículo (#1433). Nulo para os outros eventos.</summary>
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
            WorldEventKind.VehicleCrashed when f.Length >= 10 => $"{Who(0)} bateu com o veículo {(f[4] switch { "person" => $"em {Who(1)}", "vehicle" => "em outro veículo", "tree" => "numa árvore", "fence" => "numa cerca", "building" => "num prédio", _ => "saindo da pista" })}"
                + (f[6] switch { "sono" => ", com sono", "chuva" => ", na chuva", "noite" => ", no escuro", "pressa" => ", com pressa", "impericia" => ", por falta de prática", _ => ", distraído" })
                + (f[8] == "0" ? "" : $"; perdeu {f[8]} de saúde") + (f[9] switch { "pagou" => " e pagou o prejuízo", "deve" => " e ficou devendo o prejuízo", "fugiu" => " e foi embora sem responder", _ => "" }), // #1433
            _ => null,
        };
    }

    private static string Species(WorldState world, string id) =>
        LivingWorld.Simulation.Wildlife.AnimalBody.BodyOf(world, id)?.Title ?? id switch { "rabbit" => "um coelho", "wolf" => "um lobo", _ => id };
}
