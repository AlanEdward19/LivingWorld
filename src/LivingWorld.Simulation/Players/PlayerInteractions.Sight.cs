using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Players;

// #1504: parede ou porta fechada no meio. O que se faz com a mão, do lugar, sai da oferta (e a ordem, conferida contra ela, é recusada); o móvel,
// a que o corpo anda, fica marcado (`behind`) e o cliente não o mira. Só se olha o que a distância já deixou entrar.
public static partial class PlayerInteractions
{
    /// <summary>O peito do corpo vê alguma das células: sem parede, porta fechada nem laje no meio. Na rua, entre dois pontos da rua, não há conta.</summary>
    private static bool Sees(WorldState world, Npc npc, params IEnumerable<CellCoord> cells)
    {
        bool open = PlayerGround.BuildingIdAt(world, PlayerGround.PoseOf(world, npc)) is null;
        return cells.Any(c => (open && PlayerGround.BuildingIdAt(world, c) is null) || PowerShots.SeesFloor(world, npc, c));
    }

    /// <summary>A peça está toda atrás de parede: a oferta continua (usar é ir até lá pela porta), mas ela não é alvo de quem está aqui.</summary>
    private static bool? Hidden(WorldState world, Npc npc, ObjectDescriptor piece, CellCoord origin, CellCoord cell, int facing) =>
        Sees(world, npc, FurnitureBody.Of(piece, cell, facing).Cells.Select(c => new CellCoord(origin.X + c.X, origin.Y + c.Y))) ? null : true;

    /// <summary>Um na soleira e o outro logo dentro, já conversando: a porta da rua que encosta não corta a conversa (#1450). Começar uma através dela, não.</summary>
    private static bool TalkingAtTheDoor(WorldState world, Npc a, Npc b)
    {
        if (Talks.PartnerOf(world, a) != b) return false;
        long? inA = PlayerGround.InsideBuilding(world, a), inB = PlayerGround.InsideBuilding(world, b);
        if (inA is null == inB is null) return false;
        var (inside, outside) = inA is null ? (b, a) : (a, b);
        return PlayerGround.FloorOf(inside) == 0 && world.FindBuilding(new BuildingId((inA ?? inB)!.Value)) is { } house
            && PlayerGround.DoorOf(house) == (PlayerGround.PoseOf(world, inside), PlayerGround.PoseOf(world, outside));
    }

    private static void DropBehindWalls(WorldState world, Npc npc, List<InteractionOffer> offers)
    {
        for (int i = offers.Count - 1; i >= 0; i--)
        {
            var offer = offers[i];
            var at = new CellCoord(offer.X, offer.Y);
            switch (offer.Kind)
            {
                case "bed" when !Sees(world, npc, at): // deitar leva o corpo até lá
                    offers[i] = offer with { Behind = true };
                    break;
                case "person" when world.FindNpc(new NpcId(offer.Id)) is { } other && PlayerCombat.Walled(world, npc, other) && !TalkingAtTheDoor(world, npc, other):
                case "leaving" or "stall" or EateryKind or FallenKind or StrandedChildren.OfferKind when !Sees(world, npc, at):
                    offers.RemoveAt(i);
                    break;
                case "stock" when !Sees(world, npc, world.FindHousehold(new HouseholdId(offer.Id)) is { } home && Objects.HomeStorage.Of(world, home) is { } place ? place.Cells : [at]):
                    offers.RemoveAt(i);
                    break;
                case "field" or "workshop" when offer.Verbs.Contains("steal") && !Sees(world, npc, at): // trabalhar é ir até lá; furtar é pôr a mão
                    if (offer.Verbs.Count == 1) offers.RemoveAt(i);
                    else offers[i] = offer with { Verbs = [.. offer.Verbs.Where(v => v != "steal")] };
                    break;
            }
        }
    }
}
