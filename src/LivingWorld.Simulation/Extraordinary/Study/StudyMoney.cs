using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o dinheiro próprio do povo. Cada peça em circulação é lastreada pela moeda comum que ficou no cofre de quem troca (sem esse lugar, no da cidade): trocar não cria
/// nem apaga dinheiro. Quem ninguém conduz troca só o que falta para pagar.</summary>
internal static class StudyMoney
{
    private const int NearCells = 8;

    /// <summary>«2 sóis, 3 luas e 5 cobres».</summary>
    internal static string Text(StudyCoin coin, long amount)
    {
        if (amount <= 0) return $"0 {coin.Pieces[^1].Plural}";
        var parts = new List<string>();
        foreach (var piece in coin.Pieces)
        {
            long count = amount / piece.Worth;
            amount %= piece.Worth;
            if (count > 0) parts.Add($"{count} {(count == 1 ? piece.Name : piece.Plural)}");
        }
        return parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.Take(parts.Count - 1))} e {parts[^1]}";
    }

    internal static string Price(WorldState world, long ordinary) =>
        StudySocietyLife.Rules(world)?.Coin is { } coin ? Text(coin, ordinary * coin.PerCoin) : $"{ordinary} moedas";

    internal static Workplace? Bank(WorldState world, StudyCoin coin, CityId city)
    {
        Workplace? any = null;
        foreach (var place in world.Workplaces)
            if (!place.Closed && place.LocationType.Id == coin.Place) { if (place.City == city) return place; any ??= place; }
        return any;
    }

    /// <summary>Perto de quem troca; sem esse lugar no mundo, em qualquer um.</summary>
    internal static bool AtBank(WorldState world, StudyCoin coin, Npc npc) => Bank(world, coin, npc.City) is not { } bank || StudySecrets.Near(bank.Location, PlayerGround.PoseOf(world, npc), NearCells);

    /// <summary>Entrega <paramref name="ordinary"/> moedas comuns e recebe as do povo, menos a parte de quem troca. O motivo, se não dá.</summary>
    internal static string? Buy(WorldState world, StudyCoin coin, Npc npc, long ordinary)
    {
        if (ordinary <= 0 || !npc.TryDebitWallet(new Money(ordinary)).IsSuccess) return $"faltam moedas (são {ordinary})";
        Deposit(world, coin, npc, ordinary);
        StudyPeople.Edit(world, npc.Id).Purse += ordinary * coin.PerCoin * (1000 - coin.FeePm) / 1000;
        return null;
    }

    /// <summary>Devolve as moedas do povo que valem moedas comuns inteiras.</summary>
    internal static string? Sell(WorldState world, StudyCoin coin, Npc npc)
    {
        long ordinary = (StudyPeople.Of(world, npc.Id)?.Purse ?? 0) / coin.PerCoin;
        if (ordinary <= 0) return "o que você tem não chega a uma moeda comum";
        if (!Withdraw(world, coin, npc.City, ordinary)) return "o cofre está vazio agora";
        StudyPeople.Edit(world, npc.Id).Purse -= ordinary * coin.PerCoin;
        npc.CreditWallet(new Money(ordinary));
        return null;
    }

    /// <summary>Paga <paramref name="amount"/> (na peça menor) a <paramref name="shop"/>, que recebe a moeda comum correspondente do cofre. Quem ninguém conduz troca na hora o que falta.</summary>
    internal static bool Pay(WorldState world, StudyCoin coin, Npc payer, long amount, Workplace? shop)
    {
        long has = StudyPeople.Of(world, payer.Id)?.Purse ?? 0;
        if (has < amount && payer.ControllerId is null)
        {
            long perMille = (long)coin.PerCoin * (1000 - coin.FeePm);
            if (Buy(world, coin, payer, ((amount - has) * 1000 + perMille - 1) / perMille) is not null) return false;
        }
        if ((StudyPeople.Of(world, payer.Id)?.Purse ?? 0) < amount) return false;
        long ordinary = amount / coin.PerCoin;
        if (ordinary > 0 && !Withdraw(world, coin, payer.City, ordinary)) return false; // cofre sem lastro agora: ninguém paga com o que a loja não recebe
        StudyPeople.Edit(world, payer.Id).Purse -= amount;
        if (ordinary > 0)
            if (shop is not null) shop.CreditTreasury(new Money(ordinary));
            else world.FindActiveCity(payer.City)?.CreditTreasury(new Money(ordinary));
        return true;
    }

    /// <summary>Quem morre deixa também a moeda do povo: o que o cofre tem dela volta a ser moeda comum na carteira, antes da partilha.</summary>
    internal static void Leave(WorldState world, Npc dead)
    {
        if (StudySocietyLife.Rules(world)?.Coin is not { } coin || (StudyPeople.Of(world, dead.Id)?.Purse ?? 0) / coin.PerCoin is not (> 0 and var ordinary)) return;
        ordinary = Math.Min(ordinary, Bank(world, coin, dead.City)?.Treasury.Amount ?? world.FindActiveCity(dead.City)?.Treasury.Amount ?? 0);
        if (ordinary <= 0 || !Withdraw(world, coin, dead.City, ordinary)) return;
        StudyPeople.Edit(world, dead.Id).Purse -= ordinary * coin.PerCoin;
        dead.CreditWallet(new Money(ordinary));
    }

    private static void Deposit(WorldState world, StudyCoin coin, Npc npc, long ordinary)
    {
        if (Bank(world, coin, npc.City) is { } bank) bank.CreditTreasury(new Money(ordinary));
        else world.FindActiveCity(npc.City)?.CreditTreasury(new Money(ordinary));
    }

    private static bool Withdraw(WorldState world, StudyCoin coin, CityId city, long ordinary) =>
        Bank(world, coin, city) is { } bank ? bank.TryDebitTreasury(new Money(ordinary)).IsSuccess : world.FindActiveCity(city)?.TryDebitTreasury(new Money(ordinary)).IsSuccess == true;
}
