using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

public static partial class PlayerInteractions
{
    /// <summary>#868: quem está numa barraca da feira (compra, passeia ou vende) conversa com o corpo que está ao lado. A ida segue marcada: a pessoa vai embora na hora dela.</summary>
    private static void AtFairStall(WorldState world, Npc npc, Npc other, CellCoord at, List<InteractionOffer> offers)
    {
        if (npc.Interior is not null || FairGround.StallOf(world, other) is not { } stall || Chebyshev(stall.Cell, at) > 1 || !PlayerGround.SameLevel(npc, other)) return;
        bool unnamed = PossessorLore.NameUnknown(world, npc, other);
        offers.Add(Offer("person", other.Id.Value, unnamed ? PossessorLore.NameFor(world, npc, other) : other.Name, ["talk"], stall.Cell) with { Unnamed = unnamed ? true : null });
    }
}

/// <summary>#868: onde está quem não está à mão, dito como é: a recusa dizia "está no trabalho" a quem só fazia a feira.</summary>
public static class AwayWords
{
    public static string Of(WorldState world, Npc npc) => CareerWork.ErrandOf(world, npc)?.Kind switch
    {
        null => world.Careers?.JobOf(npc.Id.Value) is { ReturnMs: > 0 } ? "está no trabalho" : "está fora de casa",
        FairSellers.Selling => "está vendendo na feira",
        "fair" => "está fazendo a feira",
        "market" or "store" or "clothes" or "parts" => "saiu para comprar",
        "meal" => "está comendo fora",
        "call" => "está atendendo um chamado",
        _ => "está fora de casa",
    };
}
