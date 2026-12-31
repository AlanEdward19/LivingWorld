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
        var work = Draft(city, plan);
        if (prototype is not null) work.HoursTotal = work.HoursLeft += work.HoursLeft * world.StreetRules.Wells!.TrialExtraPm / 1000;
        work.Prototype = prototype;
        return Begin(world, ctx, work, plan.Material,
            $"{work.Household}|{work.HoursTotal}|{plan.DepthM}|{(long)Math.Round(plan.SavedHoursPerYear)}|{plan.Cost}");
    }

    /// <summary>A obra como seria, ainda fora da lista (para perguntar quem a faria).</summary>
    public static BuildWork Draft(City city, WellPlan plan) => Draft(city, plan.Kind, plan.Cell, plan.Home, plan.Home?.Dwelling?.Value ?? BuildWork.CityPays, plan.Hours, plan.DepthM);

    private static BuildWork Draft(City city, WellKind kind, CellCoord at, LivingWorld.Domain.Population.Family.Household? home, long building, long hours, int depth) => new()
    {
        City = city.Id.Value,
        Kind = kind == WellKind.Fountain ? BuildKind.Fountain : BuildKind.Well,
        Building = building,
        X = at.X,
        Y = at.Y,
        Household = home?.Id.Value ?? BuildWork.CityPays,
        Owner = home?.Head.Value ?? -1,
        HoursTotal = Math.Max(1, hours),
        HoursLeft = Math.Max(1, hours),
        DepthM = depth,
    };

    private static BuildWork Begin(WorldState world, TickContext ctx, BuildWork work, int material, string payload)
    {
        var ground = world.Ground!;
        work.Id = ground.NextWorkId++;
        work.StartTick = work.LastProgressTick = ctx.CurrentTick;
        WorkMaterial.Plan(world, work);
        if (work.MaterialNeeded > 0) work.MaterialNeeded = material;
        ground.Builds.Add(work);
        work.StartEventId = WorkEvents.Log(ctx, WorldEventKind.BuildWorkStarted, work.Id, work.City, BuildWorks.TypeOf(work), work.X, work.Y,
            work.Repairs is null ? payload : payload + "|conserto");
        if (world.StreetRules.HelpersBuild) BuildWorks.RefreshHelpers(world, work);
        SiteWork.Touch(world);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        return work;
    }

    // ---------------------------------------------------------------- quem a faria, e a obra largada

    /// <summary>Alguém faria esta obra hoje: a família, os parentes e os vizinhos que ajudam, ou um diarista que aceita o jornal que quem
    /// encomenda pode pagar. Sem ninguém, ela não abre.</summary>
    public static bool HasHands(WorldState world, BuildWork draft)
    {
        if (world.StreetRules.HelpersBuild)
        {
            BuildWorks.RefreshHelpers(world, draft);
            if (draft.Helpers.Count > 0) return true;
        }
        var site = new WorkSite(null, null, null, draft);
        return SiteWork.CrewTarget(world, site) > 0 && SiteWork.Willing(world, site) is { Count: > 0 };
    }

    /// <summary>Por que ninguém trabalhou nela: o que faltou à obra, ou a razão mais comum de quem poderia ter vindo.</summary>
    private static string WhyIdle(WorldState world, BuildWork work)
    {
        if (work.WeatherLost) return "tempo";
        if (work.MaterialShort) return "material";
        if (work.Helpers.Count > 0) return "ajuda-sem-hora";
        var site = new WorkSite(null, null, null, work);
        if (SiteWork.CrewTarget(world, site) == 0) return "sem-dinheiro";
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.City.Value == work.City && SiteWork.Evaluate(world, npc, site).Reason is not ("idade" or "da-casa" or "outra-cidade") and var why)
                reasons[why] = reasons.GetValueOrDefault(why) + 1;
        return reasons.Count == 0 ? "sem-adulto" : reasons.MaxBy(r => r.Value).Key;
    }

    /// <summary>A obra de água foi largada: fica o que se cavou e, se foi por falta de mão, a espera antes de chamar de novo
    /// (<see cref="WellRules.RetryMonths"/> por vez seguida). Devolve o porquê, para o evento.</summary>
    public static string Abandoned(WorldState world, TickContext ctx, BuildWork work, bool nobodyCame)
    {
        var tries = world.Ground!.WellTries ??= [];
        tries.RemoveAll(t => t.Building >= 0 ? world.FindBuilding(new BuildingId(t.Building)) is null : world.FindActiveCity(new CityId(t.City)) is null);
        var known = tries.Find(t => t.City == work.City && t.Building == work.Building && t.Repair == work.Repairs is not null);
        if (known is null) tries.Add(known = new WellTry { City = work.City, Building = work.Building, Repair = work.Repairs is not null });
        long dug = work.Repairs is null && work.Kind == BuildKind.Well ? work.HoursTotal - Math.Max(0, work.HoursLeft) : 0;
        if (known.X != work.X || known.Y != work.Y) known.HoursDone = 0;
        (known.X, known.Y) = (work.X, work.Y);
        known.HoursDone += dug;
        if (!nobodyCame) return "";
        known.Fails++;
        known.RetryTick = ctx.CurrentTick + (long)known.Fails * world.StreetRules.Wells!.RetryMonths * world.Calendar.HoursPerMonth;
        return WhyIdle(world, work);
    }

    /// <summary>Quem encomendaria ainda espera: da última vez ninguém veio.</summary>
    public static bool Waiting(WorldState world, Guid city, long building, bool repair = false) =>
        world.Ground!.WellTries?.Find(t => t.City == city && t.Building == building && t.Repair == repair) is { } last
        && world.CurrentDate.TotalHours < last.RetryTick;

    /// <summary>As horas que faltam para um poço nesta célula, com o que já se cavou nela.</summary>
    public static long HoursLeftAt(WorldState world, CellCoord cell, long hours) =>
        world.Ground!.WellTries?.Find(t => !t.Repair && t.X == cell.X && t.Y == cell.Y) is { } pit ? Math.Max(1, hours - pit.HoursDone) : hours;

    private static long Settle(WorldState world, BuildWork work)
    {
        if (world.Ground!.WellTries is not { } tries) return 0;
        long dug = 0;
        foreach (var t in tries) if (!t.Repair && work.Repairs is null && t.X == work.X && t.Y == work.Y) dug += t.HoursDone;
        tries.RemoveAll(t => (t.City == work.City && t.Building == work.Building && t.Repair == work.Repairs is not null)
            || (!t.Repair && work.Repairs is null && t.X == work.X && t.Y == work.Y));
        if (tries.Count == 0) world.Ground.WellTries = null;
        return dug;
    }

    /// <summary>Quem vai tirar água desta obra da cidade e por isso ajuda nela: os moradores das casas para quem a ida fica mais curta, com o
    /// interesse de cada um (a parte da ida que ele deixa de andar); no conserto, os das casas que tiram dali.</summary>
    public static IEnumerable<(Npc Npc, double Bond)> Users(WorldState world, BuildWork work)
    {
        var site = new CellCoord(work.X, work.Y);
        foreach (var home in world.Households)
        {
            if (home.City.Value != work.City || home.IsEmpty || home.IsHomeless || WellDecision.SourceOf(world, home) is not { Own: false } source) continue;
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
        long dug = Settle(world, work);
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
                Building = work.Building >= 0 && world.FindBuilding(new BuildingId(work.Building)) is null ? -1 : work.Building, // a casa sumiu enquanto cavavam
                DepthM = work.DepthM,
                Hours = work.HoursTotal + dug,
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
        if (Waiting(world, well.City, well.Building, repair: true)) return false; // chamou e ninguém veio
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
            double without = 2 * WellDecision.Nature(world, use.Home).Hours + rules.SpringDrawHours;
            saved += use.TripsPerYear * Math.Max(0, without - use.HoursPerTrip);
        }
        if (well.Dry && saved <= 0) saved = owner is null ? cost : 0; // o da cidade que secou de gasto volta a servir a quem ele servia
        if (WellDecision.Worth(world, saved) < cost) return false;
        if (well.IsPublic && city.Treasury.Amount < cost) return false;
        var work = Draft(city, well.Kind, well.Cell, owner, well.Building, hours, well.DepthM);
        work.Repairs = well.Id;
        if (!HasHands(world, work)) return false;
        Begin(world, ctx, work, material, $"{work.Household}|{hours}|{well.DepthM}|{(long)Math.Round(saved)}|{cost}");
        return true;
    }
}
