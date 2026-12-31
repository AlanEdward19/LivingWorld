using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#746: o que o corpo conduzido faz diante de um incêndio, por escolha dele: entrar na fila dos baldes, encher um balde na fonte e jogá-lo, e tirar alguém de
/// dentro. São os mesmos gestos, a mesma água e o mesmo caminho dos moradores (<see cref="FireCrew"/>, <see cref="FireRescue"/>), e quem ajuda ganha a mesma gratidão.</summary>
public static partial class PlayerInteractions
{
    private const string FireKind = "fire", DouseVerb = "douse", PourVerb = "pour", BucketVerb = "bucket", RescueVerb = "rescue";

    /// <summary>De até quantas células, pelo lado de fora, a água alcança o fogo.</summary>
    private const int FireReachCells = 4;

    private static void FireOffers(WorldState world, Npc npc, CellCoord at, BuildingId? inside, List<InteractionOffer> offers)
    {
        if (world.Fire is not { Burning: true } ledger || world.FireRules is not { } rules || Fires.Holds(npc)) return;
        bool able = FireCrew.CanFight(world, rules, npc);
        if (inside is { } house)
        {
            if (!able || ledger.OfBuilding(house.Value) is null) return;
            for (int i = 0; i < offers.Count; i++)
                if (offers[i].Kind == "person" && world.FindNpc(new NpcId(offers[i].Id)) is { } who && FireRescue.NeedsHand(world, npc, who, house.Value))
                    offers[i] = offers[i] with { Verbs = [RescueVerb, .. offers[i].Verbs] }; // antes de tudo: a casa queima
            return;
        }

        if (!able || PlayerGround.FloorOf(npc) > 0) return;
        long water = WaterInHand(world, npc);
        ActiveFire? thirsty = null;
        foreach (var fire in ledger.Active) // em ordem de id
        {
            double gap = Fires.Gap(world, fire, at);
            if (gap <= rules.WaterCells && (thirsty is null || gap < Fires.Gap(world, thirsty, at))) thirsty = fire;
            if (gap > FireReachCells) continue;
            var box = Fires.BoxOf(world, fire);
            offers.Add(Offer(FireKind, fire.Id, "", water > 0 ? [PourVerb, DouseVerb] : [DouseVerb], new CellCoord(Math.Clamp(at.X, box.X0, box.X1), Math.Clamp(at.Y, box.Y0, box.Y1))));
        }

        if (thirsty is not null && Economy.Supply.WaterFetch.On(world) && BucketRoom(world, npc, rules) > 0 && WaterWithinReach(world, npc, at) is { } spring)
            offers.Add(Offer(FireKind, thirsty.Id, "", [BucketVerb], spring, reachCells: ReachCells));
    }

    private static Result<InteractionResult> FightFire(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer, string verb)
    {
        if (world.FireRules is not { } rules || world.Fire!.Active.Find(f => f.Id == offer.Id) is not { } fire) return Fail($"{PlayerCommands.Conflict} interact: o fogo já apagou");
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        switch (verb)
        {
            case BucketVerb:
                long units = BucketRoom(world, npc, rules);
                if (Cities.Wells.WellSources.At(world, new CellCoord(offer.X, offer.Y)) is { } well) // #194: sai do nível do poço, e quem cobra recebe, como no encher comum
                    units = Cities.Wells.WellSources.Draw(world, npc, npc.Household is { } h ? world.FindHousehold(h) : null, well, units);
                if (units <= 0) return Fail($"{PlayerCommands.Conflict} interact: o poço secou");
                world.Invention!.Carry(npc.Id.Value, water.Id, (int)units);
                world.RecordResourceProduced(water, units);
                return Done(offer, verb, units, 0);
            case PourVerb:
                long poured = Math.Min(WaterInHand(world, npc), BucketUnits(rules));
                world.Invention!.Carry(npc.Id.Value, water.Id, -(int)poured);
                world.RecordResourceConsumed(water, poured);
                FireCrew.Pour(world, rules, fire, npc, poured * rules.LitresPerStockUnit, ctx.CurrentMs);
                return Done(offer, verb, poured, 0);
            default:
                FireCrew.Join(world, ctx, rules, fire, npc);
                return Done(offer, verb, 0, 0);
        }
    }

    private static Result<InteractionResult> RescueFrom(WorldState world, TickContext ctx, Npc npc, InteractionOffer offer) =>
        world.FindNpc(new NpcId(offer.Id)) is { } who && FireRescue.ByHand(world, ctx, npc, who) ? Done(offer, RescueVerb, 1, 0) : Fail($"{PlayerCommands.Conflict} interact: não dá para tirar essa pessoa agora");

    private static long WaterInHand(WorldState world, Npc npc) => world.Invention?.CarriedQuantity(npc.Id.Value, world.EconomyRules.WaterResourceId) ?? 0;

    private static long BucketUnits(FireRules rules) => Math.Max(1, (long)(rules.BucketLitres / rules.LitresPerStockUnit));

    /// <summary>O que falta para o balde estar cheio, no que o corpo ainda carrega.</summary>
    private static long BucketRoom(WorldState world, Npc npc, FireRules rules)
    {
        long wanted = BucketUnits(rules) - WaterInHand(world, npc);
        return npc.Household is { } h && world.FindHousehold(h) is { } home ? Math.Min(wanted, Economy.Supply.WaterFetch.RoomForWater(world, npc, home)) : wanted;
    }
}
