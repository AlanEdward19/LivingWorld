using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: o que o fogo leva e o que vem depois: despensa, estoque, celeiro, safra e mata na proporção do que queimou; a casa perdida
/// vira obra no mesmo lote (o mutirão de sempre a ergue de novo) e a família espera fora dela (<see cref="FireHomes"/>); o estrago menor se conserta
/// com as horas de quem mora ou trabalha ali; quem acudiu ganha a gratidão da casa.</summary>
internal static class FireLosses
{
    private const int Lump = 100;

    internal static void Consume(WorldState world, TickContext ctx, ActiveFire fire, Building? building, CropBatch? crop, int before)
    {
        // o que se perde sai de décimo em décimo do que queimou: a baixa e o fato saem juntos, sem um fato por passo
        before -= before % Lump;
        long part = (fire.BurntPm >= 1000 ? 1000 : fire.BurntPm - fire.BurntPm % Lump) - before, of = 1000 - before;
        if (part <= 0) return;
        long Share(long units) => units * part / of; // o que sobra some inteiro quando tudo queima
        if (crop is not null)
        {
            crop.LoseStanding(Share(crop.Standing)); // grão em pé ainda não é estoque (só o ceifado conta): some sem entrar como perda
            return;
        }

        if (building is null)
        {
            var trees = Fires.TreesOf(world, new CellCoord(fire.X, fire.Y), ctx.CurrentMs);
            for (int i = (int)Share(trees.Count) - 1; i >= 0; i--)
                PlayerNature.Take(world, trees[i], ctx.CurrentMs, long.MaxValue);
            return;
        }

        HomeUndo.Forget(world, building);
        LoseStock(world, ctx, building, Share, FireSystem.SystemName, fire.EventId);
        FireBelongings.Burn(world, fire, building, FamiliesOf(world, building), part, of);
    }

    /// <summary>Quem mora no prédio: a dona da casa antes de quem mora de favor.</summary>
    internal static List<Household> HomesOf(WorldState world, Building building) => world.Households.Where(h => h.Dwelling == building.Id && !h.IsEmpty)
        .OrderBy(h => world.Ground?.Lodgers.Contains(h.Id.Value) == true).ThenBy(h => h.Id.Value).ToList();

    /// <summary>#754: de quem são as coisas do prédio: quem mora nele ou, interditado, quem saiu e espera voltar.</summary>
    internal static List<Household> FamiliesOf(WorldState world, Building building) =>
        HomesOf(world, building) is { Count: > 0 } living ? living : UnsafeBuildings.Closed(world, building.Id.Value) ? FireHomes.AllAwaiting(world, building) : [];

    /// <summary>O que se guarda no prédio (despensa, estoque da oficina, celeiro e semente) perde a parte que <paramref name="share"/> diz, com o fato de cada perda.</summary>
    internal static void LoseStock(WorldState world, TickContext ctx, Building building, Func<long, long> share, string source, long cause)
    {
        void Lost(long owner, int resource, long units)
        {
            if (units > 0) ctx.LogEvent(WorldEventKind.ResourceLost, $"{owner}|{resource}|{units}", source, cause);
        }

        foreach (var household in world.Households)
            if (household.Dwelling == building.Id && household.Stock.Count > 0)
                foreach (var (resource, units) in household.Stock.OrderBy(s => s.Key.Id).ToArray())
                    if (share(units) is var lost and > 0 && household.Withdraw(resource, lost).IsSuccess) Lost(household.Id.Value, resource.Id, lost);
        foreach (var workplace in world.Workplaces)
        {
            if (workplace.Building != building.Id) continue;
            foreach (var (resource, units) in workplace.Stock.OrderBy(s => s.Key.Id).ToArray())
                if (share(units) is var lost and > 0 && workplace.Withdraw(resource, lost).IsSuccess) Lost(workplace.Id.Value, resource.Id, lost);
            if (world.FindCropAt(workplace.Location) is { } field) // o celeiro e a semente guardada são da fazenda
                Lost(workplace.Id.Value, field.CropResourceId, field.TakeBarn(share(field.Barn)) + field.TakeSeed(share(field.SeedReserve)));
        }
    }

