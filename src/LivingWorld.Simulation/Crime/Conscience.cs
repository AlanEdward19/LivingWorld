using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1426: o caráter e os laços como freio, iguais para todo mundo: quanto a pessoa se recusa a tomar dos outros, o que ela tenta antes, e quanto segura a mão quem tem força fora do comum.
/// Os frios ficam como sempre foram.</summary>
internal static class Conscience
{
    /// <summary>Traço de 0 a 100: daqui para cima começa a pesar, e em mais <see cref="Span"/> pesa tudo.</summary>
    private const double From = 50, Span = 25;
    /// <summary>A fome de um filho (0 a 1) a partir da qual até quem nunca tomaria nada pode fazê-lo, e a parte da chance que sobra para ele.</summary>
    private const double StarvingChild = 0.5, LastResort = 0.02;
    /// <summary>Dias de comida e água que a ajuda dos seus cobre, e que quem ajuda guarda para cada um da casa dele.</summary>
    private const int ReliefDays = 7, KeepDays = 14;
    /// <summary>O afeto a partir do qual quem não é parente é um dos seus.</summary>
    private const double Close = 50;

    /// <summary>Quanto a pessoa se recusa a tomar dos outros à força (0 = nada a impede, 1 = não faz por aperto comum): o altruísmo, a honestidade (responsável e cordata) ou a lealdade de quem tem
    /// família por perto, o que pesar mais. Em quem é frio com os outros, honestidade e lealdade aos seus não protegem o estranho.</summary>
    internal static double Scruple(WorldState world, Npc npc)
    {
        var p = npc.Personality;
        double warm = Math.Clamp((p.Altruism - 20) / 20.0, 0, 1);
        double own = Math.Max(Weigh((p.Conscientiousness + p.Agreeableness) / 2.0), p.Loyalty > From && HasFamily(world, npc) ? Weigh(p.Loyalty) : 0);
        return Math.Max(Weigh(p.Altruism), warm * own);
    }

    private static double Weigh(double trait) => Math.Clamp((trait - From) / Span, 0, 1);

    /// <summary>A parte da chance de assaltar ou roubar que o caráter deixa passar (1 = toda). <paramref name="hungry"/>: o aperto é a fome em casa; com um filho dele passando fome de verdade sobra
    /// uma chance pequena mesmo para quem nunca tomaria nada. <paramref name="lacksNothing"/>: só tem menos que os outros, e isso sozinho não leva à violência quem não é frio.</summary>
    internal static double Yields(WorldState world, Npc npc, bool hungry, long now, bool lacksNothing = false)
    {
        double left = 1 - Scruple(world, npc);
        if (lacksNothing) left = Math.Min(left, Math.Clamp((From - npc.Personality.Altruism) / Span, 0, 1));
        return left < LastResort && hungry && ChildStarves(world, npc, now) ? LastResort : left;
    }

