using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Phones;

/// <summary>#1366: o contrato de aluguel diante do resto do mundo: o fogo o suspende e devolve, o casamento o passa ao casal, e quem mora de aluguel não vende nem derruba o que é do locador.</summary>
internal static class LeaseRules
{
    /// <summary>O contrato desta casa por anúncio (tem aluguel combinado e prédio); nulo sem um.</summary>
    internal static Tenancy? Of(WorldState world, long household) => world.Careers?.TenancyOf(household) is { Rent: > 0, Building: not null } deal ? deal : null;

    /// <summary>A família voltou ao imóvel que o fogo tirou dela: o contrato volta inteiro, com quem ficou com o imóvel no lugar do locador.</summary>
    internal static void Restore(CareerLedger ledger, Tenancy deal, long landlord)
    {
        ledger.SetTenancy(deal.Household, landlord);
        var back = ledger.TenancyOf(deal.Household)!;
        (back.Rent, back.Building) = (deal.Rent, deal.Building);
    }

    /// <summary>O casal ficou no imóvel que um dos dois alugava sozinho: o contrato e a conta de aluguel, com o que estiver em aberto, passam à casa nova.</summary>
    internal static void PassTo(WorldState world, Household couple, params HouseholdId?[] before)
    {
        if (world.Careers is not { } ledger || couple.Dwelling is not { } dwelling) return;
        foreach (var id in before)
        {
            if (id is not { } old || old == couple.Id || Of(world, old.Value) is not { } deal || deal.Building != dwelling.Value || world.FindHousehold(old) is { IsEmpty: false }) continue;
            var bills = ledger.Bills.Where(b => b.Household == old.Value && RentalWork.IsRent(world, b.Bill)).ToList();
            ledger.Bills.RemoveAll(bills.Contains);
            ledger.Tenancies!.Remove(deal);
            deal.Household = couple.Id.Value;
            Restore(ledger, deal, deal.Landlord);
            foreach (var bill in bills)
            {
                bill.Household = couple.Id.Value;
                ledger.AddBill(bill);
            }

            world.CareersChanged();
            return;
        }
    }

    /// <summary>Por que quem mora de aluguel não faz isto na casa (nulo = pode): a mobília que veio com o imóvel fica, e parede, anexo e andar são do dono. Comprar, arrumar, pintar e vender o que se
    /// comprou seguem livres. A peça do imóvel só sai, sem render nada, se quebrou ou se a que toma o lugar dela já está em casa.</summary>
    internal static string? Forbids(WorldState world, Npc npc, Building building, ObjectCatalog catalog, IReadOnlyList<string> verb)
    {
        if (!BelongsToAnother(world, npc, building.Id.Value)) return null;
        bool fixture = verb.Count == 2 && int.TryParse(verb[1], out int piece) && IsFixture(building, catalog, piece);
        return verb[0] switch
        {
            "discard" when fixture && (HasReplacement(building, catalog, int.Parse(verb[1], System.Globalization.CultureInfo.InvariantCulture)) || IsBroken(world, npc, building, catalog, int.Parse(verb[1], System.Globalization.CultureInfo.InvariantCulture))) => null,
            "sell" or "discard" or "stash" when fixture => "essa peça é do imóvel alugado: ela fica",
            "wall" or "open" or "door" or "shut" or "extend" or "window" or "unwindow" or "line" or "room" or "roof" or "storey" => "o imóvel é alugado: obra só com o dono",
            _ => null,
        };
    }

    internal static bool IsFixture(Building building, ObjectCatalog catalog, int piece) => piece < HomeFurniture.BaseCount(building, catalog);

    /// <summary>A peça nova que toma o lugar desta já foi entregue em casa: a que o plano da casa comprou, ou uma da mesma categoria da loja.</summary>
    private static bool HasReplacement(Building building, ObjectCatalog catalog, int piece) =>
        HomeFurniture.Of(building, catalog) is var pieces && piece >= 0 && piece < pieces.Count && building.Edit is { } edit
        && edit.Parcels.Exists(p => p.Where == "depot" && (p.Buyer is not null || p.Id == pieces[piece].Id
            || catalog.Home?.Item(p.Id)?.Category is { } kind && kind == catalog.Home.Item(pieces[piece].Id)?.Category));

    private static bool IsBroken(WorldState world, Npc npc, Building building, ObjectCatalog catalog, int piece) =>
        npc.Household is { } home && HomeFurniture.Of(building, catalog) is var pieces && piece >= 0 && piece < pieces.Count && FoodSpoilage.RepairCostOf(world, home.Value, pieces[piece].Id) is not null;

    /// <summary>A casa em que esta pessoa mora é de um locador: a família paga aluguel, ou mora de favor num imóvel anunciado que não é dela.</summary>
    internal static bool BelongsToAnother(WorldState world, Npc npc, long building)
    {
        if (world.Careers is not { } ledger || npc.Household is not { } hid) return false;
        if (ledger.TenancyOf(hid.Value) is { } deal) return deal.Building is null || deal.Building == building;
        return ledger.Rentals?.Find(r => r.Building == building) is { } let && world.FindHousehold(hid)?.Members.Any(m => m.Value == let.Landlord) != true;
    }

    /// <summary>Convite para ir à casa de alguém entre adulto e menor só vale na família: quem mora junto, ou pai, mãe e filho.</summary>
    internal static bool MayInvite(WorldState world, Npc from, Npc to)
    {
        bool Minor(Npc npc) => npc.AgeYears(world.CurrentDate) < ChemistryRules.LegalAdultYears;
        bool Parent(Npc a, Npc b) => b.MotherId == a.Id || b.FatherId == a.Id;
        return Minor(from) == Minor(to) || from.Household is not null && from.Household == to.Household || Parent(from, to) || Parent(to, from);
    }
}
