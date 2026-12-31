using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.History.Towns;

/// <summary>O que a cidade vem sofrendo no ano: quantos casos do marco <see cref="Milestone"/>, do primeiro ao último. <see cref="Left"/>: quantos
/// moradores restavam quando outra cidade a absorveu; nulo enquanto ela existe.</summary>
public sealed record TownSeries(CityId City, string Milestone, WorldEventKind Kind, int Count, long FirstTick, long LastTick,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Left = null);

/// <summary>O que acontece com uma cidade vira fato histórico, e os moradores dela passam a contar (issue #827). O marco e a cidade saem do mesmo
/// registro da trajetória (<see cref="SocietyMilestones"/>); o peso e o corte, de <see cref="TownHistoryRules"/>.
/// Quem conta: a cidade, desde o dia em que o fato é gravado, porque todos o viveram. Quem esquece: o cânone dela, pelo menor peso, como
/// qualquer relato.</summary>
internal static class TownHistory
{
    /// <summary>Anota o que este evento é para uma cidade. Verdadeiro = ele já virou fato da cidade, e não vira outro pelas pessoas que cita.</summary>
    public static bool OnEvent(WorldState world, TickContext ctx, WorldEvent evt)
    {
        if (world.HistoryRules.Towns is not { } rules || SocietyMilestones.Of(evt) is not { } kind) return false;
        bool told = false;
        foreach (var role in kind.Roles(world, evt, evt.Payload.Split('|')))
        {
            if (rules.Of(role.Kind) is not { } rule || world.FindCity(role.City) is null) continue;
            if (kind.Episode) AddToYear(world, role, evt);
            else told |= Record(world, ctx, evt.Kind, evt.Tick, role.City, role.Person, rule.Weight, evt.Payload);
        }
        return told;
    }

    /// <summary>A fundação feita por um sistema que não grava o evento: o que a cidade-filha guarda basta para ela contar.</summary>
    public static void Founded(WorldState world, TickContext ctx, City daughter)
    {
        if (!world.HistoryRules.Enabled || world.HistoryRules.Towns?.Of(SocietyMilestones.Founded) is not { } rule) return;
        Record(world, ctx, WorldEventKind.SettlementFounded, ctx.CurrentTick, daughter.Id, null, rule.Weight,
            $"{daughter.Id.Value}|{daughter.FoundedFromCityId?.Value}|-1|");
    }

    /// <summary>Fecha o ano: cada série que chegou ao mínimo (nunca um caso só, que já é a história de uma pessoa) vira um fato só, com a contagem. A cidade absorvida no meio do ano não tem mais quem
    /// conte; a que a absorveu conta por ela, e a parte atingida é a dos moradores de lá.</summary>
    public static void CloseYear(WorldState world, TickContext ctx)
    {
        if (world.TownYear is not { } year) return;
        if (world.HistoryRules is { Enabled: true, Towns: { } rules })
            foreach (var series in year.OrderBy(s => s.City.Value).ThenBy(s => s.Milestone, StringComparer.Ordinal))
            {
                if (rules.Of(series.Milestone) is not { } rule || series.Count < Math.Max(2, rule.MinPerYear) || Heir(world, series.City) is not { } teller) continue;
                double hit = (double)series.Count / (series.Count + (series.Left ?? CityPopulationQuery.Population(world, teller)));
                if (hit < rule.MinShare) continue;
                Record(world, ctx, series.Kind, series.LastTick, teller, null, rule.Weight + (1 - rule.Weight) * hit, string.Create(
                    CultureInfo.InvariantCulture, $"{series.Milestone}|{series.City.Value}|{series.Count}|{series.FirstTick}|{series.LastTick}"));
            }
        world.SetTownYear(null);
    }

    /// <summary>A cidade vai ser absorvida: as séries dela guardam quantos moradores restam, antes que se misturem aos da outra.</summary>
    public static void BeforeMerge(WorldState world, CityId city)
    {
        if (world.TownYear is not { } year || !year.Any(s => s.City == city)) return;
        long left = CityPopulationQuery.Population(world, city);
        world.SetTownYear(year.Select(s => s.City == city ? s with { Left = left } : s).ToList());
    }

    /// <summary>O marco de um fato que resume o ano de uma cidade; nulo no fato de uma pessoa ou de um dia.</summary>
    public static string? SeriesOf(Fact fact) =>
        fact.Participants.Count == 0 && fact.Kind is WorldEventKind.Starvation or WorldEventKind.Dehydration or WorldEventKind.Emigrated
            ? fact.Payload.Split('|')[0] : null;

    /// <summary>Quantos casos resume um fato que tem <see cref="SeriesOf"/>.</summary>
    public static int CasesOf(Fact fact) => int.Parse(fact.Payload.Split('|')[2], CultureInfo.InvariantCulture);

    private static void AddToYear(WorldState world, MilestoneRole role, WorldEvent evt)
    {
        var year = world.TownYear?.ToList() ?? [];
        int at = year.FindIndex(s => s.City == role.City && s.Milestone == role.Kind);
        if (at < 0) year.Add(new TownSeries(role.City, role.Kind, evt.Kind, 1, evt.Tick, evt.Tick));
        else year[at] = year[at] with { Count = year[at].Count + 1, LastTick = evt.Tick };
        world.SetTownYear(year);
    }

    /// <summary>Grava o fato no lugar da cidade e agenda o relato dela, pelo mesmo caminho dos fatos cuja última testemunha morreu.</summary>
    private static bool Record(WorldState world, TickContext ctx, WorldEventKind kind, long tick, CityId city, NpcId? person, double significance, string payload)
    {
        if (significance < world.HistoryRules.SkeletonSignificanceThreshold) return false;
        var fact = new Fact(world.NextFactIdAndAdvance(), tick, kind, person is { } who && world.FindNpc(who) is not null ? [who] : [],
            city, Math.Clamp(significance, 0, 1), payload);
        world.AddFact(fact);
        FactToReportConversionScheduler.Schedule(world, ctx, fact.Id, city);
        Gossip.OnFact(world, fact); // #144: quem fundou, e quem estava ali, também sabe em pessoa
        return true;
    }

    private static CityId? Heir(WorldState world, CityId city)
    {
        for (int hops = 0; hops < 100 && world.FindCity(city) is { } home; hops++)
        {
            if (home.MergedIntoCityId is not { } next) return home.Id;
            city = next;
        }
        return null;
    }
}
