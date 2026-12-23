using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>#194: a obra do poço e do chafariz e o conserto deles, na mesma lista e pelas mesmas horas de gente das outras obras
/// (<see cref="BuildWork"/>): a família, os parentes e os vizinhos ajudam no do quintal, o diarista recebe, o material vem de carga em carga e
/// o tempo ruim para tudo. Sem canteiro de prédio: ele ocupa uma célula do quintal ou da beira da rua.</summary>
internal static class WellWorks
{
    public static BuildWork Open(WorldState world, TickContext ctx, City city, WellPlan plan, string? prototype = null)
    {
        long hours = plan.Hours;
        if (prototype is not null) hours += hours * world.StreetRules.Wells!.TrialExtraPm / 1000;
        return Begin(world, ctx, city, plan.Kind, plan.Cell.X, plan.Cell.Y, plan.Home?.Id.Value ?? -1, plan.Home?.Dwelling?.Value ?? -1,
            plan.Home?.Head.Value ?? -1, hours, plan.Material, plan.DepthM, repairs: null, prototype,
            $"{plan.Home?.Id.Value ?? -1}|{hours}|{plan.DepthM}|{(long)Math.Round(plan.SavedHoursPerYear)}|{plan.Cost}");
    }

    private static BuildWork Begin(WorldState world, TickContext ctx, City city, WellKind kind, int x, int y, long household, long building, long owner,
        long hours, int material, int depth, long? repairs, string? prototype, string payload)
    {
        var ground = world.Ground!;
        var work = new BuildWork
        {
            Id = ground.NextWorkId++,
            City = city.Id.Value,
            Kind = kind == WellKind.Fountain ? BuildKind.Fountain : BuildKind.Well,
            Building = building,
            X = x,
            Y = y,
            Household = household,
            Owner = owner,
            HoursTotal = Math.Max(1, hours),
            HoursLeft = Math.Max(1, hours),
            StartTick = ctx.CurrentTick,
            LastProgressTick = ctx.CurrentTick,
            DepthM = depth,
            Repairs = repairs,
            Prototype = prototype,
        };
        WorkMaterial.Plan(world, work);
        if (work.MaterialNeeded > 0) work.MaterialNeeded = material;
        ground.Builds.Add(work);
        work.StartEventId = WorkEvents.Log(ctx, WorldEventKind.BuildWorkStarted, work.Id, work.City, BuildWorks.TypeOf(work), x, y,
            repairs is null ? payload : payload + "|conserto");
        if (world.StreetRules.HelpersBuild) BuildWorks.RefreshHelpers(world, work);
        SiteWork.Touch(world);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        return work;
    }

    /// <summary>Quem vai tirar água desta obra da cidade e por isso ajuda nela: os moradores das casas para quem a ida fica mais curta, com o
    /// interesse de cada um (a parte da ida que ele deixa de andar); no conserto, os das casas que tiram dali.</summary>
    public static IEnumerable<(Npc Npc, double Bond)> Users(WorldState world, BuildWork work)
    {
        var site = new CellCoord(work.X, work.Y);
        foreach (var home in world.Households)
        {
            if (home.City.Value != work.City || home.IsEmpty || home.IsHomeless
                || LivingWorld.Simulation.Economy.Supply.WaterFetch.SourceOf(world, home) is not { Own: false } source) continue;
            double bond = work.Repairs is { } id ? source.Well?.Id == id ? 1 : 0
                : source.Hours <= 0 ? 0 : 1 - StreetRoutes.CostOf(world, home.Location, site).Cost / source.Hours;
            if (!(bond > 0)) continue;
            foreach (var member in home.Members)
                if (world.FindNpc(member) is { IsAlive: true } npc && npc.City == home.City) yield return (npc, bond);
        }
    }

    /// <summary>A obra acabou: o poço passa a dar água (ou volta à condição cheia, no conserto); o primeiro da cidade ensina a cavar.</summary>
    public static void Finished(WorldState world, TickContext ctx, BuildWork work, long eventId)
    {
        var ground = world.Ground!;
        if (work.Repairs is { } id)
        {
            if (ground.Wells?.Find(w => w.Id == id) is not { } mended) return; // sumiu enquanto a turma consertava
            mended.Condition = 1000;
            mended.DecayRest = 0;
        }
        else
        {
            var kind = work.Kind == BuildKind.Fountain ? WellKind.Fountain : WellKind.Well;
            var well = new Well
            {
                Id = work.Id,
                City = work.City,
                Kind = kind,
                X = work.X,
                Y = work.Y,
                Building = work.Building,
                DepthM = work.DepthM,
                Hours = work.HoursTotal,
                Level = WellSources.TripUnits(world) * 2L, // a água começa a minar no fundo; o resto enche com os dias
                BuiltTick = ctx.CurrentTick,
                EventId = eventId,
            };
            (ground.Wells ??= []).Add(well);
            WellSystem.Decide(world, well);
            if (work.Prototype is { } trial) WellTechnique.Learned(world, ctx, new CityId(work.City), trial);
        }
        WellSources.Changed(world);
    }

    /// <summary>O dono (ou a cidade) manda consertar o poço gasto quando o que ele poupa ainda vale o conserto e há com que pagar. Verdadeiro
    /// se a obra abriu.</summary>
    public static bool TryRepair(WorldState world, TickContext ctx, City city, Well well, List<WaterUse> uses)
    {
        var rules = world.StreetRules.Wells!;
        var owner = WellSources.Owner(world, well);
        if (owner is null && !well.IsPublic) return false; // casa vazia: ninguém cuida
        if (owner is not null && !BuildWorks.CanOrder(world, owner)) return false; // só crianças em casa: ninguém encomenda
        if (owner is not null)
            foreach (var other in world.Ground!.Builds) if (other.Household == owner.Id.Value) return false; // já tem obra em casa
        long worn = 1000 - well.Condition;
        long hours = Math.Max(1, well.Hours * worn * rules.RepairCostPm / 1_000_000);
        int material = (int)Math.Max(1, well.DepthM * rules.MaterialPerMeter * worn * rules.RepairCostPm / 1_000_000);
        long cost = WellDecision.CostOf(world, hours, material);
        double saved = 0;
        foreach (var use in uses)
        {
            if (!ReferenceEquals(use.Source.Well, well)) continue;
            // sem ele, a casa iria à água da natureza: o que a ida dela custaria a mais por ano
            double without = LivingWorld.Simulation.Economy.Supply.WaterFetch.SourceFor(world, use.Home.Location) is { } spring
                ? 2 * StreetRoutes.CostOf(world, use.Home.Location, spring.Cell).Cost + rules.SpringDrawHours : world.NaturalWaterRules.Fetch.MaxWalkHours * 2;
            saved += use.TripsPerYear * Math.Max(0, without - use.HoursPerTrip);
        }
        if (well.Dry && saved <= 0) saved = owner is null ? cost : 0; // o da cidade que secou de gasto volta a servir a quem ele servia
        if (WellDecision.Worth(world, saved) < cost) return false;
        if (well.IsPublic && city.Treasury.Amount < cost) return false;
        Begin(world, ctx, city, well.Kind, well.X, well.Y, owner?.Id.Value ?? -1, well.Building, owner?.Head.Value ?? -1, hours, material, well.DepthM,
            well.Id, prototype: null, $"{owner?.Id.Value ?? -1}|{hours}|{well.DepthM}|{(long)Math.Round(saved)}|{cost}");
        return true;
    }
}
