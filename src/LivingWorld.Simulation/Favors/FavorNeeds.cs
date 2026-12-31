using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Favors;

/// <summary>Uma necessidade real de <c>From</c>, medida no estado do motor.</summary>
public readonly record struct FavorNeed(string Kind, Npc From, long Subject, long Amount);

/// <summary>#1444: de onde nasce um pedido: fome, dívida, doença, luto, medo, solidão, notícia por dar, casa quebrada, sede de vingança. Só lê o que o motor já sabe; sem
/// necessidade não há pedido, e o pedido acaba quando ela acaba (<see cref="Amount"/> volta nulo), seja quem for que a resolveu.</summary>
internal static class FavorNeeds
{
    /// <summary>As necessidades de hoje, na ordem dos tipos do dado e do livro de cada uma. Com <paramref name="only"/>, só as dele.</summary>
    internal static List<FavorNeed> All(WorldState world, FavorRules rules, Npc? only = null)
    {
        var found = new List<FavorNeed>();
        foreach (var kind in rules.Kinds)
            switch (kind.Id)
            {
                case FavorKinds.Food or FavorKinds.Repair:
                    foreach (var home in world.Households)
                        if ((only is null || only.Household == home.Id) && SpeaksFor(world, home) is { } head)
                            Add(kind, only ?? head, kind.Id == FavorKinds.Food ? home.Id.Value : home.Dwelling?.Value ?? 0);
                    break;
                case FavorKinds.Debt when world.CreditOn:
                    foreach (var loan in world.CreditBook.Loans)
                        if (loan.Missed >= kind.Line && world.FindNpc(new NpcId(loan.Borrower)) is { } debtor) Add(kind, debtor, loan.Id);
                    break;
                case FavorKinds.Sick:
                    foreach (var infection in world.Infections)
                        if (infection is { Symptomatic: true, Bedridden: true, Caregiver: null } && world.FindNpc(infection.Npc) is { } sick) Add(kind, sick, infection.Disease);
                    break;
                case FavorKinds.Loss or FavorKinds.Fear:
                    foreach (var npc in only is null ? world.AliveNpcIndex.Alive : [only])
                        if (Felt(world, kind, npc) && Cause(world, kind.Id, npc) is { } other) Add(kind, npc, other);
                    break;
                case FavorKinds.Company:
                    foreach (var npc in only is null ? world.AliveNpcIndex.Alive : [only]) Add(kind, npc, 0);
                    break;
                case FavorKinds.News when world.DeathNews is { } news:
                    foreach (var entry in news.Entries)
                        if (entry.Found && Bearer(world, entry, only) is { } bearer) Add(kind, bearer, entry.Dead);
                    break;
                case FavorKinds.Revenge when world.CrimeOn:
                    foreach (var grudge in world.Crime!.Grudges)
                        if (grudge.Motive == "vinganca" && grudge.Intensity >= kind.Line && world.FindNpc(new NpcId(grudge.Holder)) is { } holder) Add(kind, holder, grudge.Target);
                    break;
            }
        return found;

        void Add(FavorKindRule kind, Npc from, long subject)
        {
            if ((only is null || only.Id == from.Id) && Amount(world, kind, from, subject) is { } amount) found.Add(new FavorNeed(kind.Id, from, subject, amount));
        }
    }

    /// <summary>Quanto falta agora do que se pediu; nulo = não falta mais (ou quem pediu já não está no mundo).</summary>
    internal static long? Amount(WorldState world, FavorKindRule kind, Npc from, long subject)
    {
        if (!from.IsAlive || from.IsAway || world.IsHeld(from.Id) || !Grown(world, from)) return null;
        switch (kind.Id)
        {
            case FavorKinds.Food:
                {
                    if (!world.EconomyRules.Enabled || world.FindHousehold(new HouseholdId(subject)) is not { } home || from.Household != home.Id) return null;
                    var (mouths, coins) = Means(world, home);
                    long food = world.EconomyRules.FoodIn(home.Stock) + Shortfall.DryFood(world, home), aim = (long)(mouths * kind.Relief);
                    return food < mouths * kind.Line && coins < mouths * kind.Relief * UnitPrice(world) ? aim - food : null;
                }
            case FavorKinds.Debt:
                return Loan(world, subject) is { } loan && loan.Borrower == from.Id.Value && loan.Missed >= kind.Line && Math.Min(loan.Installment, loan.Balance) is > 0 and var due
                    && from.Wallet.Amount < due ? due : null;
            case FavorKinds.Sick:
                return Case(world, from, subject) is { Bedridden: true, Caregiver: null } ? 1 : null;
            case FavorKinds.Loss or FavorKinds.Fear:
                return Felt(world, kind, from) ? 1 : null;
            case FavorKinds.Company:
                return from.SocialAt(world.CurrentDate.TotalHours) < kind.Low || Felt(world, kind, from) ? 1 : null;
            case FavorKinds.News:
                return world.DeathNews?.Of(subject) is { } entry && Unaware(world, entry, from) is { } who ? who.Id.Value : null;
            case FavorKinds.Repair:
                {
                    if (!world.StreetsOn || from.Household is not { } h || world.FindHousehold(h) is not { } home || home.Dwelling is not { } dwelling || dwelling.Value != subject
                        || world.FindBuilding(dwelling) is not { } house || house.DamagePm < kind.Line || RepairWorks.OwnerOf(world, house).Household != h.Value) return null;
                    long missing = RepairWorks.CostOf(world, house.DamagePm) - Means(world, home).Coins;
                    return missing > 0 ? missing : null;
                }
            case FavorKinds.Revenge:
                return world.CrimeOn && world.Crime!.GrudgeOf(from.Id.Value, subject) is { Motive: "vinganca" } grudge
                    && Violence.Intensity(world.CrimeRules!.Violence, grudge, world.CurrentDate.TotalHours, world.Calendar.HoursPerDay) is var heat && heat >= kind.Line
                    && world.FindNpc(new NpcId(subject)) is { IsAlive: true, IsAway: false } target && Grown(world, target) && !world.IsHeld(target.Id) ? heat : null;
            default:
                return null;
        }
    }

