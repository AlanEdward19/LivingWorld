using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o lugar e a hora como o jornal os diz. O motor guarda o tipo do estabelecimento mais perto; o nome dele é do mundo.</summary>
internal static class PressPlaces
{
    private const int DoorCells = 5, NearCells = 25;

    internal static (string Spot, int Of) At(WorldState world, PressLead lead)
    {
        var at = new CellCoord(lead.X, lead.Y);
        int type = -1;
        double least = double.MaxValue;
        foreach (var shop in world.Workplaces)
            if (!shop.Closed && shop.City.Value == lead.City && Scenes.Cells(at, shop.Location) is var far && far < least) (type, least) = (shop.LocationType.Id, far);
        if (least <= DoorCells) return ("door", type);
        if (world.FindCity(new CityId(lead.City)) is { } city && CityStreets.Of(world, city) is var net && net.IndexOf(at) is >= 0 and var i && net.InSquare(i)) return ("square", 0);
        return least <= NearCells ? ("near", type) : ("street", 0);
    }

    /// <summary>«perto do Mercado da Avenida», «na praça», «numa rua».</summary>
    internal static string Say(WorldState world, PressWords words, PressArticle a, bool en, Func<int, string?>? place)
    {
        string spot = a.Spot ?? "street";
        string? name = spot is "door" or "near" ? place?.Invoke(a.SpotOf) ?? world.DeclaredNames?.LocationTypes?.GetValueOrDefault(a.SpotOf) : null;
        foreach (var city in world.Cities) // «Venda de Outra Cidade» é o nome do ramo lá, e não o desta loja
            if (name is not null && city.Id.Value != a.City && city.Name.Length > 0 && name.Contains(city.Name, StringComparison.Ordinal)) name = null;
        if (name is null && spot is ("door" or "near")) spot = "street";
        var text = words.Words[$"at-{spot}"];
        return name is null ? en ? text.En : text.Pt : (en ? text.En : text.Pt).Replace("{nome}", en ? name : $"{Article(words, name)} {name}", StringComparison.Ordinal);
    }

    /// <summary>«do» ou «da»: pela primeira palavra do nome.</summary>
    private static string Article(PressWords words, string name)
    {
        string first = name.Split(' ')[0].ToLowerInvariant();
        bool many = first.EndsWith('s'), she = first.TrimEnd('s').EndsWith('a') || first.EndsWith("ção", StringComparison.Ordinal) || first.EndsWith("dade", StringComparison.Ordinal) || first is "lanchonete";
        return (she ? "da" : "do") + (many ? "s" : "");
    }

    internal static string Hour(WorldState world, PressWords words, long ms, bool en)
    {
        int h = (int)(ms / WorldMillis.PerHour % world.Calendar.HoursPerDay) * 24 / world.Calendar.HoursPerDay;
        var text = words.Words[h switch { 0 => "hour-midnight", 1 => "hour-one", 12 => "hour-noon", _ => "hour" }];
        string shown = en ? $"{(h % 12 == 0 ? 12 : h % 12)} {(h < 12 ? "am" : "pm")}" : h.ToString(CultureInfo.InvariantCulture);
        return (en ? text.En : text.Pt).Replace("{h}", shown, StringComparison.Ordinal);
    }
}
