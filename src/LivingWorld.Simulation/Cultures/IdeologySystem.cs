using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Ideologia (#61, fase 24), uma vez por ano, antes da virada da cultura e só com <c>CultureValues.Ideologies</c>: no ano em que um
/// acontecimento marcou a cidade, alguém dela pode passar a pregar outro jeito de viver (dois eixos dos próprios valores, mudados); quem gosta de
/// adeptos, ou mora com eles, adere conforme já pensa parecido; o adepto anda na direção do que ela prega. O que muda no mundo passa pelos valores
/// da pessoa: a decisão, a ajuda, a migração e, pelo perfil da cidade, as normas e a cisão de um povo.</summary>
[LivingCapability("IDEOLOGY", Events = [WorldEventKind.IdeologyFounded, WorldEventKind.IdeologyAdopted, WorldEventKind.IdeologyFaded],
    Consumers = ["culture.values", "behavior.decision", "family.mutual-aid", "timeline.ideologies"])]
[RunsAfter(typeof(SpatialSettlementFoundingSystem))]
public sealed class IdeologySystem : ISimulationSystem
{
    public const string SystemName = "ideology";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.CultureModel is not { Rules.Ideologies: { Enabled: true } rules } model || world.Cultures is not { } ledger) return;
        var adults = world.AliveNpcIndex.Alive.Where(n => n is { IsAlive: true, CultureValues: not null } && !CultureSystem.IsChild(world, n)).ToList();
        Forget(world, ctx, ledger);
        Spread(world, ctx, rules, model, ledger, adults);
        Found(world, ctx, rules, model, ledger, adults);
        foreach (var ideology in ledger.Ideologies ?? [])
            foreach (var follower in ideology.Followers) Convince(world, rules, ideology, follower.Npc);
        ledger.Acting = null;
    }

    /// <summary>Quem morreu ou deixou de ter vida própria no mundo sai da conta; a ideologia sem ninguém acaba e fica como lembrança.</summary>
    private static void Forget(WorldState world, TickContext ctx, CultureLedger ledger)
    {
        foreach (var ideology in ledger.Ideologies ?? [])
        {
            if (ideology.EndedAtTick is not null) continue;
            ideology.Followers.RemoveAll(f => world.FindNpc(new NpcId(f.Npc)) is not { IsAlive: true, CultureValues: not null });
            EndIfEmpty(ctx, ideology);
        }
    }

    private static void EndIfEmpty(TickContext ctx, Ideology ideology)
    {
        if (ideology.Followers.Count > 0) return;
        ideology.EndedAtTick = ctx.CurrentTick;
        ctx.LogEvent(WorldEventKind.IdeologyFaded, FormattableString.Invariant($"{ideology.Id}|{ideology.City}|{ideology.Ever}"), SystemName, ideology.Event);
    }

    /// <summary>Todos olham para os adeptos do começo do ano: a ordem de ninguém importa. Quem adere hoje só convence alguém no ano que vem.</summary>
    private static void Spread(WorldState world, TickContext ctx, IdeologyRules rules, CultureModel model, CultureLedger ledger, List<Npc> adults)
    {
        if (ledger.Ideologies is not { } all || all.TrueForAll(i => i.EndedAtTick is not null)) return;
        var follows = new Dictionary<long, Ideology>();
        foreach (var ideology in all)
            foreach (var follower in ideology.Followers) follows[follower.Npc] = ideology;

        var joining = new List<(Ideology Ideology, IdeologyFollower Follower, Npc Person)>();
        var leaving = new List<(Ideology Ideology, long Npc)>();
        foreach (var npc in adults)
        {
            if (npc.ControllerId is not null) continue; // o que o personagem do jogador segue é escolha dele: não entra nem sai sozinho
            var close = CloseTo(world, model.Rules, npc);
            long draw = unchecked(npc.Id.Value * 1_000_003L + ctx.CurrentTick);
            if (follows.TryGetValue(npc.Id.Value, out var own))
            {
                if (own.Founder != npc.Id.Value && !close.Exists(c => follows.GetValueOrDefault(c) == own)
                    && ctx.DrawFor("ideology-lapse", draw) < rules.LapsePerYear) leaving.Add((own, npc.Id.Value));
                continue;
            }
            Ideology? best = null;
            double chance = 0;
            foreach (var ideology in all) // em ordem de nascimento: no empate, a mais antiga
            {
                int among = close.Count(c => follows.GetValueOrDefault(c) == ideology);
                if (among == 0) continue;
                double here = rules.ConversionPerYear * among / close.Count * (1 - ideology.DistanceTo(npc.CultureValues!));
                if (here > chance) (best, chance) = (ideology, here);
            }
            if (best is null || ctx.DrawFor("ideology-adopt", draw) >= chance) continue;
            joining.Add((best, new IdeologyFollower(npc.Id.Value, ctx.CurrentTick, close.First(c => follows.GetValueOrDefault(c) == best)), npc));
        }

        foreach (var (ideology, npc) in leaving) ideology.Followers.RemoveAll(f => f.Npc == npc);
        foreach (var (ideology, follower, person) in joining) Join(world, ctx, ideology, follower, person);
        foreach (var ideology in all) if (ideology.EndedAtTick is null) EndIfEmpty(ctx, ideology);
    }

    private static void Join(WorldState world, TickContext ctx, Ideology ideology, IdeologyFollower follower, Npc person)
    {
        ideology.Add(follower);
        ctx.LogEvent(WorldEventKind.IdeologyAdopted, FormattableString.Invariant($"{ideology.Id}|{follower.Npc}|{follower.From ?? -1}"), SystemName, ideology.Event);
        Denominating.AtBirth(world, ctx, Denominating.OfIdeology(ideology.Id), person.Culture.Id, follower.Npc);
    }

    /// <summary>Os seus: os adultos da casa e a gente de quem a pessoa gosta (o mesmo afeto que faz alguém contar como par na cultura), por id.</summary>
    private static List<long> CloseTo(WorldState world, CultureRules rules, Npc npc)
    {
        var close = new SortedSet<long>();
        if (npc.Household is { } home && world.FindHousehold(home) is { } household)
            foreach (var member in household.Members)
                if (world.FindNpc(member) is { IsAlive: true } other && !CultureSystem.IsChild(world, other)) close.Add(member.Value);
        if (world.RelationshipsFrom(npc.Id) is { } ties)
        {
            var targets = world.RelationshipTargetsOf(npc.Id);
            for (int i = 0; i < ties.Count; i++)
                if (ties[i].Affection >= rules.PeerMinAffection && world.FindNpc(targets[i]) is { IsAlive: true }) close.Add(targets[i].Value);
        }
        close.Remove(npc.Id.Value);
        return [.. close];
    }

    private static void Found(WorldState world, TickContext ctx, IdeologyRules rules, CultureModel model, CultureLedger ledger, List<Npc> adults)
    {
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value).ToList())
        {
            if (ledger.Year.Find(e => e.City == city.Id.Value) is not { } year) continue;
            var people = adults.Where(n => n.City == city.Id).ToList();
            if (people.Count == 0) continue;
            var (cause, push) = CultureSystem.MarkOf(year, world.AliveNpcIndex.Alive.Count(n => n.IsAlive && n.City == city.Id));
            if (push < rules.MinShock * CultureModel.Scale / 100) continue;
            var rng = ctx.OneShot(FormattableString.Invariant($"ideology-{city.Id.Value}-{ctx.CurrentTick}"));
            if (rng.NextDouble() >= rules.FoundingPerYear) continue;
            var free = people.Where(n => n.ControllerId is null && ledger.Ideologies?.Exists(i => i.Followers.Exists(f => f.Npc == n.Id.Value)) != true).ToList();
            if (free.Count == 0) continue;
            // quem é aberto ao novo e ambicioso tem mais chance de ser o fundador
            var founder = free.MaxBy(n => (rng.NextDouble() * (1 + n.Personality.Openness + n.Personality.Ambition), -n.Id.Value))!;
            Preach(world, ctx, rules, ledger, founder, Mutate(rules, founder.CultureValues!, year, rng), cause);
        }
    }

    /// <summary>A mutação: o eixo que o acontecimento mais empurrou, na direção dele, e outros ao acaso. Junto da ponta da faixa, vira para o outro lado.</summary>
    private static SortedDictionary<int, int> Mutate(IdeologyRules rules, int[] own, CityExperience year, WorldRng rng)
    {
        var axes = Enumerable.Range(0, own.Length).OrderByDescending(i => Math.Abs(year.People[i] + year.Whole[i])).ThenBy(i => i).ToList();
        int step = (int)Math.Round(rules.MutationPoints * CultureModel.Scale / 100);
        var changed = new SortedDictionary<int, int>();
        while (changed.Count < rules.MutatedAxes)
        {
            int axis = axes[changed.Count == 0 ? 0 : (int)(rng.NextDouble() * axes.Count)];
            axes.Remove(axis);
            int sign = changed.Count == 0 ? Math.Sign(year.People[axis] + year.Whole[axis]) : rng.NextDouble() < 0.5 ? -1 : 1;
            if (sign == 0) sign = 1;
            int room = sign > 0 ? CultureModel.Scale - own[axis] : own[axis];
            changed[axis] = Math.Clamp(own[axis] + (room * 2 < step ? -sign : sign) * step, 0, CultureModel.Scale);
        }
        return changed;
    }

    /// <summary>O fundador passa a pregar o que mudou nele; se isso já é quase o que uma ideologia viva prega, ele adere a ela.</summary>
    internal static Ideology Preach(WorldState world, TickContext ctx, IdeologyRules rules, CultureLedger ledger, Npc founder,
        SortedDictionary<int, int> preached, long? cause)
    {
        var all = ledger.Ideologies ??= [];
        var near = all.Where(i => i.EndedAtTick is null).Select(i => (Ideology: i, Distance: Between(i, preached, founder.CultureValues!)))
            .Where(i => i.Distance * 100 < rules.MinDistance).OrderBy(i => i.Distance).ThenBy(i => i.Ideology.Id).FirstOrDefault().Ideology;
        if (near is not null)
        {
            ledger.Acting = null;
            Join(world, ctx, near, new IdeologyFollower(founder.Id.Value, ctx.CurrentTick), founder);
            return near;
        }

        var born = new Ideology
        {
            Id = all.Count + 1,
            Founder = founder.Id.Value,
            City = founder.City.Value,
            FoundedAtTick = ctx.CurrentTick,
            Axes = [.. preached.Keys],
            Values = [.. preached.Values],
        };
        born.Add(new IdeologyFollower(founder.Id.Value, ctx.CurrentTick));
        all.Add(born);
        ledger.Acting = null;
        string what = string.Join(',', preached.Select(p => world.CultureModel!.Rules.Axes[p.Key].Id + (p.Value >= founder.CultureValues![p.Key] ? "+" : "-")));
        born.Event = ctx.LogEvent(WorldEventKind.IdeologyFounded, FormattableString.Invariant($"{born.Id}|{born.Founder}|{born.City}|{what}"), SystemName, cause);
        Denominating.AtBirth(world, ctx, Denominating.OfIdeology(born.Id), founder.Culture.Id, founder.Id.Value);
        return born;
    }

    /// <summary>Distância (0 a 1) nos eixos de uma ou da outra; onde uma nada diz, vale o que a pessoa já pensava.</summary>
    private static double Between(Ideology known, SortedDictionary<int, int> preached, int[] own)
    {
        long sum = 0;
        int count = 0;
        for (int axis = 0; axis < own.Length; axis++)
        {
            int at = Array.IndexOf(known.Axes, axis);
            bool said = preached.TryGetValue(axis, out int value);
            if (at < 0 && !said) continue;
            sum += Math.Abs((at < 0 ? own[axis] : known.Values[at]) - (said ? value : own[axis]));
            count++;
        }
        return sum / (double)count / CultureModel.Scale;
    }

    /// <summary>O adepto anda na direção do que ela prega.</summary>
    private static void Convince(WorldState world, IdeologyRules rules, Ideology ideology, long npc)
    {
        if (world.FindNpc(new NpcId(npc)) is not { CultureValues: { } own } person) return;
        var values = (int[])own.Clone();
        for (int i = 0; i < ideology.Axes.Length; i++)
            values[ideology.Axes[i]] = CultureModel.Toward(values[ideology.Axes[i]], ideology.Values[i], rules.ConvictionPerYear);
        if (!values.AsSpan().SequenceEqual(own)) person.SetCultureValues(values);
    }
}
