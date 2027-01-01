using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Players;

/// <summary>#1368: o alcance das mãos é em três dimensões, igual para jogador e NPC: quem está no ar (voo, salto, parede, telhado) não toca no que está
/// lá embaixo, nem quem está no chão toca em quem passa por cima. Só há conta com alguém no ar: com os dois na mesma altura vale a regra do chão de
/// quem pergunta, e num mundo sem poderes nada é lido. O alcance é o do braço de qualquer um (<see cref="PlayerRules.StrikeReachM"/>).</summary>
internal static class HandReach
{
    /// <summary>O que se responde de onde se está, sem tocar em nada do lugar: a vontade, a corte, o ritual, a proposta e o que já vai nas mãos.</summary>
    private static bool AtHand(string kind) => kind is PlayerInteractions.WillKind or PlayerCustody.Kind or PlayerRite.Kind or LifeOffers.Kind
        or PlayerInteractions.CrossingKind or PlayerInteractions.RiftKind or CarLift.Kind;

    /// <summary>O que pede os pés no chão: a porta e a escada são um passo; o móvel e a árvore, o corpo parado diante deles.</summary>
    private static bool NeedsFeet(string kind) => kind is "door" or "stairs" or "elevator" or "object" or "nature" or PlayerFirewood.Kind;

    /// <summary>A diferença de altura entre os dois corpos deixa um chegar às mãos do outro (a distância no chão é a regra de quem pergunta).</summary>
    public static bool Level(WorldState world, Npc a, Npc b) =>
        !world.Extraordinary.Enabled || Math.Abs(PowerMobility.HeightM(world, a) - PowerMobility.HeightM(world, b)) <= world.Players.StrikeReachM;

    /// <summary>Os dois se tocam: em alturas diferentes, a distância inteira cabe no braço.</summary>
    public static bool Touches(WorldState world, Npc a, Npc b) =>
        !world.Extraordinary.Enabled || PowerMobility.HeightM(world, a) == PowerMobility.HeightM(world, b)
        || PlayerCombat.MetersBetween(world, a, b) <= world.Players.StrikeReachM;

    /// <summary>#1361: no ar, na parede ou no telhado, conversar vale com quem está ali ao lado, na mesma altura.</summary>
    public static bool Speaks(WorldState world, Npc npc, long id) =>
        world.FindNpc(new NpcId(id)) is { IsAlive: true } other && PlayerGround.SameLevel(npc, other) && Beside(PlayerGround.PoseOf(world, npc), PlayerGround.PoseOf(world, other)) && Touches(world, npc, other);

    private static bool Beside(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= 1;

    /// <summary>Do corpo no ar à borda mais perto da célula, no chão.</summary>
    private static bool Touches(WorldState world, Npc npc, CellCoord cell)
    {
        var (x, y) = PlayerCombat.Where(world, npc);
        double dx = Math.Max(Math.Max(cell.X - x, x - cell.X - 1), 0) * world.Players.CellM, dy = Math.Max(Math.Max(cell.Y - y, y - cell.Y - 1), 0) * world.Players.CellM;
        double high = PowerMobility.HeightM(world, npc);
        return dx * dx + dy * dy + high * high <= world.Players.StrikeReachM * world.Players.StrikeReachM;
    }

    /// <summary>Do que o chão ofereceria, o que resta a quem está no ar: o que o motor aceitaria dali.</summary>
    public static List<InteractionOffer> FromTheAir(WorldState world, Npc npc, List<InteractionOffer> offers)
    {
        var left = new List<InteractionOffer>();
        foreach (var offer in offers)
        {
            bool self = AtHand(offer.Kind) || offer.Kind == LifeRequests.Kind && offer.Id == LifeRequests.Self;
            if (NeedsFeet(offer.Kind) || offer.Kind == LifeRequests.Kind && !self) continue;
            bool speaks = offer.Kind == "person" && Speaks(world, npc, offer.Id);
            var verbs = offer.Verbs.Where(v => speaks && v == "talk" || PlayerBody.ForInteraction(offer.Kind, v) is null or ActionType.Travel or ActionType.UsePower).ToList();
            if (verbs.Count == 0 && !(speaks && offer.Social is not null) || !self && offer.Kind != "person" && !Touches(world, npc, new CellCoord(offer.X, offer.Y))) continue; // a pessoa já veio medida
            left.Add(offer with { Verbs = verbs, Uses = offer.Uses?.Where(u => verbs.Contains(u.Id)).ToList(), Social = speaks ? offer.Social : null });
        }
        return left;
    }
}
