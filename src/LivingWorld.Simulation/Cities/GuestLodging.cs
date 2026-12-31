using System.Runtime.CompilerServices;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

/// <summary>Hóspede de diária (lodging-and-rent): quem está longe demais de casa para voltar à noite aluga um quarto na
/// hospedagem mais próxima que tenha vaga e que ele possa pagar. A diária é paga ao locador (a oficina do prédio) quando a noite
/// de sono termina, e o preço acompanha local e demanda. Quem levanta depois de metade da noite paga, e a cama fica dele até o fim
/// dela (<see cref="Npc.PaidNight"/>). A ocupação por hóspedes sai de quem está dentro do prédio agora e das camas guardadas. Cenário sem <c>NightlyRate</c> não paga nada nem custa nada (caminho rápido).</summary>
public static class GuestLodging
{
    private sealed class PriceCache
    {
        public long AtMs = long.MinValue; // #771: o instante, não a hora: no passo fino o preço das 8:55 não é o que se viu às 8:05
        public readonly Dictionary<CityId, ValuationContext> Contexts = new();
    }

    private static ConditionalWeakTable<WorldState, PriceCache>? Caches;

    /// <summary>Flag derivada no bootstrap: nenhuma varredura nem cache é alocado na consulta sem diária.</summary>
    /// #186: ou alguma casa aberta tem cama (o prédio não precisa ser declarado hospedagem).
    public static bool Exists(WorldState world) => world.CityCatalog.HasNightlyLodging || Houses.OpenHouses.AnyBed(world);

    /// <summary>O quarto: quem recebe a diária é o locador (a oficina do prédio) ou, na casa aberta (#186), quem a mantém. <c>Paid</c>: a cama desta noite, que ele já pagou.</summary>
    public readonly record struct Room(Building Building, Workplace? Landlord, long Nightly, CellCoord Cell, bool Paid = false);

    /// <summary>A noite que ele pagou ainda vale: não acabou, ou menos da metade do sono em curso passou do fim dela (quem deita no
    /// último minuto dorme outra noite, e paga por ela).</summary>
    internal static bool NightHolds(WorldState world, Npc npc)
    {
        if (npc.PaidNight is not { } night) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        return now < night.UntilMs || SleptInto(npc) && 2 * (now - night.UntilMs) < now - npc.ActionStartedAtMs;
    }

    /// <summary>O sono em curso começou dentro da noite que ele pagou.</summary>
    internal static bool SleptInto(Npc npc) => npc.PaidNight is { } night && npc.CurrentAction == ActionType.Sleep && npc.ActionStartedAtMs < night.UntilMs;

    /// <summary>A cama está guardada para quem a pagou e levantou no meio da noite.</summary>
    internal static bool Kept(WorldState world, Npc other, Building building) =>
        other.PaidNight is { } night && night.Building == building.Id.Value && NightHolds(world, other);

    /// <summary>Quarto que o NPC usaria esta noite, ou <c>null</c> (perto de casa, sem hospedagem, sem vaga ou sem dinheiro).</summary>
    public static Room? FindRoom(WorldState world, Npc npc, CellCoord home)
    {
        long homeDistance = Distance(npc.CurrentLocation, home);
        if (npc.PaidNight is { } night && NightHolds(world, npc) && world.FindBuilding(new BuildingId(night.Building)) is { UnderWork: null, Position: { } bed } paid && !Fire.Fires.Uninhabitable(world, night.Building) // #1338: a cama que o fogo levou não espera ninguém
            && Distance(npc.CurrentLocation, bed) < homeDistance)
            return new Room(paid, null, 0, DwellingCapacity.InteriorCellOf(paid, bed), Paid: true);
        var recipes = world.CityCatalog.BuildingRecipes;

        Room? best = null;
        long bestDistance = long.MaxValue;
        if (world.CityCatalog.HasNightlyLodging) foreach (var building in world.Buildings)
            {
                if (building.Position is not { } position || !recipes.TryGetValue(building.BuildingTypeId, out var recipe)
                    || recipe.Lodging is not { NightlyRate: > 0 } terms) continue;

                long distance = Distance(npc.CurrentLocation, position);
                if (homeDistance <= terms.GuestMinDistance || distance >= homeDistance) continue;
                if (distance > bestDistance || (distance == bestDistance && best is { } current && current.Building.Id.Value < building.Id.Value)) continue;

                var landlord = world.Workplaces.FirstOrDefault(w => w.Building == building.Id);
                if (landlord is null || building.UnderWork is not null || Fire.Fires.Uninhabitable(world, building.Id.Value) || HasNoFreeUnit(world, building, npc)) continue;

                long nightly = NightlyPrice(world, building, recipe);
                if (npc.Wallet.Amount < nightly) continue;

                best = new Room(building, landlord, nightly, DwellingCapacity.InteriorCellOf(building, position));
                bestDistance = distance;
            }
        return Houses.OpenHouses.BedFor(world, npc, homeDistance, bestDistance) ?? best;
    }

    /// <summary>Cobra a diária do NPC e credita o locador; <c>false</c> se não paga (então dorme sem quarto).</summary>
    public static bool TryCharge(WorldState world, Npc npc, Room room)
    {
        if (room.Paid) return true;
        var keeper = room.Landlord is null && room.Building.Open is { } open ? world.FindNpc(new NpcId(open.Keeper)) : null;
        if (room.Landlord is null && keeper is not { IsAlive: true }) return false;
        if (!npc.TryDebitWallet(new Money(room.Nightly)).IsSuccess) return false;
        if (room.Landlord is { } landlord) landlord.CreditTreasury(new Money(room.Nightly));
        else
        {
            keeper!.CreditWallet(new Money(room.Nightly));
            world.TouchBuildings();
            room.Building.Open!.Earn(HouseAct.Bed, room.Nightly);
            room.Building.Open.Served++;
            room.Building.Open.ServedTotal++;
            if (npc.ControllerId is not null && Players.LifeOffers.Agreed(world, npc, Players.LifeOfferActs.Night, null, room.Building.Id.Value) is { } night)
                Players.LifeOffers.Spend(world, night); // #186: o jogador pediu uma noite, e ela está paga
        }
        return true;
    }

    private static bool HasNoFreeUnit(WorldState world, Building building, Npc asking)
    {
        int occupied = world.Households.Count(h => h.Dwelling == building.Id);
        foreach (var other in world.Npcs)
            if (other.Id != asking.Id && other.IsAlive && (other.Interior is { } interior && interior.Building == building.Id || Kept(world, other, building))
                && (other.Household is not { } id || world.FindHousehold(id)?.Dwelling != building.Id))
                occupied++;
        return occupied >= DwellingCapacity.Of(world, building);
    }

    private static long NightlyPrice(WorldState world, Building building, BuildingRecipe recipe)
    {
        var cache = LazyInitializer.EnsureInitialized(ref Caches).GetOrCreateValue(world);
        long atMs = world.CurrentDate.TotalMilliseconds;
        if (cache.AtMs != atMs)
        {
            cache.Contexts.Clear();
            cache.AtMs = atMs;
        }

        if (!cache.Contexts.TryGetValue(building.City, out var context))
        {
            var city = world.FindCity(building.City);
            if (city is null) return recipe.Lodging!.NightlyRate;
            cache.Contexts[building.City] = context = new ValuationContext(world, city);
        }
        return BuildingValuation.NightlyOf(context, building, recipe);
    }

    private static long Distance(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
