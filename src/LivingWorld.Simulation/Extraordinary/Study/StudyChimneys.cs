using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a viagem de lareira em lareira: de casa, ou de um dos lugares ligados, para outro deles ou de volta para casa.</summary>
internal static class StudyChimneys
{
    private const int NearCells = 4, WorthCells = 14;
    internal const int Home = 0;

    /// <summary>Onde a pessoa chegaria agora: os lugares ligados (o tipo) e a casa (<see cref="Home"/>). Vazio se ela não está junto de uma lareira.</summary>
    internal static List<(int Stop, CellCoord To)> From(WorldState world, StudyPassages passages, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        var stops = new List<(int, CellCoord)>();
        foreach (int type in passages.Stops)
            if (StudyLessons.Building(world, type, npc)?.Location is { } place) stops.Add((type, place));
        if (npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home) stops.Add((Home, home.Location));
        return stops.Exists(s => StudySecrets.Near(s.Item2, at, NearCells)) ? stops.FindAll(s => !StudySecrets.Near(s.Item2, at, NearCells)) : [];
    }

    /// <summary>Paga e vai. O motivo, se não dá.</summary>
    internal static string? Go(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc, int stop)
    {
        if (rules.Society?.Passages is not { } passages || From(world, passages, npc).FindIndex(s => s.Stop == stop) is not (>= 0 and var i)) return "não há lareira ligada por perto";
        if (world.IsHeld(npc.Id)) return "você não pode sair daqui";
        if (passages.Price > 0 && !Paid(world, rules.Society, npc, passages.Price)) return $"falta dinheiro para {passages.Name}";
        TeleportMechanic.Move(world, ctx, npc, From(world, passages, npc)[i].To);
        return null;
    }

    private static bool Paid(WorldState world, StudySociety society, Npc npc, int price)
    {
        if (society.Coin is { } coin) return StudyMoney.Pay(world, coin, npc, price, null);
        if (!npc.TryDebitWallet(new Money(price)).IsSuccess) return false;
        world.FindActiveCity(npc.City)?.CreditTreasury(new Money(price));
        return true;
    }

    /// <summary>A aula vai começar e ele ainda está em casa, longe: vai pela lareira, se paga.</summary>
    internal static void ToClass(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc, int place)
    {
        if (npc.ControllerId is not null || npc.CurrentAction is LivingWorld.Domain.Behavior.ActionType.Sleep or LivingWorld.Domain.Behavior.ActionType.Travel || rules.Society?.Passages is not { } passages || !passages.Stops.Contains(place)) return;
        if (StudyLessons.PlaceOf(world, place, npc) is { } to && !StudySecrets.Near(PlayerGround.PoseOf(world, npc), to, WorthCells)) Go(world, ctx, rules, npc, place);
    }
}
