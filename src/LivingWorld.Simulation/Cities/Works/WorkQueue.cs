using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>#169 (<see cref="WorkQueueRules"/>): a obra da vez na fila da cidade sai do estado: a falta de moradia, a falta de trabalho, a obra que
/// serve a todos e o que já foi pago por ela. A escolha é revista uma vez por dia e guardada no projeto (<c>Current</c>); sem a regra, a primeira
/// da fila. A que está em andamento só cede a vez a outra bem mais urgente.</summary>
internal static class WorkQueue
{
    public static ConstructionProject? Current(WorldState world, City city)
    {
        ConstructionProject? first = null;
        foreach (var project in city.ConstructionQueue)
        {
            if (project.TicksRemaining <= 0) continue;
            if (project.Current) return project;
            first ??= project;
            if (world.StreetRules.Queue is null) return first;
        }
        return first;
    }

    /// <summary>A escolha do dia; a que perde a vez solta a turma, e o que vinha a caminho volta ao largo (o canteiro e o material no lote ficam).</summary>
    public static void Choose(WorldState world, TickContext ctx, City city)
    {
        if (world.StreetRules.Queue is not { } rules || !world.StreetsOn) return;
        ConstructionProject? best = null, held = null;
        int waiting = 0;
        foreach (var project in city.ConstructionQueue)
            if (project.TicksRemaining > 0) { waiting++; if (project.Current) held = project; }
        if (waiting == 0 || (waiting == 1 && held is not null)) return;
        var state = Need.Of(world, city);
        double top = double.MinValue;
        foreach (var project in city.ConstructionQueue) // empate: a ordem de chegada
        {
            if (project.TicksRemaining <= 0) continue;
            if (!world.CityCatalog.BuildingRecipes.TryGetValue(project.BuildingTypeId, out var recipe)) continue;
            double score = Score(rules, state, recipe, project) + (ReferenceEquals(project, held) ? rules.SwitchMargin : 0);
            if (score > top) (best, top) = (project, score);
        }
        if (best is null || ReferenceEquals(best, held)) return;
        if (held is not null)
        {
            held.Current = false;
            foreach (long npc in held.Crew)
                ctx.LogEvent(LivingWorld.Domain.History.WorldEventKind.SiteWorkLeft, $"{npc}|{held.WorkId ?? -1}|vez", sourceSystem: Streets.SiteWork.SourceSystem);
            QueueHaul.Release(world, city, held, always: true);
            held.Crew.Clear();
            Streets.SiteWork.Touch(world);
        }
        best.Current = true;
        if (best.LastProgressTick is not null) best.LastProgressTick = ctx.CurrentTick; // esperou a vez: não estava abandonada
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Cities));
    }

    /// <summary>A obra em que rende um dia de trabalho dado à cidade: a da vez.</summary>
    public static ConstructionProject? ForLabour(WorldState world, City city) => world.StreetRules.Queue is null
        ? city.ConstructionQueue.Count > 0 ? city.ConstructionQueue[0] : null
        : Current(world, city);

    internal readonly record struct Need(double Housing, double Jobs)
    {
        public static Need Of(WorldState world, City city)
        {
            long population = CityPopulationQuery.Population(world, city.Id), housing = CityPopulationQuery.Housing(world, city.Id);
            int adults = 0, idle = 0;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.City != city.Id || !CouldWork(world, npc)) continue;
                adults++;
                if (npc.Employer is null) idle++;
            }
            return new(population <= 0 ? 0 : Math.Clamp((population - housing) / (double)population, 0, 1), adults == 0 ? 0 : idle / (double)adults);
        }
    }

    /// <summary>Procuraria vaga se houvesse: a mesma régua da contratação (<see cref="HouseholdCare.CanBeHired"/> e a idade de ofício), menos quem está de
    /// cama, preso ou depende de outro.</summary>
    private static bool CouldWork(WorldState world, Npc npc)
    {
        int age = npc.AgeYears(world.CurrentDate);
        return HouseholdCare.CanBeHired(world, npc, world.LifeStageRules.LifeStageOf(age)) && world.PopulationRules.IsTradeAge(age)
            && !HouseholdCare.IsDependent(world, npc.Id) && !SickBehavior.IsBedridden(world, npc.Id) && !world.IsHeld(npc.Id);
    }

    internal static double Score(WorkQueueRules rules, Need need, BuildingRecipe recipe, ConstructionProject project)
    {
        double use = recipe.HousingCapacityProvided > 0 ? rules.HousingWeight * need.Housing
            : recipe.Workplace is not null ? rules.JobsWeight * need.Jobs : rules.PublicWeight;
        long total = 0, paid = 0;
        foreach (var units in recipe.Inputs.Values) total += units;
        foreach (var units in project.Consumed.Values) paid += units;
        double done = total > 0 ? paid / (double)total : 1 - project.TicksRemaining / (double)Math.Max(1, recipe.TicksToBuild);
        return use + rules.PaidWeight * done;
    }
}
