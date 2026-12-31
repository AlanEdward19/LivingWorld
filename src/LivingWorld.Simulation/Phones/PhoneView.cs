using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Phones;

/// <summary>#1366: o celular como a tela o mostra (<c>GET /players/{id}/phone</c>). Tudo vem do motor: o cliente só desenha e devolve o verbo.</summary>
public sealed record PhoneView(long Id, string Name, string Owner, IReadOnlyList<PhoneContactView> Contacts, PhoneBankView Bank, PhoneWorkView Work, PhoneHousingView Housing);

public sealed record PhoneContactView(long Id, string Name, string Relation, int Affection, IReadOnlyList<PhoneNoteView> Notes, IReadOnlyList<PhoneChoiceView> Messages);

/// <summary>Uma mensagem pronta que dá para mandar a este contato; <c>Why</c> diz por que não dá agora.</summary>
public sealed record PhoneChoiceView(string Verb, string Label, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Why);

public sealed record PhoneNoteView(long Id, bool Mine, string Text, string When, long Amount, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reply, bool CanAnswer);

public sealed record PhoneBankView(long Wallet, long House, long MaxTransfer, IReadOnlyList<BillView> Bills, IReadOnlyList<PhoneMoveView> Moves);

public sealed record PhoneMoveView(string Text, long Amount, string When);

public sealed record PhoneWorkView(bool Searched, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JobView? Job, IReadOnlyList<ListingView> Listings, IReadOnlyList<PhoneCareerView> Careers);

/// <summary>Uma carreira do mundo e os cargos dela, do primeiro ao último: quem começa sabe aonde pode chegar. <c>Here</c>: a cidade tem quem contrate.</summary>
public sealed record PhoneCareerView(string Id, string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Skill, IReadOnlyList<PhoneLevelView> Levels, bool Here);

public sealed record PhoneLevelView(string Title, long WagePerHour, int StartHour, int Hours, double MinSkill);

public sealed record PhoneHousingView(string Now, bool CanLeave, int EveryDays, IReadOnlyList<PhoneHomeView> Offers);

public sealed record PhoneHomeView(string Verb, long Building, string Name, long Rent, string Landlord, int Free, int Floors, int Cells, int X, int Y);

public static class PhoneViews
{
    private const int Shown = 40;

    /// <summary>O celular de <paramref name="npc"/>; nulo no mundo sem celular ou para quem ainda não tem idade.</summary>
    public static PhoneView? Of(WorldState world, Npc npc)
    {
        if (PhoneWork.CatalogOf(world) is not { } catalog || !PhoneWork.Has(world, catalog, npc)) return null;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        var ledger = world.Careers;
        var career = CareerViews.Of(world, npc);
        var home = npc.Household is { } hid ? world.FindHousehold(hid) : null;

        var contacts = PhoneWork.Contacts(world, catalog, npc).Take(Shown).Select(other =>
        {
            var relation = SocialInteractions.RelationOf(world, npc, other);
            var notes = (ledger?.Phone ?? []).Where(n => n.From == npc.Id.Value && n.To == other.Id.Value || n.To == npc.Id.Value && n.From == other.Id.Value).TakeLast(Shown)
                .Select(n => new PhoneNoteView(n.Id, n.From == npc.Id.Value, n.Text, CareerWork.When(world, n.SentMs), n.Amount, n.Reply, n.Reply is null && n.To == npc.Id.Value && catalog.Find(n.Kind) is not null)).ToList();
            var choices = catalog.Messages.Select(m => new PhoneChoiceView($"message:{other.Id.Value}:{m.Id}", m.Label, PhoneWork.CannotSend(world, m, npc, other, nowMs))).ToList();
            return new PhoneContactView(other.Id.Value, other.Name, relation?.StateLabel ?? "", relation?.Affection ?? 0, notes, choices);
        }).ToList();

        long house = home?.Members.Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive).Sum(n => n.Wallet.Amount) ?? npc.Wallet.Amount;
        var moves = (ledger?.Notices ?? []).Where(n => n.Npc == npc.Id.Value && n.Kind is "pay" or "paid" or "pension" or "bill-paid" or RentalWork.PaidKind).Select(n => (n.Ms, n.Text, Amount: n.Kind is "bill-paid" or RentalWork.PaidKind ? -n.Amount : n.Amount))
            .Concat((ledger?.Phone ?? []).Where(n => n.Amount > 0 && (n.From == npc.Id.Value || n.To == npc.Id.Value))
                .Select(n => (Ms: n.SentMs, Text: n.From == npc.Id.Value ? $"Para {Name(world, n.To)}" : $"De {Name(world, n.From)}", Amount: n.From == npc.Id.Value ? -n.Amount : n.Amount)))
            .OrderByDescending(m => m.Ms).Take(Shown).Select(m => new PhoneMoveView(m.Text, m.Amount, CareerWork.When(world, m.Ms))).ToList();

        var careers = CareerWork.CatalogOf(world);
        var employers = world.Workplaces.Where(w => !w.Closed && w.City == npc.City).Select(w => w.LocationType.Id).ToHashSet();
        var ladder = (careers?.Careers ?? []).Select(c => new PhoneCareerView(c.Id, c.Name, c.SkillName,
            c.Levels.Select(l => new PhoneLevelView(l.TitleFor(npc.Sex), l.WagePerHour, l.StartHour, l.Hours, l.MinSkill)).ToList(), employers.Contains(c.EmployerType))).ToList();
        bool searched = careers is not null && CareerWork.SearchIsValid(world, careers, npc, nowMs);

        var tenancy = home is null ? null : ledger?.TenancyOf(home.Id.Value);
        string now = home?.Dwelling is not { } dwelling ? "Vocês estão sem teto." : tenancy is null ? "Vocês não pagam aluguel onde moram."
            : $"{ledger!.Rentals?.Find(r => r.Building == dwelling.Value)?.Name ?? "Casa alugada"}: {(tenancy.Rent > 0 ? tenancy.Rent : careers!.Bills.FirstOrDefault(b => b.TenantsOnly)?.Fixed ?? 0)} moedas a cada {RentalWork.EveryDays(world)} dias.";
        var offers = RentalWork.Offers(world, home?.City ?? npc.City).Where(o => home?.Dwelling != o.Building.Id).Select(o =>
        {
            var layout = LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(o.Building);
            return new PhoneHomeView($"rent:{o.Rental.Building}", o.Rental.Building, o.Rental.Name, o.Rental.Rent, world.FindNpc(new NpcId(o.Rental.Landlord)) is { IsAlive: true } owner ? owner.Name : "Prefeitura",
                o.Free, layout.Layout.Floors, layout.Layout.FloorLayouts.Sum(f => f.Cells.Count), o.Building.Position!.Value.X, o.Building.Position.Value.Y);
        }).ToList();
        return new PhoneView(npc.Id.Value, catalog.Name, npc.Name, contacts, new PhoneBankView(npc.Wallet.Amount, house, catalog.MaxTransfer, career?.Bills ?? [], moves),
            new PhoneWorkView(searched, career?.Job, career?.Listings ?? [], ladder), new PhoneHousingView(now, tenancy is not null && home!.Dwelling is not null, RentalWork.EveryDays(world), offers));
    }

    private static string Name(WorldState world, long id) => world.FindNpc(new NpcId(id))?.GivenName ?? "alguém";
}
