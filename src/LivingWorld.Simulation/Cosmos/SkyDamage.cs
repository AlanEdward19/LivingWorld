using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#688: as consequências do céu, sempre pelos sistemas que já existem (#739: também a oficina, a mata, os bichos e o ozônio): a morte por <see cref="NpcDeath"/> (herança, luto, órfãos), a
/// casa perdida pelo sem-teto que a cidade reabriga, a comida queimada pelo estoque, o frio pelo tempo do dia e pela safra.</summary>
internal static class SkyDamage
{
    private const string Source = CosmosSystem.SystemName;

    /// <summary>Onde o mapa do mundo está no planeta.</summary>
    public static (double Lat, double Lon) Site(WorldState world) => (world.Place.LatitudeDeg, world.Place.LongitudeDeg);

    /// <summary>A lat/lon de uma célula: o meio do mapa é o lugar do mundo, linha para baixo é sul.</summary>
    internal static (double Lat, double Lon) At(WorldState world, (double Lat, double Lon) site, double radiusKm, CellCoord cell)
    {
        double degPerCell = WorldScale.CellMeters / 1000 / radiusKm / CosmosMath.TwoPi * 360;
        double lat = site.Lat - (cell.Y - world.Map.Height / 2.0) * degPerCell;
        double shrink = Math.Max(0.01, DeterministicMath.CosTurns(site.Lat / 360));
        return (lat, site.Lon + (cell.X - world.Map.Width / 2.0) * degPerCell / shrink);
    }

    /// <summary>O inverso de <see cref="At"/>: a célula de um ponto do planeta; nulo = fora do mapa.</summary>
    internal static CellCoord? CellOf(WorldState world, double radiusKm, double lat, double lon)
    {
        var site = Site(world);
        var origin = At(world, site, radiusKm, default);
        var step = At(world, site, radiusKm, new CellCoord(1, 1));
        double east = (lon - origin.Lon) % 360;
        if (east > 180) east -= 360; else if (east < -180) east += 360;
        double x = Math.Round(east / (step.Lon - origin.Lon)), y = Math.Round((lat - origin.Lat) / (step.Lat - origin.Lat));
        return x >= 0 && y >= 0 && x < world.Map.Width && y < world.Map.Height ? new CellCoord((int)x, (int)y) : null;
    }

