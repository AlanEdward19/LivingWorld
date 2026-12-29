using System.Globalization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Crafts;

/// <summary>#218: a obra que entrega a técnica: a reforma pronta, a primeira tentativa que vira tecnologia e a casa nova já feita com o
/// que a cidade sabe e a família pode.</summary>
internal static class BuildingCraftWorks
{
    /// <summary>A reforma acabou: a parte passa a ser a nova e, se era a primeira do lugar, a cidade aprendeu a fazê-la.</summary>
    internal static void Finished(WorldState world, TickContext ctx, BuildWork work, Building building, long done)
    {
        var fit = work.Fit!;
        if (fit.Floors > 0 && building.Shape is { } shape)
        {
            var taller = building.Reshaped(shape with { Floors = Math.Min(BuildingShape.MaxFloors, shape.Floors + fit.Floors) });
            world.ReplaceBuilding(building, taller);
            building = taller;
        }
        (building.Fabric ??= new BuildingFabric()).Set(new FabricPart { Part = fit.Part!, Level = fit.Level, Tech = fit.Tech, DoneTick = ctx.CurrentTick });
        world.TouchBuildings();
        long improved = Log(ctx, building, work.Household, fit.Part!, fit.Level, fit.Tech, fit.Trial is not null ? "tentativa" : "reforma", done);
        if (fit.Trial is { } trial) Learned(world, ctx, new CityId(work.City), fit.Part!, fit.Level, trial, improved);
    }

    private static long Log(TickContext ctx, Building building, long household, string part, int level, string tech, string how, long cause) =>
        ctx.LogEvent(WorldEventKind.BuildingImproved, $"{building.Id.Value}|{household}|{part}|{level}|{tech}|{how}",
            sourceSystem: BuildingCraftSystem.SystemName, causeEventId: cause > 0 ? cause : null);

    internal static void Learned(WorldState world, TickContext ctx, CityId city, string key, int level, string trial, long cause)
    {
        if (world.StreetRules.Crafts is not { } rules || rules.Parts.FirstOrDefault(p => p.Key == key) is not { } part) return;
        var adopter = world.FindActiveCity(city)?.Id ?? city;
        if (BuildingCraft.Known(world, rules, adopter, part, double.MaxValue).Level >= level) return; // aprendeu de outra cidade enquanto tentava
        var pieces = trial.Split('|');
        var culture = new CultureId(int.Parse(pieces[0], CultureInfo.InvariantCulture));
        var vector = new TechnologyVector(pieces[1].Split('.').Select(a => int.Parse(a, CultureInfo.InvariantCulture)).ToArray());
        var born = new Technology(culture, BuildingCraft.CategoryOf(part), vector, ctx.CurrentTick, city, null, [adopter]);
        world.AddTechnology(born);
        ctx.LogEvent(WorldEventKind.TechnologyDiscovered, $"{city.Value}|{culture.Id}|{vector.Key}|", sourceSystem: Streets.PavingTechniqueSystem.SystemName,
            causeEventId: cause > 0 ? cause : null);
        Naming.Denominating.AtBirth(world, ctx, born); // #61
    }

    /// <summary>A casa nova: cada parte no melhor nível da cidade que vale o custo e cabe no que sobra da moeda da família, da que mais
    /// rende à que menos rende. Vazio = a casa de sempre.</summary>
    internal static (List<FabricPart> Parts, long Hours, long Units) ForNewHouse(WorldState world, City city, CellCoord at, int people, long budget)
    {
        var parts = new List<FabricPart>();
        long hours = 0, units = 0;
        if (BuildingCraft.RulesOf(world) is not { } rules) return (parts, 0, 0);
        double harsh = BuildingCraft.Harshness(world, rules, at), left = budget, hand = BuildingCraft.HandOf(world, city.Id);
        var offers = new List<(double Net, double Cost, long Hours, long Units, FabricPart Made)>();
        foreach (var part in rules.Parts)
        {
            var (level, tech) = BuildingCraft.Known(world, rules, city.Id, part, hand);
            if (level == 0) continue;
            var (h, u, cost) = BuildingCraft.CostOf(world, part, level);
            double net = BuildingCraft.YearlyValue(world, rules, part with { Floors = 0 }, 0, level, people, 1, harsh, 0) * world.StreetRules.PaybackYears - cost;
            if (net > 0) offers.Add((net, cost, h, u, new FabricPart { Part = part.Key, Level = level, Tech = tech }));
        }
        foreach (var offer in offers.OrderByDescending(o => o.Net).ThenBy(o => o.Made.Part, StringComparer.Ordinal))
        {
            if (offer.Cost / 2 > left) continue; // metade a jornal, metade o braço da família e de quem ajuda
            left -= offer.Cost / 2;
            (hours, units) = (hours + offer.Hours, units + offer.Units);
            parts.Add(offer.Made);
        }
        return (parts, hours, units);
    }

    /// <summary>As casas que o mundo já traz prontas (#183): foram feitas pelos de antes, com o que a época sabe (<c>Known</c>), cada uma com a sua
    /// idade sorteada, por isso umas já pedem reforma. Sem técnica sabida no começo, nada.</summary>
    internal static void Inherited(WorldState world)
    {
        if (world.Technologies.Count == 0 || BuildingCraft.RulesOf(world) is not { } rules) return;
        bool any = false;
        foreach (var building in world.Buildings)
        {
            if (!CityOccupancy.IsDwelling(world, building.BuildingTypeId)) continue;
            long age = (long)(world.Rng.DrawFor("inherited-house", building.Id.Value) * rules.LifeYears * world.Calendar.HoursPerYear);
            foreach (var part in rules.Parts)
            {
                var (level, tech) = BuildingCraft.Known(world, rules, building.City, part, double.MaxValue);
                if (level == 0) continue;
                (building.Fabric ??= new BuildingFabric()).Set(new FabricPart { Part = part.Key, Level = level, Tech = tech, DoneTick = world.CurrentDate.TotalHours - age });
                any = true;
            }
        }
        if (any) world.TouchBuildings();
    }

    /// <summary>A casa nova ficou pronta com a técnica escolhida ao abrir a obra.</summary>
    internal static void Built(WorldState world, TickContext ctx, BuildWork work, Building building, long done)
    {
        if (work.Fabric is not { Count: > 0 } parts) return;
        building.Fabric = new BuildingFabric();
        foreach (var part in parts)
        {
            part.DoneTick = ctx.CurrentTick;
            building.Fabric.Set(part);
            Log(ctx, building, work.Household, part.Part, part.Level, part.Tech, "casa-nova", done);
        }
        world.TouchBuildings();
    }

    /// <summary>O que a técnica de uma casa vale por ano a quem for morar nela (a escolha entre casas vazias a leva em conta).</summary>
    internal static double Worth(WorldState world, Building building, int people)
    {
        if (building.Fabric is null || building.Position is not { } at || world.StreetRules.Crafts is not { } rules) return 0;
        double days = BuildingCraft.Shelter(world, building) * rules.ShelterDaysPerYear * BuildingCraft.Harshness(world, rules, at)
            + BuildingCraft.Air(world, building) * rules.AirDaysPerYear;
        return people * days * Streets.PavingDecision.DayWage(world);
    }
}
