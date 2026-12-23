using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.World;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Periods;

/// <summary><c>GET /world/catalog</c> (#96): os ofícios e habilidades que o mundo aberto tem agora, os do período, os próprios do cenário e os que
/// nasceram nele, com o nome de tela. <c>/periods/{id}/catalog</c> segue sendo o do período, igual para todo mundo que nasce dele.</summary>
public static class WorldCatalogEndpoints
{
    public static void MapWorldCatalogEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/world/catalog", (PresentationNameResolver names, SavedWorldLibrary library) =>
        {
            lock (library.Gate) return Results.Ok(Of(host.Current, names.For(host.Current)));
        });
    }

    public static WorldCatalog Of(WorldState world, PresentationNames names)
    {
        var rules = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
        var born = world.TradeBook?.Trades ?? [];
        var holders = new Dictionary<int, int>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive) holders[npc.Profession.Id] = holders.GetValueOrDefault(npc.Profession.Id) + 1;

        var trades = world.PopulationCatalog.ProfessionIds.Union(born.Select(t => t.ProfessionId)).Order().Select(id =>
        {
            var emergent = born.Find(t => t.ProfessionId == id);
            return new WorldTrade(id, names.Profession(id) ?? "", names.Profession(id, Sex.Female) ?? "",
                emergent is not null ? "emergent" : world.Trades?.Trades.Any(t => t.ProfessionId == id) == true ? "authored" : "period",
                rules.SkillByProfession.TryGetValue(id, out var skill) ? skill.Id : null,
                world.EconomyCatalog.LocationTypeByProfession.TryGetValue(id, out int type) ? type : null,
                world.EconomyRules.WageByProfession.TryGetValue(id, out long wage) ? wage : null,
                holders.GetValueOrDefault(id), emergent is null ? null : Origin(world, emergent));
        }).ToList();
        var skills = trades.Where(t => t.SkillId is not null).Select(t => t.SkillId!.Value)
            .Concat(world.Trades?.Skills.Select(s => s.SkillId) ?? []).Distinct().Order().Select(id =>
            {
                var own = world.Trades?.Skills.FirstOrDefault(s => s.SkillId == id);
                return new WorldSkill(id, names.Skill(id) ?? "", born.Exists(t => t.SkillId == id) ? "emergent" : own is not null ? "authored" : "period",
                    rules.IsPhysical(new SkillType(id)), rules.LearnRateOf(new SkillType(id)), own?.Parts ?? []);
            }).ToList();
        return new WorldCatalog(world.PeriodId, world.EmergentTradeRules is not null, trades, skills);
    }

    private static TradeOrigin Origin(WorldState world, EmergentTrade t)
    {
        string entity = TradeEmergenceSystem.EntityOf(t);
        return new TradeOrigin(t.FoundedTick, t.FoundedTick / world.Calendar.HoursPerYear, t.City.Value, t.Culture, t.Founder,
            world.FindNpc(new NpcId(t.Founder))?.Name, t.FromProfessionId, t.Activity, t.Skills, t.Forgotten,
            [.. (world.Denominations?.Items ?? []).Where(d => d.Entity == entity).Select(d =>
                new TradeDenomination(d.Culture, d.Token, d.Tick, world.NameLabels?.GetValueOrDefault(d.LabelKey)?.Text, world.NameLabels?.GetValueOrDefault(d.LabelKey)?.Source))]);
    }
}

/// <param name="TradesCanEmerge">O mundo tem o bloco <c>EmergentTrades</c> ligado.</param>
public sealed record WorldCatalog(string PeriodId, bool TradesCanEmerge, IReadOnlyList<WorldTrade> Professions, IReadOnlyList<WorldSkill> Skills);

/// <param name="Origin"><c>period</c>, <c>authored</c> (declarado com regra própria no cenário) ou <c>emergent</c> (nasceu da prática).</param>
/// <param name="Practitioners">Quantos vivos o exercem.</param>
public sealed record WorldTrade(int Id, string Name, string NameFemale, string Origin, int? SkillId, int? LocationTypeId, long? Wage, int Practitioners, TradeOrigin? Emergence);

public sealed record WorldSkill(int Id, string Name, string Origin, bool Physical, double LearnRate, IReadOnlyList<int> Parts);

public sealed record TradeOrigin(
    long FoundedTick, long FoundedYear, Guid CityId, int Culture, long FounderNpcId, string? FounderName, int? FromProfessionId, string? Activity,
    IReadOnlyList<int> Skills, bool Forgotten, IReadOnlyList<TradeDenomination> Names);

/// <summary>Que cultura deu nome ao ofício e quando; <paramref name="Text"/> só com um nome proposto e aceito (senão vale o composto).</summary>
public sealed record TradeDenomination(int Culture, int Token, long Tick, string? Text, string? Source);