    /// <summary>O foco acabou: as contas dele.</summary>
    internal static void Settle(WorldState world, TickContext ctx, ActiveFire fire, long outEvent, long now)
    {
        if (fire.Kind != FireTarget.Building || world.FindBuilding(new BuildingId(fire.Target)) is not { } building) return;

        var homes = HomesOf(world, building);
        var families = FamiliesOf(world, building);
        foreach (var home in building.UnderWork is null ? families : FireHomes.AllAwaiting(world, building)) Thank(world, ctx, fire, home, now);
        if (building.UnderWork is not null) return; // #754: desabou enquanto ardia: as contas já se fizeram, e a obra que a ergue de novo segue
        world.Fire!.SetDamage(building.Id.Value, fire.BurntPm);
        bool ruined = fire.BurntPm >= world.FireRules!.RuinPm;
        if (!ruined)
        {
            foreach (var home in families) Tell(world, ctx, home, "house-fire", fire.BurntPm <= 20 ? "O fogo em casa foi apagado antes de se espalhar." : "O fogo estragou parte da casa: vai levar tempo para consertar." + FireBelongings.Told(fire));
            return;
        }

        world.Fire.Ruined++;
        long work = Raze(world, ctx, building, homes, fire.BurntPm, outEvent, "fogo");
        if (world.FindBuilding(building.Id) is not { UnderWork: null }) world.Fire.SetDamage(building.Id.Value, 0);
        foreach (var home in families)
        {
            Tell(world, ctx, home, "house-burned", "A casa queimou. " + (work >= 0 ? "Ela vai ser erguida de novo no mesmo lote." : "Vai levar muito tempo para consertar.") + FireBelongings.Told(fire));
            if (!world.NeedsRules.Psyche.Enabled) continue;
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } npc && npc.AgeYears(world.CurrentDate) >= 3)
                    PsycheMechanic.Experience(world, npc, LivingWorld.Domain.Cognition.LifeEventKind.HouseFire, 0, ctx.CurrentTick, 1.0, world.FireRules.HomeLost, place: building.Position);
        }

        ctx.LogEvent(WorldEventKind.BuildingBurned, $"{building.Id.Value}|{fire.X}|{fire.Y}|{fire.Id}|{(families.Count > 0 ? families[0].Id.Value : -1)}|{work}|{fire.Cause}",
            FireSystem.SystemName, outEvent);
    }

    /// <summary>Ninguém fica no prédio: a família sai (e o que ela tinha a receber ou pagar ali espera), a casa aberta fecha, a cela muda de lugar, quem está dentro vai para a porta.</summary>
    internal static void Empty(WorldState world, TickContext ctx, Building building, List<Household> homes, string why)
    {
        HomeUndo.Forget(world, building);
        OpenHouseSystem.Burned(world, ctx, building, why);
        foreach (var home in homes) FireHomes.Unhouse(world, ctx, home, building); // ninguém mora na ruína, seja casa, oficina ou hospedaria
        MoveCells(world, building);
        Clear(world, ctx, building);
    }

    /// <summary>O prédio se perdeu, no fogo ou no chão (#754): a casa vira obra no mesmo lote, ou some se ninguém a espera; o que não é casa (oficina, igreja, hospedaria) fica em
    /// ruína até o conserto, como no mundo sem o chão de verdade. Devolve a obra (-1 = nenhuma).</summary>
    internal static long Raze(WorldState world, TickContext ctx, Building building, List<Household> homes, int burntPm, long cause, string why)
    {
        bool house = BuildWorks.IsHouseType(world, building.BuildingTypeId) && !world.Workplaces.Any(w => w.Building == building.Id);
        Empty(world, ctx, building, homes, why);
        LoseCraft(world, ctx, building, why);
        if (!house || world.Ground is null || world.FindActiveCity(building.City) is not { } city) return -1;
        // #754: a família da casa interditada já tinha saído, e é ela quem a espera
        if ((homes.Count > 0 ? homes[0] : UnsafeBuildings.Closed(world, building.Id.Value) ? FireHomes.AwaitingOf(world, building) : null) is { } owner)
            return BuildWorks.Rebuild(world, ctx, city, building, FireHomes.Payer(world, owner, building), burntPm, cause, why).Id;
        world.RemoveBuilding(building);
        return -1;
    }

    /// <summary>#739: a oficina ou o prédio público que vem abaixo de uma vez, sem fogo: fica em ruína no lugar, como a que queimou inteira. O emprego e o caixa são da oficina e
    /// continuam; ela não rende nada até quem trabalha ali a consertar (<see cref="Repair"/>). Quem morava nela vai para onde o acolham.</summary>
    internal static void Collapse(WorldState world, TickContext ctx, Building building, string source, long cause)
    {
        world.Fire!.SetDamage(building.Id.Value, 1000);
        world.TouchFire();
        Empty(world, ctx, building, world.Households.Where(h => h.Dwelling == building.Id && !h.IsEmpty).OrderBy(h => h.Id.Value).ToList(), "desabou");
        LoseCraft(world, ctx, building, "desabou");
        ctx.LogEvent(WorldEventKind.BuildingWrecked, building.Position is { } at ? $"blast|{building.Id.Value}|{at.X}|{at.Y}" : $"blast|{building.Id.Value}", source, cause);
    }

    /// <summary>#1338: quem ficou lá dentro até o fogo acabar (a visita, quem um jogador conduz e não saiu, quem entrou na casa vazia) está agora à porta do que sobrou:
    /// o prédio vira canteiro ou some, e ninguém fica no interior de um lugar que já não existe. As luzes dele se apagam.</summary>
    private static void Clear(WorldState world, TickContext ctx, Building ruin)
    {
        var door = PlayerGround.DoorOf(ruin) is { } d ? d.Doorstep : ruin.Position;
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => PlayerGround.InsideBuilding(world, n) == ruin.Id.Value).OrderBy(n => n.Id.Value).ToList())
        {
            npc.ExitBuilding();
            npc.SetFine(null);
            if (door is { } at) FireCrew.Shift(world, npc, at, ctx.CurrentTick);
            if (LivingWorld.Simulation.Objects.ObjectUsage.Active(npc)) LivingWorld.Simulation.Objects.ObjectUsage.Stop(world, ctx, npc); // a cama e a mesa ficaram lá dentro
            if (npc.ControllerId is not null || npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep) continue;
            npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, ctx.CurrentMs); // acordou com o prédio
            PlayerCommands.WakeNow(world, npc);
        }

        for (int piece = 0; world.Lights is { } lights && piece < lights.On.Count;)
            if (lights.On[piece].Building == ruin.Id.Value) world.SetLight(ruin.Id.Value, lights.On[piece].Piece, false); else piece++;
    }

    /// <summary>#1338: a reforma em curso lá dentro acaba, e a parede, o telhado e o fogão de técnica (#218) vão com a casa: o que se erguer no lugar é feito de novo.
    /// A cama que uma visita de fora (#204) pagou ali também acabou.</summary>
    private static void LoseCraft(WorldState world, TickContext ctx, Building ruin, string why)
    {
        if (world.Ground is { } ground)
        {
            foreach (var refit in ground.Builds.Where(w => w.Kind == BuildKind.Refit && w.Building == ruin.Id.Value).ToList()) BuildWorks.Abandon(world, ctx, refit, why);
            if (ground.Visits is { } visits)
                foreach (var visit in visits.Now.Where(v => v.BedUntil > ctx.CurrentTick && BuildingGroundIndex.Covering(world, new CellCoord(v.BedX, v.BedY))?.Id == ruin.Id).ToList())
                    visits.Put(visit with { BedUntil = ctx.CurrentTick });
        }

        if (ruin.Fabric is null) return;
        ruin.Fabric = null;
        world.TouchBuildings();
    }

    /// <summary>#1338: ninguém é preso de volta na ruína: o cativeiro vai com quem sequestrou, o esconderijo com a casa de quem se esconde, e a cela passa a ser à porta do que sobrou.</summary>
    private static void MoveCells(WorldState world, Building ruin)
    {
        if (world.Crime is not { AnyHeld: true } crime || PlayerGround.DoorOf(ruin) is not { } door) return;
        bool Here(int x, int y) => BuildingGroundIndex.Covering(world, new CellCoord(x, y))?.Id == ruin.Id;
        CellCoord With(long npc) => world.FindNpc(new NpcId(npc)) is { Household: { } h } && world.FindHousehold(h) is { } home && !Here(home.Location.X, home.Location.Y) ? home.Location : door.Doorstep;
        foreach (var captive in crime.Captives ?? [])
            if (Here(captive.HoldX, captive.HoldY)) (captive.HoldX, captive.HoldY) = With(captive.Offender) is var to ? (to.X, to.Y) : default;
        foreach (var held in crime.Court?.Custody ?? [])
            if (Here(held.X, held.Y)) (held.X, held.Y) = (held.Kind == LivingWorld.Simulation.Crime.CustodyKind.Hidden ? With(held.Npc) : door.Doorstep) is var to ? (to.X, to.Y) : default;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Crime));
    }

    private static void Thank(WorldState world, TickContext ctx, ActiveFire fire, Household home, long now)
    {
        if (world.FindNpc(home.Head) is not { IsAlive: true } head) return;
        foreach (long id in fire.Crew.Where(h => h.ArrivesMs <= now).Select(h => h.Npc).Union(fire.Helped ?? [])) // #746: e o jogador que ajudou e já largou o balde
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } helper || helper.Household == home.Id) continue;
            var bond = world.GetOrCreateRelationship(new RelationshipKey(head.Id, helper.Id), ctx.CurrentTick);
            bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            bond.MarkContact(ctx.CurrentTick);
        }
    }

    internal static void Tell(WorldState world, TickContext ctx, Household home, string kind, string text)
    {
        if (CareerWork.CatalogOf(world) is null) return;
        world.CareersLedger().Notify(ctx.CurrentMs, home.Head.Value, home.Id.Value, kind, text, 0, null, 60);
        world.CareersChanged();
    }

    /// <summary>Uma vez por dia, só com estrago: quem mora, morava ou trabalha no prédio põe suas horas no conserto. Sem ninguém dali que
    /// possa (só crianças, idosos ou prédio vazio), um vizinho da cidade ajuda. Consertado, quem o fogo tirou volta.</summary>
    internal static void Repair(WorldState world, TickContext ctx, FireRules rules)
    {
        var hands = new Dictionary<long, HashSet<long>>();
        foreach (var damage in world.Fire!.Damage) hands[damage.Building] = [];
        foreach (var household in world.Households)
            if (household.Dwelling is { } d && hands.TryGetValue(d.Value, out var set)) set.UnionWith(household.Members.Select(m => m.Value));
        foreach (var gone in world.Fire.Displaced)
            if (hands.TryGetValue(gone.Building, out var set) && world.FindHousehold(new HouseholdId(gone.Household)) is { } family) set.UnionWith(family.Members.Select(m => m.Value));
        foreach (var workplace in world.Workplaces)
            if (workplace.Building is { } b && hands.TryGetValue(b.Value, out var set)) set.UnionWith(workplace.Employees.Select(e => e.Value));

        foreach (var damage in world.Fire.Damage.ToArray())
        {
            if (world.Fire.OfBuilding(damage.Building) is not null) continue;
            if (world.FindBuilding(new BuildingId(damage.Building)) is not { UnderWork: null } building) { world.Fire.SetDamage(damage.Building, 0); continue; }
            int able = hands[damage.Building].Count(h => world.FindNpc(new NpcId(h)) is { IsAlive: true } npc && FireCrew.CanFight(world, rules, npc));
            if (able == 0 && !world.AliveNpcIndex.Alive.Any(n => n.City == building.City && FireCrew.CanFight(world, rules, n))) continue;
            int left = damage.Pm - Math.Max(1, (int)(Math.Max(1, able) * rules.RepairHoursPerDay * 1000 / rules.RepairHours));
            world.Fire.SetDamage(damage.Building, left);
            if (left <= 0) FireHomes.Rehouse(world, ctx, building);
        }

        world.TouchFire();
    }
}