    /// <summary>Todos os vivos com idade de reparar no céu sentem <paramref name="impact"/>, menos quem sabe explicar o que viu.</summary>
    public static void Feel(WorldState world, long tick, LifeEventKind kind, LifeEventImpact impact, OmenRules omens, Func<Npc, double> strength)
    {
        long grown = 3L * world.Calendar.HoursPerYear;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (tick - npc.BirthDate.TotalHours < grown) continue;
            double scale = strength(npc);
            if (kind == LifeEventKind.SkySign && omens.KnowledgeSkill is { } skill)
                scale *= 1 - omens.KnowledgeCalm * Math.Clamp(npc.Skills.Get(new SkillType(skill)) / 100.0, 0, 1);
            if (scale > 0) PsycheMechanic.Experience(world, npc, kind, 0, tick, scale, impact);
        }
    }

    /// <summary>O corpo cai: mata, derruba e queima pela distância de cada um, e levanta a poeira. Devolve quando o ar volta a ficar limpo (nulo =
    /// não sobe poeira que esfrie).</summary>
    public static long? Strike(WorldState world, TickContext ctx, CosmosWorld cosmos, CosmosEvent e)
    {
        var effects = cosmos.Rules.Events.Impacts.Effects;
        var site = Site(world);
        double radius = cosmos.World.RadiusKm, energy = e.Magnitude, cooling = e.Data.CoolingC ?? 0;
        double DistanceKm(CellCoord cell)
        {
            var (lat, lon) = At(world, site, radius, cell);
            return ImpactPhysics.GroundKm(radius, lat, lon, e.Lat!.Value, e.Lon!.Value);
        }
        (double Pressure, double Heat) Hit(CellCoord cell)
        {
            double km = DistanceKm(cell);
            return (ImpactPhysics.PressureKPa(energy, km), ImpactPhysics.HeatKJ(effects, energy, km, radius));
        }
        double here = ImpactPhysics.GroundKm(radius, site.Lat, site.Lon, e.Lat!.Value, e.Lon!.Value);
        // quem está longe de tudo não gasta uma conta por pessoa: 1 kPa quebra vidraça, é o que se sente
        bool felt = ImpactPhysics.PressureKPa(energy, Math.Max(0, here - 100)) >= 1;
        if (!felt && cooling <= 0) return null;

        long cause = ctx.LogEvent(WorldEventKind.AsteroidImpact, FormattableString.Invariant($"{e.Id}|{energy:0.###}|{here:0.#}|{(int)Math.Round(cooling * 100)}"), Source);
        if (felt)
        {
            foreach (var npc in world.AliveNpcIndex.Alive.ToList())
            {
                if (!npc.IsAlive) continue;
                var (pressure, heat) = Hit(npc.CurrentLocation);
                double live = 1 - ImpactPhysics.Curve(effects.DeathsByPressure, pressure);
                if (npc.Interior is null) live *= 1 - ImpactPhysics.Curve(effects.DeathsByHeat, heat);
                if (live < 1 && ctx.OneShot($"{e.Id}-npc-{npc.Id.Value}").NextDouble() >= live) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "impacto");
            }
            Ruin(world, ctx, e.Id, cause, cell =>
            {
                var (pressure, heat) = Hit(cell);
                return (ImpactPhysics.Curve(effects.HousesByPressure, pressure), ImpactPhysics.Curve(effects.FiresByHeat, heat));
            });
            Wilds(world, ctx, e.Id, cause, cell =>
            {
                var (pressure, heat) = Hit(cell);
                return 1 - (1 - ImpactPhysics.Curve(effects.HousesByPressure, pressure)) * (1 - ImpactPhysics.Curve(effects.FiresByHeat, heat));
            }, cell =>
            {
                var (pressure, heat) = Hit(cell);
                return 1 - (1 - ImpactPhysics.Curve(effects.DeathsByPressure, pressure)) * (1 - ImpactPhysics.Curve(effects.DeathsByHeat, heat));
            });
            Feel(world, ctx.CurrentTick, LifeEventKind.SkyStruck, cosmos.Rules.Events.Omens.Struck, cosmos.Rules.Events.Omens,
                npc => Math.Clamp(Hit(npc.CurrentLocation).Pressure / 7, 0, 1)); // 7 kPa já derruba gente
        }
        if (cooling <= 0) return null;
        (world.SkyBook().Dust ??= []).Add(new DustVeil { Id = e.Id, StartMs = e.StartMs, PeakCenti = (int)Math.Round(cooling * 100) });
        // o ar está limpo quando sobra menos de um décimo de grau
        return e.StartMs + (long)(effects.DustDecayDays * Math.Max(1, CosmosMath.Log(cooling * 10)) * CosmosEvents.DayMs);
    }

    /// <summary>Derruba e queima pela chance de cada lugar: casa, estoque e lavoura. <paramref name="inside"/> diz o que houve com quem estava numa casa que caiu
    /// (nulo: só sai dela); <paramref name="fireCause"/> é o nome da causa no incêndio (#210).</summary>
    internal static void Ruin(WorldState world, TickContext ctx, string id, long cause, Func<CellCoord, (double Fall, double Burn)> chance, Action<Npc>? inside = null, string source = Source, string fireCause = "impacto")
    {
        // #739: a casa some do mapa; a oficina, o celeiro e o prédio público ficam em ruína no lugar até quem trabalha neles os consertar, e isso é do bloco Fire: sem ele, ficam de pé
        var working = world.Workplaces.Where(w => w.Building is not null).Select(w => w.Building!.Value).ToHashSet();
        var homes = world.Households.Where(h => h.Dwelling is not null).OrderBy(h => h.Id.Value).ToLookup(h => h.Dwelling!.Value);
        foreach (var building in world.Buildings.OrderBy(b => b.Id.Value).ToList())
        {
            if (building.Position is not { } at || building.UnderWork is not null) continue;
            bool house = !working.Contains(building.Id) && IsHome(world, building, homes.Contains(building.Id));
            if (!house && (world.Fire is not { } ledger || ledger.DamageOf(building.Id.Value) >= world.FireRules!.RuinPm)) continue;
            var (fall, burn) = chance(at);
            if (fall <= 0 && burn <= 0) continue;
            var rng = ctx.OneShot($"{id}-house-{building.Id.Value}");
            bool blast = rng.NextDouble() < fall, fire = rng.NextDouble() < burn;
            if (!blast && !fire) continue;
            // #210: com o incêndio ligado a casa queima de verdade, e quem está dentro é do fogo: acorda, corre ou se fere (o inside é só de quem estava na que caiu)
            if (!blast && (world.Fire?.OfBuilding(building.Id.Value) is not null
                || LivingWorld.Simulation.Fire.Fires.IgniteBuilding(world, ctx, fireCause, building, world.FireRules?.ImpactHeatPm, cause) is not null)) continue;
            if (!house)
            {
                if (blast) LivingWorld.Simulation.Fire.FireLosses.Collapse(world, ctx, building, source, cause);
                continue;
            }
            // de hora em hora ninguém tem o interior marcado: em casa é estar na célula dela
            var resting = inside is null ? [] : homes[building.Id].SelectMany(h => h.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && n.Interior is null && n.CurrentLocation == h.Location)).ToList();
            foreach (var household in homes[building.Id])
            {
                foreach (var (resource, amount) in household.Stock.OrderBy(s => s.Key.Id).ToList())
                    if (household.Withdraw(resource, amount).IsSuccess) Lose(ctx, household.Id.Value, resource.Id, amount);
                household.Evict(ctx.CurrentTick);
            }
            var home = world.AliveNpcIndex.Alive.Where(npc => npc.Interior?.Building == building.Id).ToList();
            foreach (var npc in home) npc.ExitBuilding();
            for (int piece = 0; world.Lights is { } lights && piece < lights.On.Count;)
                if (lights.On[piece].Building == building.Id.Value) world.SetLight(building.Id.Value, lights.On[piece].Piece, false); else piece++;
            world.RemoveBuilding(building);
            world.TouchBuildings();
            ctx.LogEvent(WorldEventKind.HouseDestroyed, $"{(blast ? "blast" : "fire")}|{building.Id.Value}|{building.City.Value}", source, cause);
            if (inside is not null) foreach (var npc in home.Concat(resting)) inside(npc);
        }

        foreach (var workplace in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (workplace.Stock.Count == 0) continue;
            double burn = chance(workplace.Location).Burn;
            if (burn <= 0 || ctx.OneShot($"{id}-stock-{workplace.Id.Value}").NextDouble() >= burn) continue;
            foreach (var (resource, amount) in workplace.Stock.OrderBy(s => s.Key.Id).ToList())
                if (amount > 0 && workplace.Withdraw(resource, amount).IsSuccess) Lose(ctx, workplace.Id.Value, resource.Id, amount);
        }

        foreach (var crop in world.CropBatches.OrderBy(c => c.Id.Value))
        {
            var (fall, burnt) = chance(crop.Plot);
            double lost = Math.Max(burnt, fall);
            long grain = crop.LoseStanding((long)(crop.Standing * lost)) + crop.TakeBarn((long)(crop.Barn * burnt)) + crop.TakeSeed((long)(crop.SeedReserve * burnt));
            if (grain > 0) Lose(ctx, crop.Id.Value, crop.CropResourceId, grain);
        }
    }

    /// <summary>#739: a mata e os bichos: a árvore que a onda deita ou o calor queima vira toco e volta a crescer no ritmo dela; o bicho está sempre ao ar livre.</summary>
    private static void Wilds(WorldState world, TickContext ctx, string id, long cause, Func<CellCoord, double> felled, Func<CellCoord, double> killed)
    {
        foreach (var animal in world.Fauna.Where(a => a.IsAlive).ToList())
            if (killed(animal.Position) is > 0 and var chance && ctx.OneShot($"{id}-animal-{animal.Id.Value}").NextDouble() < chance)
                Ecology.FaunaLifecycleSystem.Kill(world, ctx, animal, WorldEventKind.Death, source: Source);
        foreach (var plant in world.Flora.ToList())
            if (felled(plant.Position) is > 0 and var chance && ctx.OneShot($"{id}-plant-{plant.Id.Value}").NextDouble() < chance)
                Ecology.FloraLifecycleSystem.Kill(world, ctx, plant);

        var rng = ctx.OneShot($"{id}-woods");
        for (int y = 0; y < world.Map.Height; y++)
            for (int x = 0; x < world.Map.Width; x++)
                if (new CellCoord(x, y) is var cell && Players.PlayerNature.TreeAt(world, cell) is not null && felled(cell) is > 0 and var chance && rng.NextDouble() < chance)
                    Players.PlayerNature.Take(world, cell, ctx.CurrentMs, long.MaxValue);
    }

    /// <summary>#739: a luz de uma supernova perto chegou com a radiação: o ozônio que ela leva.</summary>
    public static void Irradiate(WorldState world, CosmosEvent e, double loss) =>
        (world.SkyBook().Ozone ??= []).Add(new OzoneLoss { Id = e.Id, StartMs = e.StartMs, Peak = (int)Math.Round(loss * 1e4) });

    /// <summary>#739: a chance por ano de morrer do sol sem ozônio, agora; 0 com o céu inteiro.</summary>
    public static double SunRisk(WorldState world, long ms) =>
        world.Sky?.Ozone is null || world.CosmosRules is not { } rules ? 0 : (rules.Events.Supernovae.Radiation ?? NovaRadiation.Usual).DeathsPerYear * world.OzoneMissing(ms);

    /// <summary>#739: um dia de sol sem ozônio: gente e bicho morrem a mais, e o buraco vai fechando.</summary>
    public static void Sunburn(WorldState world, TickContext ctx)
    {
        var rules = world.CosmosRules!.Events.Supernovae.Radiation ?? NovaRadiation.Usual;
        double chance = SunRisk(world, ctx.CurrentMs) * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
        if (chance > 0)
        {
            foreach (var npc in world.AliveNpcIndex.Alive.ToList())
                if (npc.IsAlive && ctx.DrawFor("sky-radiation", unchecked(npc.Id.Value * 1_000_003L + ctx.CurrentTick)) < chance) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "radiacao");
            foreach (var animal in world.Fauna.Where(a => a.IsAlive).ToList())
                if (ctx.DrawFor("sky-radiation-animal", unchecked(animal.Id.Value * 1_000_003L + ctx.CurrentTick)) < chance)
                    Ecology.FaunaLifecycleSystem.Kill(world, ctx, animal, WorldEventKind.Death, source: Source);
        }

        var sky = world.SkyBook();
        sky.Ozone!.RemoveAll(o => rules.LossAfter(o.Peak / 1e4, (ctx.CurrentMs - o.StartMs) / CosmosEvents.DayMs) < 0.01);
        if (sky.Ozone.Count == 0) sky.Ozone = null;
    }

    private static bool IsHome(WorldState world, Building building, bool lived) =>
        lived || building.BuildingTypeId == LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId;

    private static void Lose(TickContext ctx, long owner, int resource, long amount) =>
        ctx.LogEvent(WorldEventKind.ResourceLost, string.Create(CultureInfo.InvariantCulture, $"{owner}|{resource}|{amount}"), Source);

    /// <summary>O planeta do mundo, ou a estrela dele, acabou: ninguém sobrevive.</summary>
    public static void Doom(WorldState world, TickContext ctx, CosmosEvent e)
    {
        ctx.LogEvent(WorldEventKind.WorldEnded, $"{e.Id}|{e.Data.Type}", Source);
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
            if (npc.IsAlive) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "fim-do-mundo");
    }

    /// <summary>A rede cai: apaga o que está aceso. Falso = não há rede neste mundo (nem luz acesa, nem objeto que dependa dela).</summary>
    public static bool Blackout(WorldState world, long now, double hours)
    {
        if (world.ObjectCatalog is not { } catalog || world.CosmosRules!.Events.Storms.GridUses is not { Count: > 0 } grid) return false;
        if (!catalog.Objects.Any(o => o.Uses?.Any(u => grid.Contains(u.Id) || u.Toggle is { } t && grid.Contains(t)) == true)) return false;
        world.SkyBook().BlackoutUntilMs = now + (long)(hours * WorldMillis.PerHour);
        if (grid.Contains("light:on"))
            while (world.Lights is { On.Count: > 0 } lights) world.SetLight(lights.On[0].Building, lights.On[0].Piece, false);
        return true;
    }

    /// <summary>A poeira que já assentou sai do livro.</summary>
    public static void ClearDust(WorldState world)
    {
        if (world.Sky?.Dust is not { } dust || world.CosmosRules is not { } rules) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var sky = world.SkyBook();
        dust.RemoveAll(v => ImpactPhysics.DustCooling(rules.Events.Impacts.Effects, v.PeakCenti / 100.0, (now - v.StartMs) / CosmosEvents.DayMs) <= 0.1001);
        if (dust.Count == 0) sky.Dust = null;
    }
}
