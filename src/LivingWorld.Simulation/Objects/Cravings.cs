using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#420 (AD-361): o desejo de comida e as aversões da gravidez, em dado (<c>Pregnancy.cravings</c>) sobre os tipos de comida da despensa (<c>Spoilage.items[].kinds</c>). Sem estado além
/// do dia do aviso e do dia atendido (<c>PregnancyState</c>): o desejo do dia é sorteado pela semente por pessoa e dia (a chance pela semana da gestação), as aversões uma vez por gravidez. A casa
/// reage pelo caminho de sempre: sem o desejado em casa, o parceiro vai ao mercado (<see cref="Groceries"/>, a ida comum de <see cref="ShopTrip"/>) e, se vai ao fogão, faz a refeição dele
/// (<see cref="HomeTending"/>); ela come o desejado antes (<see cref="FoodSpoilage.Take"/>) e recusa o que enjoa. A mesma regra para o jogador e para o NPC.</summary>
public static class Cravings
{
    private const long HourMs = WorldMillis.PerHour;

    public static PregnancyCravings? RulesOf(WorldState world) => PregnancyBody.RulesOf(world)?.Cravings;

    private static long Day(WorldState world, long ms) => ms / (world.Calendar.HoursPerDay * HourMs);

    /// <summary>O alimento do dado que tem os tipos de comida (a comida fresca da compra comum), ou nulo.</summary>
    internal static SpoilItem? KindsItem(WorldState world)
    {
        if (FoodSpoilage.RulesOf(world) is not { } rules) return null;
        foreach (var item in rules.Items)
            if (item.Kinds is { Count: > 0 }) return item;
        return null;
    }

    internal static FoodKind? KindOf(WorldState world, string? id) => KindsItem(world)?.Kind(id);

    /// <summary>O tipo pelo peso (o dicionário do dado vem ordenado: o sorteio não depende da ordem do arquivo).</summary>
    private static string? Pick(IEnumerable<KeyValuePair<string, double>> weights, double u, IReadOnlyCollection<string>? skip = null)
    {
        double total = 0;
        foreach (var (id, w) in weights)
            if (skip?.Contains(id) != true) total += w;
        if (total <= 0) return null;
        double at = u * total;
        string? last = null;
        foreach (var (id, w) in weights)
        {
            if (skip?.Contains(id) == true || w <= 0) continue;
            last = id;
            if (at < w) return id;
            at -= w;
        }

        return last;
    }

    /// <summary>O desejo de hoje (atendido ou não): a chance do dado pela curva da semana, sorteada pela semente para ela e o dia. Nulo fora da gravidez ou sem desejo hoje.</summary>
    public static FoodKind? Today(WorldState world, Npc npc, long ms)
    {
        if (npc.Reproduction?.Pregnancy is null || RulesOf(world) is not { } c || PregnancyBody.Week(world, npc, ms) is not { } week) return null;
        double share = c.Weeks.ShareAt(week);
        if (share <= 0) return null;
        long key = unchecked(npc.Id.Value * 1_000_003L + Day(world, ms));
        if (world.Rng.DrawFor("craving", key) >= c.Chance * share) return null;
        return KindOf(world, Pick(c.Kinds, world.Rng.DrawFor("craving-kind", key), Averse(world, npc, ms))); // o que enjoa não se deseja
    }

    /// <summary>O desejo de hoje que ela ainda não comeu, ou nulo.</summary>
    public static FoodKind? Wanted(WorldState world, Npc npc, long ms) =>
        Today(world, npc, ms) is { } kind && npc.Reproduction!.Pregnancy!.CravedDay != Day(world, ms) + 1 ? kind : null;