    private static bool ChildStarves(WorldState world, Npc npc, long now)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return false;
        foreach (var member in home.Members)
            if (world.FindNpc(member) is { IsAlive: true } child && (child.MotherId == npc.Id || child.FatherId == npc.Id)
                && world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) == LifeStage.Child && Theft.NeedOf(world.TheftRules, child, now) >= StarvingChild) return true;
        return false;
    }

    /// <summary>Mora com alguém da família: cônjuge, pai, mãe, filho ou irmão.</summary>
    internal static bool HasFamily(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return false;
        foreach (var member in home.Members)
            if (member != npc.Id && world.FindNpc(member) is { IsAlive: true } other && IsKin(npc, other)) return true;
        return false;
    }

    private static bool IsKin(Npc a, Npc b) => a.Spouse == b.Id || b.MotherId == a.Id || b.FatherId == a.Id || a.MotherId == b.Id || a.FatherId == b.Id
        || a.MotherId is { } m && b.MotherId == m || a.FatherId is { } f && b.FatherId == f;

    /// <summary>Quem quase tomou de alguém e se recusou pede aos seus: o parente ou amigo que pode e quer dá do que lhe sobra. A moeda só muda de carteira e fica na lembrança. Sem ninguém, continuam as
    /// saídas de todo dia (a esmola, a procura de trabalho e, na fome, o furto de comida). Devolve quanto recebeu.</summary>
    internal static long AskOwn(WorldState world, TickContext ctx, Npc npc)
    {
        var economy = world.EconomyRules;
        long day = 2 * Math.Max(1, economy.PriceFloor.GetValueOrDefault(economy.FoodResourceId, 1)); // comida e água de um dia
        long mouths = npc.Household is { } id && world.FindHousehold(id) is { } home ? Math.Max(1, home.Members.Count) : 1;
        long due = world.Credit?.Loans.Find(l => l.Borrower == npc.Id.Value && l.Balance > 0 && l.Missed > 0) is { } loan ? Math.Min(loan.Installment, loan.Balance) : 0;
        long missing = Math.Max(due, mouths * day * ReliefDays) - npc.Wallet.Amount;
        if (missing <= 0) return 0;
        var own = new SortedDictionary<long, Npc>();
        foreach (var kin in Violence.KinOf(world, npc)) own[kin.Id.Value] = kin;
        foreach (var target in world.RelationshipTargetsOf(npc.Id))
            if (world.FindNpc(target) is { IsAlive: true } friend && Likes(world, friend, npc) >= Close) own[friend.Id.Value] = friend;
        var rng = ctx.OneShot($"conscience-ask-{npc.Id.Value}-{ctx.CurrentTick}");
        long got = 0;
        foreach (var helper in own.Values)
        {
            if (got >= missing) break;
            double will = rng.NextDouble();
            if (helper.ControllerId is not null || helper.IsAway || helper.City != npc.City || world.IsHeld(helper.Id) || world.LifeStageRules.LifeStageOf(helper.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            double close = IsKin(npc, helper) ? 1 : Likes(world, helper, npc) / 100.0;
            if (will >= helper.Personality.Altruism / 100.0 * (0.4 + 0.6 * close)) continue; // como na ajuda entre casas
            long keep = day * KeepDays * (helper.Household is { } h && world.FindHousehold(h) is { } theirs ? Math.Max(1, theirs.Members.Count) : 1);
            long give = Math.Min(missing - got, helper.Wallet.Amount - keep);
            if (give <= 0 || !helper.TryDebitWallet(new Money(give)).IsSuccess) continue;
            npc.CreditWallet(new Money(give));
            got += give;
            MutualAidSystem.Thank(world, ctx, npc, helper);
            ctx.LogEvent(WorldEventKind.AidGiven, $"{helper.Id.Value}|{npc.Id.Value}|{give}", sourceSystem: MutualAidSystem.SystemName);
        }
        return got;
    }

    private static double Likes(WorldState world, Npc who, Npc whom) =>
        world.Relationships.TryGetValue(new RelationshipKey(who.Id, whom.Id), out var bond) ? bond.Affection : 0;

    /// <summary>A força com que o golpe sai. Quem tem força fora do comum sabe que tem: gente de bem bate como uma pessoa qualquer; o cruel, ou quem odeia aquele ali, não segura nada. Contra quem
    /// aguenta o golpe não há o que segurar, e quem tem a força de todo mundo bate como sempre. Quem um jogador conduz decide por si.</summary>
    /// <param name="full">A força relativa com tudo (músculo, poder e o que a vítima aguenta).</param>
    internal static double Measured(WorldState world, Npc aggressor, Npc victim, double full, long now)
    {
        if (full <= 1 || aggressor.ControllerId is not null || AttributeMechanic.StrengthMultiplier(world, aggressor) <= 1) return full;
        var p = aggressor.Personality;
        double kind = Math.Clamp(((p.Altruism + p.Agreeableness) / 2.0 - 30) / 25.0, 0, 1);
        double hate = world.Crime?.GrudgeOf(aggressor.Id.Value, victim.Id.Value) is { } grudge ? Violence.Intensity(world.CrimeRules!.Violence, grudge, now, world.Calendar.HoursPerDay) / 100.0 : 0;
        return full + (1 - full) * kind * (1 - hate);
    }
}