    internal static bool Grown(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder;

    internal static long UnitPrice(WorldState world) => Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(world.EconomyRules.FoodResourceId, 1));

    internal static Loan? Loan(WorldState world, long id) => world.CreditOn ? world.CreditBook.Loans.Find(l => l.Id == id) : null;

    internal static Infection? Case(WorldState world, Npc npc, long disease)
    {
        for (int i = world.FirstInfectionIndex(npc.Id); i >= 0 && i < world.Infections.Count && world.Infections[i].Npc == npc.Id; i++)
            if (world.Infections[i].Disease == disease) return world.Infections[i];
        return null;
    }

    /// <summary>Quem fala pela casa: o chefe crescido, senão o primeiro crescido da família.</summary>
    private static Npc? SpeaksFor(WorldState world, Household home)
    {
        if (world.FindNpc(home.Head) is { IsAlive: true, Service: null } head && Grown(world, head)) return head;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true, Service: null } member && Grown(world, member)) return member;
        return null;
    }

    private static (long Mouths, long Coins) Means(WorldState world, Household home)
    {
        long mouths = 0, coins = 0;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } member)
            {
                mouths++;
                if (member.Service is null && !world.IsHeld(id)) coins += member.Wallet.Amount;
            }
        return (mouths, coins);
    }

    internal static Emotion EmotionOf(string kind) => kind switch { FavorKinds.Loss => Emotion.Grief, FavorKinds.Company => Emotion.Loneliness, _ => Emotion.Fear };

    private static bool Felt(WorldState world, FavorKindRule kind, Npc npc) =>
        PsycheMechanic.EmotionOf(world, npc, EmotionOf(kind.Id), world.CurrentDate.TotalHours) >= kind.Line;

    /// <summary>De quem é o luto, ou de quem se tem medo: a lembrança mais marcante. Nulo = ninguém em particular, e não há o que pedir.</summary>
    private static long? Cause(WorldState world, string kind, Npc npc)
    {
        long? who = null;
        int most = 0;
        foreach (var memory in npc.Psyche?.Memories ?? [])
        {
            bool fits = kind == FavorKinds.Loss
                ? memory.Kind is LifeEventKind.ChildDied or LifeEventKind.SpouseDied or LifeEventKind.ParentDied or LifeEventKind.SiblingDied or LifeEventKind.FriendDied
                : memory.Kind is LifeEventKind.Violence or LifeEventKind.Robbed or LifeEventKind.KinMurdered && world.FindNpc(new NpcId(memory.Other)) is { IsAlive: true };
            if (fits && memory.Other > 0 && memory.Salience > most) (who, most) = (memory.Other, memory.Salience);
        }
        return who;
    }

    /// <summary>Quem já sabe da morte e pede que levem a notícia: o primeiro crescido que sabe e não está perto de quem espera.</summary>
    private static Npc? Bearer(WorldState world, UnheardDeath entry, Npc? only)
    {
        foreach (long id in entry.Knowers)
            if ((only is null || only.Id.Value == id) && world.FindNpc(new NpcId(id)) is { IsAlive: true } knower && Grown(world, knower)) return knower;
        return null;
    }

    private static Npc? Unaware(WorldState world, UnheardDeath entry, Npc from)
    {
        foreach (var waiter in entry.Waiting)
            if (waiter.Id != from.Id.Value && world.FindNpc(new NpcId(waiter.Id)) is { IsAlive: true, IsAway: false } who && Grown(world, who)) return who;
        return null;
    }
}