    /// <summary>Os tipos que enjoam a gestante agora (sorteados uma vez por gravidez, pelo peso do dado), nas semanas das aversões; nulo fora delas.</summary>
    public static IReadOnlyList<string>? Averse(WorldState world, Npc npc, long ms)
    {
        if (npc.Reproduction?.Pregnancy is not { } p || RulesOf(world)?.Aversions is not { } a || PregnancyBody.Week(world, npc, ms) is not { } week || a.Weeks.ShareAt(week) <= 0) return null;
        ulong state = world.Rng.StreamStateFor("aversion", unchecked(npc.Id.Value * 1_000_003L + p.ConceivedTick));
        var picked = new List<string>(a.Count);
        while (picked.Count < a.Count && Pick(a.Kinds, WorldRng.NextDouble(ref state), picked) is { } id) picked.Add(id);
        return picked;
    }

    /// <summary>O que a pessoa deixa no prato agora: o que a enjoa (a gestante) e, para quem mora com ela, o desejo dela ainda não comido (a casa guarda para ela: o peixe que ele comprou é
    /// dela). Só come disso sem outra coisa em casa e com fome apertando (a regra do estragado). Nulo: nada.</summary>
    public static IReadOnlyList<string>? Shunned(WorldState world, Npc npc, long ms)
    {
        if (RulesOf(world) is null) return null;
        var own = Averse(world, npc, ms);
        if (npc.Household is { } hid && world.FindHousehold(hid) is { } home && WantedIn(world, home, ms) is { } want && want.Her.Id != npc.Id)
            return own is null ? [want.Kind.Id] : [.. own, want.Kind.Id];
        return own;
    }

