using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Leituras da cultura (#115) para quem decide, e a escuta do log do mundo. Tudo devolve o neutro (fator 1, distância 0) sem
/// o bloco de cultura, sem alocar. Sistema novo (governo, comércio, revolta) lê <see cref="CityFactor"/>/<see cref="PersonFactor"/>
/// com um alvo de <see cref="CultureTargets"/> e a distância entre povos por <see cref="CityDistance"/>.</summary>
public static class CultureMechanic
{
    /// <summary>Os valores da pessoa; antes da primeira virada de ano dela, os da cidade em que vive.</summary>
    internal static int[] ValuesOf(WorldState world, CultureModel model, Npc npc) =>
        npc.CultureValues ?? ProfileOf(world, model, npc.City, npc.Culture.Id);

    /// <summary>Os valores com que a pessoa decide: os dela e, em quem segue uma ideologia (#61), o que ela prega pesando <c>Zeal</c> vezes mais; quem ainda
    /// pensa o contrário decide como antes, até ela o levar para o lado dela. A lista
    /// dos adeptos só é refeita quando a virada do ano muda alguém; sem ideologia no mundo, é uma comparação com nulo.</summary>
    internal static int[] ActingValuesOf(WorldState world, CultureModel model, Npc npc)
    {
        if (world.Cultures is not { Ideologies: { } all } ledger || model.Rules.Ideologies is not { } rules) return ValuesOf(world, model, npc);
        if (ledger.Acting is not { } acting)
        {
            acting = [];
            foreach (var ideology in all)
                foreach (var follower in ideology.Followers)
                    if (world.FindNpc(new NpcId(follower.Npc)) is { CultureValues: { } own })
                    {
                        var values = (int[])own.Clone();
                        for (int i = 0; i < ideology.Axes.Length; i++)
                        {
                            int axis = ideology.Axes[i], norm = model.Norm[axis];
                            if (Math.Sign(own[axis] - norm) == Math.Sign(ideology.Values[i] - norm)) values[axis] = (int)Math.Round(norm + (own[axis] - norm) * rules.Zeal);
                        }
                        acting[follower.Npc] = values;
                    }
            ledger.Acting = acting;
        }
        return acting.GetValueOrDefault(npc.Id.Value) ?? ValuesOf(world, model, npc);
    }

    /// <summary>O perfil da cidade; antes da primeira virada de ano, o declarado da cultura.</summary>
    internal static int[] ProfileOf(WorldState world, CultureModel model, CityId city, int fallbackCulture)
    {
        if (world.FindCity(city)?.Culture.Values is { } profile) return profile;
        return world.Cultures?.Find(fallbackCulture)?.Reference ?? model.Norm;
    }

    /// <summary>Fator de um alvo pelos valores da pessoa.</summary>
    public static double PersonFactor(WorldState world, Func<CultureModel, CultureTarget?> target, Npc npc) =>
        world.CultureModel is { } model && target(model) is { } t ? model.Multiplier(t, ValuesOf(world, model, npc)) : 1;

    /// <summary>Fator de um alvo pelo perfil da cidade (as normas: vocação, separação, herança).</summary>
    public static double CityFactor(WorldState world, Func<CultureModel, CultureTarget?> target, Npc resident) =>
        world.CultureModel is { } model && target(model) is { } t
            ? model.Multiplier(t, ProfileOf(world, model, resident.City, resident.Culture.Id)) : 1;

    /// <summary>Distância entre os perfis de duas cidades, em <c>[0,1]</c>; 0 sem cultura.</summary>
    public static double CityDistance(City a, City b) =>
        a.Culture.Values is { } x && b.Culture.Values is { } y ? CultureModel.Distance(x, y) : 0;

    /// <summary>O quanto os adultos desta casa destoam da cidade, em <c>[0,1]</c>: média das distâncias deles ao perfil dela.</summary>
    public static double Dissonance(WorldState world, Household household, CityId city)
    {
        if (world.CultureModel is not { } model || world.FindCity(city)?.Culture.Values is not { } profile) return 0;
        double sum = 0;
        int adults = 0;
        foreach (var id in household.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true, CultureValues: { } values } member) continue;
            if (world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            sum += CultureModel.Distance(values, profile);
            adults++;
        }
        return adults == 0 ? 0 : sum / adults;
    }

    /// <summary>A casa não aguenta mais a cidade em que não se reconhece: a chance do dia cresce do limiar de tolerância até a
    /// dissonância máxima. Sorteio por (casa, dia), só para quem passou do limiar.</summary>
    internal static bool WantsOut(WorldState world, Household household, CityId city)
    {
        if (world.CultureModel is not { } model) return false;
        double tolerance = model.Rules.DissonanceTolerance;
        double excess = Dissonance(world, household, city) - tolerance;
        if (excess <= 0) return false;
        double daily = model.Rules.DissonanceLeavePerYear * excess / (1 - tolerance)
            * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        return world.Rng.DrawFor("culture-leave", unchecked(household.Id.Value * 1_000_003L + day)) < daily;
    }

    /// <summary>A cultura da cidade para quem precisa de uma só (técnica, nome): a dominante; sem o bloco, <paramref name="fallback"/>.</summary>
    public static CultureId DominantOf(WorldState world, CityId city, CultureId fallback) =>
        world.FindCity(city)?.Culture.Dominant is { } dominant ? new CultureId(dominant) : fallback;

    /// <summary>O que o povo de <paramref name="culture"/> sabe fazer: a técnica da própria cultura e a que a cultura-mãe já tinha
    /// quando ele se separou (quem se separa não desaprende).</summary>
    public static bool Knows(WorldState world, Technology tech, CultureId culture)
    {
        if (tech.Culture == culture) return true;
        for (var record = world.Cultures?.Find(culture.Id); record?.Parent is { } parent; record = world.Cultures!.Find(parent))
        {
            if (tech.DiscoveredAtTick > record.FoundedAtTick) return false;
            if (tech.Culture.Id == parent) return true;
        }
        return false;
    }

    /// <summary>A cultura cuja língua este povo fala (a da raiz: a cisão não troca o idioma de ninguém).</summary>
    public static CultureId LanguageOf(WorldState world, CultureId culture) =>
        world.Cultures is { } ledger ? new CultureId(ledger.RootOf(culture.Id)) : culture;

    /// <summary>Escuta do log: soma na cidade o empurrão declarado do evento. Aplicado na virada do ano por <see cref="CultureSystem"/>.</summary>
    internal static void OnEvent(WorldState world, WorldEventKind kind, string payload, string sourceSystem, long eventId)
    {
        if (world.CultureModel is not { } model || model.ShockOf(kind) is not { } shock || world.Cultures is not { } ledger) return;
        if (shock.Source is not null && shock.Source != sourceSystem) return;
        if (CityIn(world, shock, payload) is not { } city) return;
        var year = ledger.ExperienceOf(city.Value, model.AxisCount);
        var sum = shock.Subject == CultureShockSubject.City ? year.Whole : year.People;
        int push = 0;
        for (int i = 0; i < sum.Length; i++)
        {
            sum[i] += shock.Push[i];
            push += Math.Abs(shock.Push[i]);
        }
        year.Mark(shock.Subject == CultureShockSubject.City, eventId, push);
    }

    private static CityId? CityIn(WorldState world, CultureShock shock, string payload)
    {
        var fields = payload.Split('|');
        if (shock.Field >= fields.Length) return null;
        string field = fields[shock.Field];
        if (shock.Subject == CultureShockSubject.City) return Guid.TryParse(field, out var guid) ? new CityId(guid) : null;
        if (!long.TryParse(field, out long id)) return null;
        return shock.Subject == CultureShockSubject.Npc
            ? world.FindNpc(new NpcId(id))?.City
            : world.FindWorkplace(new WorkplaceId(id))?.City;
    }
}
