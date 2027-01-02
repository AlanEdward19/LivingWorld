using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Careers;

/// <summary>#263: o bloco opcional <c>CareerStart</c> do cenário: quem já começa empregado numa carreira do catálogo <c>Careers</c>:
/// <c>[{Member, Career, Level?, Employer}]</c> (<c>Member</c> é o nome da pessoa autorada, <c>Employer</c> o índice em <c>Workplaces[]</c>). Ausente, ninguém começa empregado
/// e quem quer emprego procura (jornal, computador). Pessoa de casa de carreira ganha as contas da casa na contratação.</summary>
public static class CareerSeeding
{
    /// <summary>Quem mora de aluguel e as moradias para alugar (#1366), antes dos empregos.</summary>
    public static Result<Unit> SeedHomes(WorldState world, JsonObject root)
    {
        var rented = SeedTenancies(world, root);
        return rented.IsSuccess ? Phones.RentalSeeding.Seed(world, root) : rented;
    }

    public static Result<Unit> Seed(WorldState world, JsonObject root)
    {
        var owned = SeedOwners(world, root);
        if (!owned.IsSuccess) return owned;
        if (root["CareerStart"] is not { } node) return Result<Unit>.Ok(Unit.Value);
        if (node is not JsonArray list) return Result<Unit>.Fail("CareerStart: precisa ser uma lista");
        if (CareerWork.CatalogOf(world) is not { } catalog) return Result<Unit>.Fail("CareerStart: o cenário não tem catálogo de carreiras (CatalogExtends: careers)");
        for (int i = 0; i < list.Count; i++)
        {
            var at = $"CareerStart[{i}]";
            if (list[i] is not JsonObject o || o["Member"]?.ToString() is not { Length: > 0 } member || o["Career"]?.ToString() is not { Length: > 0 } career)
                return Result<Unit>.Fail($"{at}: {{Member, Career, Employer}}");
            int level = o["Level"] is JsonValue lv && lv.TryGetValue(out int l) ? l : 0;
            if (o["Employer"] is not JsonValue ev || !ev.TryGetValue(out int employerIndex) || employerIndex < 0) return Result<Unit>.Fail($"{at}.Employer: índice (0 ou mais) em Workplaces[]");
            var npc = world.Npcs.FirstOrDefault(n => n.Name == member);
            var employer = world.Workplaces.Skip(employerIndex).FirstOrDefault();
            if (npc is null) return Result<Unit>.Fail($"{at}.Member: '{member}' não existe nas famílias autoradas");
            if (employer is null) return Result<Unit>.Fail($"{at}.Employer: Workplace {employerIndex} não existe em Workplaces[]");
            var hired = CareerWork.Hire(world, npc, career, level, employer, world.CurrentDate.TotalMilliseconds);
            if (!hired.IsSuccess) return Result<Unit>.Fail($"{at}: {hired.Error}");
        }

        if (catalog.Rules.OpeningStaffIsPost && world.Careers is { } ledger) // #1426: o quadro de cada local é a equipe com que ele abre
            ledger.Posts = [.. ledger.Jobs.Where(j => catalog.Find(j.Career) is { OnSite: true }).GroupBy(j => (j.Employer, j.Career)).OrderBy(g => g.Key.Employer).ThenBy(g => g.Key.Career, StringComparer.Ordinal)
                .Select(g => new StaffPost { Employer = g.Key.Employer, Career = g.Key.Career, People = g.Count() })];

        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#1504: o bloco opcional <c>Owners</c> = [{Member, Workplace, Purse}]: de quem é o lugar (o mesmo índice de <c>CareerStart[].Employer</c>) e, se dito, quanto essa pessoa tem na bolsa quando o mundo abre.</summary>
    private static Result<Unit> SeedOwners(WorldState world, JsonObject root)
    {
        if (root["Owners"] is not { } node) return Result<Unit>.Ok(Unit.Value);
        if (node is not JsonArray list) return Result<Unit>.Fail("Owners: precisa ser uma lista");
        for (int i = 0; i < list.Count; i++)
        {
            var at = $"Owners[{i}]";
            if (list[i] is not JsonObject o || o["Member"]?.ToString() is not { Length: > 0 } member || o["Workplace"] is not JsonValue v || !v.TryGetValue(out int index) || index < 0)
                return Result<Unit>.Fail($"{at}: {{Member, Workplace}}");
            if (world.Npcs.FirstOrDefault(n => n.Name == member) is not { } npc) return Result<Unit>.Fail($"{at}.Member: '{member}' não existe nas famílias autoradas");
            if (npc.AgeYears(world.CurrentDate) < 18) return Result<Unit>.Fail($"{at}.Member: '{member}' é menor de idade");
            if (world.Workplaces.Skip(index).FirstOrDefault() is not { } shop) return Result<Unit>.Fail($"{at}.Workplace: {index} não existe em Workplaces[]");
            if (shop.Owner is not null) return Result<Unit>.Fail($"{at}.Workplace: {index} já tem dono");
            long purse = 0;
            if (o["Purse"] is { } coins && (coins is not JsonValue c || !c.TryGetValue(out purse) || purse < 0)) return Result<Unit>.Fail($"{at}.Purse: moedas, 0 ou mais");
            shop.AssignOwner(npc.Id);
            if (purse > 0) npc.CreditWallet(new Money(purse));
        }

        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#263: o bloco opcional <c>Tenancies</c> = [{Tenant, Landlord}]: a casa de <c>Tenant</c> mora de aluguel no imóvel de <c>Landlord</c> (nomes de pessoas autoradas). Vem antes do
    /// <c>CareerStart</c>: a contratação já abre as contas com o aluguel.</summary>
    private static Result<Unit> SeedTenancies(WorldState world, JsonObject root)
    {
        if (root["Tenancies"] is not { } node) return Result<Unit>.Ok(Unit.Value);
        if (node is not JsonArray list) return Result<Unit>.Fail("Tenancies: precisa ser uma lista");
        for (int i = 0; i < list.Count; i++)
        {
            var at = $"Tenancies[{i}]";
            if (list[i] is not JsonObject o || o["Tenant"]?.ToString() is not { Length: > 0 } tenantName || o["Landlord"]?.ToString() is not { Length: > 0 } landlordName)
                return Result<Unit>.Fail($"{at}: {{Tenant, Landlord}}");
            if (world.Npcs.FirstOrDefault(n => n.Name == tenantName) is not { Household: { } household }) return Result<Unit>.Fail($"{at}.Tenant: '{tenantName}' não existe nas famílias autoradas");
            if (world.Npcs.FirstOrDefault(n => n.Name == landlordName) is not { } landlord) return Result<Unit>.Fail($"{at}.Landlord: '{landlordName}' não existe nas famílias autoradas");
            var rent = CareerWork.Rent(world, household.Value, landlord, world.CurrentDate.TotalMilliseconds);
            if (!rent.IsSuccess) return Result<Unit>.Fail($"{at}: {rent.Error}");
        }

        return Result<Unit>.Ok(Unit.Value);
    }
}
