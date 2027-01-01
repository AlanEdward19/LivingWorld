using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Favors;

/// <summary>#1444: o que se faz para cumprir um pedido. Tudo sai de alguém: a comida da despensa, a moeda da carteira, o tempo e o risco. O mesmo ato para o morador e para
/// quem o jogador conduz; o que falta é dito, e nada muda.</summary>
internal static class FavorDeeds
{
    /// <summary>O que <paramref name="helper"/> pode dar sem se arruinar: o morador guarda para os seus; quem o jogador conduz dá o que tem.</summary>
    private static long Spare(WorldState world, FavorRules rules, Npc helper, bool food)
    {
        var home = helper.Household is { } h ? world.FindHousehold(h) : null;
        int mouths = helper.ControllerId is null ? Math.Max(1, home?.Members.Count ?? 1) : 0;
        return food ? home is null ? 0 : home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) - (long)mouths * rules.KeepFoodDays
            : helper.Wallet.Amount - (long)mouths * rules.KeepCoinDays * FavorNeeds.UnitPrice(world);
    }

    /// <summary>Quem <paramref name="helper"/> tem de ter ao lado para cumprir: quem pediu, ou quem espera a notícia ou a vingança.</summary>
    internal static long Partner(Favor favor) => favor.Kind switch
    {
        FavorKinds.News => favor.Amount,
        FavorKinds.Revenge => favor.Subject,
        _ => favor.From,
    };

    /// <summary>O morador tem como cumprir?</summary>
    internal static bool Able(WorldState world, FavorRules rules, Favor favor, Npc helper) => favor.Kind switch
    {
        FavorKinds.Food => Spare(world, rules, helper, food: true) > 0 || Spare(world, rules, helper, food: false) >= FavorNeeds.UnitPrice(world),
        FavorKinds.Debt or FavorKinds.Repair => Spare(world, rules, helper, food: false) >= favor.Amount,
        _ => true,
    };

    /// <summary>Faz. Devolve o que falta para poder (nulo = feito, ao menos em parte).</summary>
    internal static string? Do(WorldState world, TickContext ctx, FavorRules rules, Favor favor, Npc helper, Npc from, FavorKindRule rule, long missing)
    {
        switch (favor.Kind)
        {
            case FavorKinds.Food:
                {
                    var food = new ResourceType(world.EconomyRules.FoodResourceId);
                    long give = Math.Min(missing, Spare(world, rules, helper, food: true));
                    if (give > 0 && helper.Household is { } h && world.FindHousehold(h)!.Withdraw(food, give).IsSuccess)
                    {
                        world.FindHousehold(new HouseholdId(favor.Subject))!.Deposit(food, give);
                        Gave(ctx, helper, from, give, "|food");
                        return null;
                    }
                    long coins = Math.Min(missing * FavorNeeds.UnitPrice(world), Spare(world, rules, helper, food: false));
                    return coins > 0 && Pay(ctx, helper, from, coins) ? null : "a sua despensa e a sua carteira estão vazias";
                }
            case FavorKinds.Repair:
                return Spare(world, rules, helper, food: false) >= missing && Pay(ctx, helper, from, missing) ? null : $"são {missing} moedas, e você não tem tanto";
            case FavorKinds.Debt:
                var loan = FavorNeeds.Loan(world, favor.Subject)!;
                if (Spare(world, rules, helper, food: false) < missing || !helper.TryDebitWallet(new Money(missing)).IsSuccess) return $"são {missing} moedas, e você não tem tanto";
                Debts.PayLender(world, ctx, loan, missing);
                loan.Missed = 0;
                if (loan.Balance <= 0) Debts.Repaid(world, ctx, loan);
                Gave(ctx, helper, from, missing, "");
                return null;
            case FavorKinds.Sick:
                Tend(world, ctx, favor, helper, from);
                Gave(ctx, helper, from, 0, "|" + favor.Kind);
                return null;
            case FavorKinds.Loss or FavorKinds.Fear:
                PsycheMechanic.Eased(world, from, FavorNeeds.EmotionOf(favor.Kind), rule.Relief, ctx.CurrentTick);
                return null; // como a visita: aproxima os dois (Thank), mas não é caridade. Contada assim, um ano de sofrimento deixava a pessoa mais generosa que um ano de paz
            case FavorKinds.Company:
                foreach (var one in new[] { from, helper }) one.SetSocial(100, ctx.CurrentTick); // conversar de verdade, como no convívio de sempre
                PsycheMechanic.Eased(world, from, Emotion.Loneliness, rule.Relief, ctx.CurrentTick);
                return null; // uma visita não é caridade: aproxima os dois (Thank), sem fama
            case FavorKinds.News:
                if (world.FindNpc(new NpcId(favor.Amount)) is not { IsAlive: true } waiter) return "a pessoa não está mais aqui";
                if (!FavorBook.Unheard(world, favor.Subject, waiter)) return "essa pessoa já sabe";
                DeathNews.HeardOf(world, ctx, favor.Subject, waiter, helper.Id.Value);
                return null;
            default: // vingança: o golpe em si é a luta de sempre (Favors.Struck vê quem bateu)
                if (!FavorNeeds.Fits(world, favor, helper)) return "isso não é para quem tem menos de 18 anos";
                if (world.FindNpc(new NpcId(favor.Subject)) is not { IsAlive: true } target || !Invention.Messages.Near(world, target.CurrentLocation, helper.CurrentLocation)) return "a pessoa não está aqui";
                Violence.Fight(world, ctx, helper, target, "vinganca", ctx.OneShot($"favor-fight-{favor.Id}-{helper.Id.Value}-{ctx.CurrentTick}"));
                return null;
        }
    }

    /// <summary>Cuidar de quem está de cama e só: a parte do risco que vinha de não ter ninguém (<c>UncaredLethalityMultiplier</c>) deixa de pesar, e quem cuida se expõe.</summary>
    private static void Tend(WorldState world, TickContext ctx, Favor favor, Npc helper, Npc from)
    {
        if (FavorNeeds.Case(world, from, favor.Subject) is not { } sick) return;
        double alone = world.DiseaseRulesNow.UncaredLethalityMultiplier;
        bool saved = sick.DeathTick is not null && alone > 1 && ctx.OneShot($"favor-care-{favor.Id}").NextDouble() < 1 - 1 / alone;
        world.ReplaceInfection(sick with { Caregiver = helper.Id, DeathTick = saved ? null : sick.DeathTick });
    }

    private static bool Pay(TickContext ctx, Npc helper, Npc from, long coins)
    {
        if (!helper.TryDebitWallet(new Money(coins)).IsSuccess) return false;
        from.CreditWallet(new Money(coins));
        Gave(ctx, helper, from, coins, "");
        return true;
    }

    /// <summary>O fato de sempre da ajuda dada: a lembrança dos dois, a gratidão e a boa fama de quem ajuda saem dele.</summary>
    private static void Gave(TickContext ctx, Npc helper, Npc from, long amount, string what) =>
        ctx.LogEvent(WorldEventKind.AidGiven, string.Create(CultureInfo.InvariantCulture, $"{helper.Id.Value}|{from.Id.Value}|{amount}{what}"), sourceSystem: FavorSystem.SystemName);
}