    /// <summary>A gestante da casa com um desejo ainda não atendido hoje e o tipo, ou nulo.</summary>
    internal static (Npc Her, FoodKind Kind)? WantedIn(WorldState world, Household household, long ms)
    {
        if (RulesOf(world) is null) return null;
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true, Reproduction.Pregnancy: not null } m && Wanted(world, m, ms) is { } kind) return (m, kind);
        return null;
    }

    /// <summary>O que enjoa a gestante da casa agora (quem cozinha para a casa deixa por último), ou nulo.</summary>
    internal static IReadOnlyList<string>? AvoidIn(WorldState world, Household household, long ms)
    {
        if (RulesOf(world)?.Aversions is null) return null;
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true, Reproduction.Pregnancy: not null } m && Averse(world, m, ms) is { Count: > 0 } shun) return shun;
        return null;
    }

    /// <summary>A ida pelo desejo que <paramref name="npc"/> faria agora: a gestante da casa quer um tipo que não há em casa (bom), ninguém foi por ele hoje, e quem vai é outro adulto da casa (o
    /// parceiro); ela mesma só sem outro adulto em casa. Nulo: nenhuma.</summary>
    /// <param name="alongside">A ida já sai pela lista da casa (o desejo vai junto): qualquer um que vá o traz.</param>
    internal static (Npc Her, FoodKind Kind)? Errand(WorldState world, Npc npc, Household household, HouseFood house, int minAge, long ms, bool alongside = false)
    {
        if (RulesOf(world) is not { Buy: > 0 } || house.CravingTripDay == Day(world, ms) + 1) return null;
        if (WantedIn(world, household, ms) is not { } want || FoodSpoilage.KindStock(world, household, want.Kind.Id, ms) > 0) return null;
        if (want.Her.Id == npc.Id && !alongside)
            foreach (var id in household.Members)
                if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } other && other.AgeYears(world.CurrentDate) >= minAge) return null; // o parceiro vai por ela
        return want;
    }

    /// <summary>A ida pelo desejo começou: o dia fica marcado (uma por dia) e o aviso sai.</summary>
    internal static void Went(WorldState world, Npc npc, HouseFood house, Npc her, FoodKind kind, long ms, bool tell = true)
    {
        house.CravingTripDay = Day(world, ms) + 1;
        house.CravingRuns++;
        if (tell && PregnancyBody.RulesOf(world) is { } rules) PregnancyBody.Tell(world, rules, npc, ms, her.Id == npc.Id ? "cravingSelf" : "cravingGo", 0, 0, her.GivenName, kind.Name);
    }

    /// <summary>O balcão não tinha o tipo (ou o dinheiro não pagou): o aviso; o desejo segue, e ninguém volta hoje por ele.</summary>
    internal static void Missed(WorldState world, Npc npc, string? kind, long ms)
    {
        if (KindOf(world, kind) is { } k && PregnancyBody.RulesOf(world) is { } rules) PregnancyBody.Tell(world, rules, npc, ms, "cravingNone", 0, 0, "", k.Name);
    }

    /// <summary>Ela comeu o tipo <paramref name="kind"/>: se era o desejo de hoje, atendido (o dia guardado na gravidez), a diversão do dado e o aviso.</summary>
    internal static void Ate(WorldState world, Npc npc, HouseFood house, string kind, long ms)
    {
        if (Wanted(world, npc, ms) is not { } want || want.Id != kind || RulesOf(world) is not { } c || npc.Reproduction is not { Pregnancy: { } p } history) return;
        npc.SetReproduction(history with { Pregnancy = p with { CravedDay = Day(world, ms) + 1 } });
        house.CravingsMet++;
        if (c.Fun > 0) HomeLife.Add(world, npc, "fun", c.Fun, ms);
        if (PregnancyBody.RulesOf(world) is { } rules) PregnancyBody.Tell(world, rules, npc, ms, "craved", 0, 0, "", want.Name);
    }

    /// <summary>De hora em hora, para quem está grávida: o desejo novo do dia sai uma vez no livro da casa (o jogador sabe o que ela quer; a gestante conduzida também).</summary>
    internal static void Hourly(WorldState world, Npc npc, long ms)
    {
        if (RulesOf(world) is null || npc.Reproduction is not { Pregnancy: { } p } history || Today(world, npc, ms) is not { } kind) return;
        long day = Day(world, ms) + 1;
        if (p.CravingDay == day || p.CravedDay == day) return;
        npc.SetReproduction(history with { Pregnancy = p with { CravingDay = day } });
        if (PregnancyBody.RulesOf(world) is { } rules) PregnancyBody.Tell(world, rules, npc, ms, "craving", 0, 0, "", kind.Name);
    }

    /// <summary>Ela vai comer o desejado que está em casa e não vai ao fogão (o sorvete, a fruta): em casa, com a fome abaixo de <c>eatBelow</c> e sem o enjoo que recusa a comida, o lanche
    /// da casa (o uso mais curto que gasta o alimento com tipos); <see cref="FoodSpoilage.Take"/> serve o desejado. Verdadeiro se começou.</summary>
    internal static bool TryIndulge(WorldState world, TickContext ctx, Npc npc, long ms)
    {
        if (RulesOf(world) is not { EatBelow: > 0 } c || Wanted(world, npc, ms) is not { Cook: false } kind || KindsItem(world) is not { } item) return false;
        if ((HomeLife.Value(world, npc, "hunger", ms) ?? 100) >= c.EatBelow || BodySymptoms.Refusing(world, npc, "hunger", ms) is not null) return false;
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household || FoodSpoilage.KindStock(world, household, kind.Id, ms, item.Resource) <= 0) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || world.ObjectCatalog is not { } catalog) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        int best = -1;
        string? useId = null;
        int shortest = int.MaxValue;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses }) continue;
            foreach (var u in uses)
                if (u is { Action: null, Hidden: false, Produces: null, Consumes: [{ } only] } && only.Resource == item.Resource && u.DurationMin < shortest
                    && u.Effects.Any(e => e.Need == "hunger" && e.PerHour > 0)) { best = i; useId = u.Id; shortest = u.DurationMin; }
        }

        return useId is not null && ObjectUsage.Begin(world, ctx, npc, home.Id.Value, best, useId).IsSuccess;
    }

    /// <summary>O preço do tipo no balcão: o do alimento vezes o fator do tipo (ao menos 1).</summary>
    internal static long PriceOf(FoodKind kind, long price) => price <= 0 ? 0 : Math.Max(1, (long)Math.Round(price * kind.Price));

    /// <summary>O que o balcão tem do tipo: a fração do dado no estoque do alimento.</summary>
    internal static long ShelfOf(FoodKind kind, long stock) => (long)Math.Floor(stock * kind.Shelf + 1e-9);
}
