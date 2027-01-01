using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Health;

/// <summary>O que uma intervenção de doença fez: a doença (id e nome) e quem pegou, em ordem de id.</summary>
public sealed record DiseaseIntroduced(int DiseaseId, string Name, IReadOnlyList<long> NpcIds);

/// <summary>Soltar uma doença no mundo (#166), pelo console ou pelo dia marcado no cenário. A pessoa pega e, daí em diante, valem as
/// regras comuns de contágio, gravidade e imunidade. Recusa não escreve nada. O sorteio de quem pega vem da semente do mundo e do
/// número da intervenção: o mesmo mundo com o mesmo pedido no mesmo tick dá os mesmos doentes.</summary>
public static class DiseaseIntroductions
{
    public static Result<DiseaseIntroduced> Apply(WorldState world, TickContext ctx, DiseaseIntroduction request)
    {
        if (request.Validate() is { } invalid) return Fail(invalid);
        var profile = request.Profile;
        if (profile is not null && DiseaseProfileCheck.Validate(profile) is { } wrong) return Fail($"Profile.{wrong}");
        if (profile is not null && world.Diseases is { Living.Count: >= MaxAuthored }) return Fail($"Profile: o mundo já tem {MaxAuthored} doenças novas vivas");
        if (request.DiseaseId is { } known && (profile = world.FindDisease(known)) is null) return Fail($"DiseaseId: a doença {known} não existe no mundo");
        int id = request.DiseaseId ?? world.NextDiseaseId;
        profile = profile! with { Id = id };

        long now = ctx.CurrentTick;
        var candidates = Candidates(world, request, profile, now, out var error);
        if (error is not null) return Fail(error);
        if (candidates.Count == 0) return Fail("NpcId: ninguém no alvo pode pegar a doença (já doente ou imune)");

        // daqui em diante só escreve
        int number = world.NextDiseaseIntervention();
        var rng = ctx.OneShot($"disease-introduced-{number}-{now}");
        int cases = Math.Min(request.Cases, candidates.Count);
        for (int i = 0; i < cases; i++)
        {
            int j = i + Math.Min(candidates.Count - i - 1, (int)(rng.NextDouble() * (candidates.Count - i)));
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }

        var chosen = candidates.GetRange(0, cases);
        chosen.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        if (request.Profile is not null)
        {
            var strain = new DiseaseStrain(id, profile, DiseaseOrigin.Authored, null, id, now, chosen[0].City) { LastCaseTick = now, Recognized = true };
            if (string.IsNullOrWhiteSpace(profile.Name))
                strain = strain with { Profile = profile with { Name = DiseaseNaming.For(world, strain, strain.BornCity, world.DiseaseRules.Evolution ?? DiseaseEvolutionRules.Default) } };
            world.AddStrain(strain);
            profile = strain.Profile;
        }

        string name = world.DiseaseName(id);
        ctx.LogEvent(WorldEventKind.DiseaseIntroduced, $"{id}|{name}|{chosen[0].City.Value}|{string.Join(',', chosen.Select(n => n.Id.Value))}", sourceSystem: OutbreakSystem.SystemName);
        var opened = new HashSet<CityId>(); // #1274: um começo por cidade, em qualquer ordem dos doentes
        foreach (var npc in chosen)
        {
            var infection = OutbreakSystem.NewInfection(world, world.DiseaseRulesNow, profile, npc.Id, now, rng, now, npc.City);
            world.AddInfection(infection);
            DiseaseEvolution.CountCase(world, infection, now);
            if (!opened.Add(npc.City)) continue;
            ctx.LogEvent(WorldEventKind.OutbreakStarted, $"{id}|{npc.Id.Value}|{npc.City.Value}", sourceSystem: OutbreakSystem.SystemName);
        }

        return Result<DiseaseIntroduced>.Ok(new DiseaseIntroduced(id, name, chosen.ConvertAll(n => n.Id.Value)));
    }

    /// <summary>Teto de doenças novas vivas que uma intervenção pode somar (custo limitado; o de mutação é do cenário).</summary>
    public const int MaxAuthored = 64;

    /// <summary>As doenças que o cenário marcou para hoje. Alvo que não existe mais vira evento de recusa, nunca silêncio.</summary>
    internal static void OfTheDay(WorldState world, TickContext ctx, long day)
    {
        if (world.DiseaseRules is not { Enabled: true, Introductions: { Count: > 0 } list }) return;
        foreach (var introduction in list)
        {
            if (Math.Max(1, introduction.Day) != day) continue;
            var done = Apply(world, ctx, introduction);
            if (!done.IsSuccess)
                ctx.LogEvent(WorldEventKind.AuthoringCommandRejected, $"disease.introduce|{done.Error}", sourceSystem: OutbreakSystem.SystemName);
        }
    }

    private static List<Npc> Candidates(WorldState world, DiseaseIntroduction request, DiseaseProfile profile, long now, out string? error)
    {
        error = null;
        var found = new List<Npc>();
        if (request.NpcId is { } target)
        {
            if (world.FindNpc(new NpcId(target)) is not { IsAlive: true } person) error = "NpcId: NPC ausente ou morto";
            else if (Takes(person)) found.Add(person);
            return found;
        }

        City? city = null;
        if (request.Region is null)
        {
            foreach (var each in world.ActiveCities().OrderBy(c => c.Id.Value))
                if (request.City is null || string.Equals(each.Name, request.City, StringComparison.OrdinalIgnoreCase)) { city = each; break; }
            if (city is null) { error = $"City: '{request.City}' não existe no mundo"; return found; }
        }

        foreach (var npc in world.AliveNpcIndex.Alive) // em ordem de id
            if ((city is not null ? npc.City == city.Id
                : DiseaseEvolution.Within(npc.CurrentLocation, new(request.Region!.X, request.Region.Y), request.Region.Radius)) && Takes(npc))
                found.Add(npc);
        return found;

        bool Takes(Npc npc) => OutbreakSystem.IsSusceptible(world, profile, npc.Id, now);
    }

    private static Result<DiseaseIntroduced> Fail(string error) => Result<DiseaseIntroduced>.Fail(error);
}
