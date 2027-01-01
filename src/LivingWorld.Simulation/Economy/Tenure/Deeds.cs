using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>O registro das posses (#171): toda casa e toda parcela têm um dono, uma pessoa ou a comuna, e toda troca é um evento.</summary>
internal static class Deeds
{
    /// <summary>A casa é de família (não é hospedagem nem oficina).</summary>
    public static bool IsHome(WorldState world, Building b) => CityOccupancy.IsDwelling(world, b.BuildingTypeId)
        && !(world.CityCatalog.BuildingRecipes.TryGetValue(b.BuildingTypeId, out var r) && r.Lodging is not null);

    /// <summary>Casa que entrou no mundo ganha dono (quem a encomendou ou mora nela; senão a comuna); a que saiu sai do livro.</summary>
    public static void Register(WorldState world, TickContext ctx)
    {
        var book = world.TitleBook;
        Dictionary<BuildingId, Household>? homes = null;
        bool founding = book.Homes.Count == 0;
        foreach (var b in world.Buildings)
        {
            if (book.HomeOf(b.Id.Value) is { } known) { known.City = b.City.Value; continue; }
            if (!IsHome(world, b)) continue;
            homes ??= FirstHouseholds(world);
            long owner = HomeTitle.Commune;
            if (b.UnderWork is { } workId)
            {
                foreach (var w in world.Ground?.Builds ?? []) if (w.Id == workId && Alive(world, w.Owner)) owner = w.Owner;
            }
            else if (homes.TryGetValue(b.Id, out var home) && Alive(world, home.Head.Value)) owner = HolderOf(world, home).Value;
            book.Add(new HomeTitle { Building = b.Id.Value, City = b.City.Value, Owner = owner });
            if (!founding) Log(world, ctx, "casa", b.Id.Value, HomeTitle.Commune, owner, "obra", 0, b.City.Value);
        }
        book.Homes.RemoveAll(t => world.FindBuilding(new BuildingId(t.Building)) is null);
    }

    /// <summary>Quem fica com a casa em nome da família: o chefe. #173: se o chefe é uma criança que mora com adultos (na vila que começa, a casa era
    /// dela aos quatro anos), o adulto da família de menor id.</summary>
    internal static NpcId HolderOf(WorldState world, Household home)
    {
        if (world.FamilyRules.Kin is null || world.FindNpc(home.Head) is not { } head || Grown(world, head)) return home.Head;
        NpcId? first = null;
        for (int i = 0; i < home.Members.Count; i++)
            if ((first is not { } best || home.Members[i].Value < best.Value) && world.FindNpc(home.Members[i]) is { IsAlive: true, Service: null } npc && Grown(world, npc)) first = npc.Id;
        return first ?? home.Head;
    }

    internal static bool Grown(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != Domain.Population.Body.LifeStage.Child;

    /// <summary>A família mais antiga de cada prédio (#1434: quem está ali de favor, só se não há outra), no dicionário de rascunho do livro (vale até a próxima chamada).</summary>
    public static Dictionary<BuildingId, Household> FirstHouseholds(WorldState world)
    {
        var first = world.TitleBook.Scratch;
        first.Clear();
        foreach (var h in world.Households)
            if (!h.IsEmpty && h.Dwelling is { } d && (!first.TryGetValue(d, out var other) || Before(world, h, other))) first[d] = h;
        return first;
    }

    /// <summary>#1434: das duas famílias do mesmo prédio, esta é a da casa: a que não está de favor e, entre iguais, a mais antiga.</summary>
    internal static bool Before(WorldState world, Household one, Household other)
    {
        return (Lodges(one), one.Id.Value).CompareTo((Lodges(other), other.Id.Value)) < 0;

        bool Lodges(Household h) => world.Ground?.Lodgers.Contains(h.Id.Value) == true;
    }

    public static bool Alive(WorldState world, long npc) => npc >= 0 && world.FindNpc(new NpcId(npc)) is { IsAlive: true };

    /// <summary>O dono ainda responde pelo que é dele: vivo, ou fora do mundo com volta (#63).</summary>
    private static bool Holds(WorldState world, long npc) =>
        npc == HomeTitle.Commune || world.FindNpc(new NpcId(npc)) is { } n && (n.IsAlive || n.IsAway);

    public static void Transfer(WorldState world, TickContext ctx, HomeTitle title, long to, string how, long price)
    {
        long from = title.Owner;
        title.Owner = to;
        title.Occupant = -2; // o trato de quem mora é revisto com o dono novo
        Log(world, ctx, "casa", title.Building, from, to, how, price, title.City);
    }

    public static void Transfer(WorldState world, TickContext ctx, Parcel parcel, long to, string how, long price)
    {
        long from = parcel.Owner;
        parcel.Owner = to;
        Log(world, ctx, "terra", parcel.Id, from, to, how, price, parcel.City);
    }

    internal static void Log(WorldState world, TickContext ctx, string kind, long id, long from, long to, string how, long price, Guid city) =>
        ctx.LogEvent(WorldEventKind.PropertyTransferred,
            string.Create(CultureInfo.InvariantCulture, $"{kind}|{id}|{from}|{to}|{how}|{price}|{city}"), sourceSystem: TenureSystem.SystemName);

    /// <summary>Põe a moeda na mão do dono: a pessoa, ou o cofre da cidade.</summary>
    public static void PayOwner(WorldState world, TickContext ctx, long owner, Guid city, long amount)
    {
        if (amount <= 0) return;
        if (Alive(world, owner)) { world.FindNpc(new NpcId(owner))!.CreditWallet(new Money(amount)); return; }
        var treasury = world.FindActiveCity(new CityId(city)) ?? world.ActiveCities().OrderBy(c => c.Id.Value).First();
        treasury.CreditTreasury(new Money(amount));
        world.RecordTreasury(treasury.Id, ctx.CurrentTick, revenue: amount, spending: 0);
    }

    public static bool Kin(WorldState world, long owner, Npc other)
    {
        if (owner == other.Id.Value || other.Spouse?.Value == owner) return true;
        if (world.FindNpc(new NpcId(owner)) is not { } o) return false;
        return o.MotherId == other.Id || o.FatherId == other.Id || other.MotherId == o.Id || other.FatherId == o.Id
            || (o.MotherId is { } m && other.MotherId == m) || (o.FatherId is { } f && other.FatherId == f)
            || Fatherhood.Role(world, o) == other.Id || Fatherhood.Role(world, other) == o.Id; // #173: o pai que criou é família para a casa
    }

    /// <summary>O dono mora nela, é parente de quem mora, ou nenhum dos dois. O criado (#192) não é da família da casa em que serve: nem a casa
    /// dele passa a ser dela, nem o parentesco dele a deixa morar de graça.</summary>
    public static string TieOf(WorldState world, long owner, Household household)
    {
        if (owner < 0) return "";
        bool kin = false;
        for (int i = 0; i < household.Members.Count; i++) // por índice: sem enumerador alocado
        {
            var id = household.Members[i];
            if (world.FindNpc(id) is { Service: not null } servant && servant.Id != household.Head) continue;
            if (id.Value == owner) return "propria";
            if (world.FindNpc(id) is { IsAlive: true } npc) kin |= Kin(world, owner, npc);
        }
        return kin ? "familia" : "";
    }

    /// <summary>Todo dia: o que era de quem saiu do mundo sem espólio passa a quem herda; quem mora de novo numa casa tem o trato escrito.</summary>
    public static void Daily(WorldState world, TickContext ctx)
    {
        var book = world.TitleBook;
        foreach (var t in book.Homes) if (!Holds(world, t.Owner)) TitleEstate.Settle(world, ctx, world.FindNpc(new NpcId(t.Owner)), t.Owner, "partida");
        foreach (var p in book.Parcels) if (!Holds(world, p.Owner)) TitleEstate.Settle(world, ctx, world.FindNpc(new NpcId(p.Owner)), p.Owner, "partida");
        var first = FirstHouseholds(world);
        Dictionary<BuildingId, int>? tenants = null;
        foreach (var t in book.Homes)
        {
            var id = new BuildingId(t.Building);
            var home = first.GetValueOrDefault(id);
            long now = home?.Id.Value ?? -1;
            if (now == t.Occupant) continue;
            bool sameHome = t.Occupant == -2;
            t.Occupant = now;
            if (!sameHome || home is null) t.LeaveBy = 0;
            if (home is null) { t.Rent = 0; continue; }
            string tie = TieOf(world, t.Owner, home);
            string terms = tie;
            if (tie.Length > 0) { t.Rent = 0; t.LeaveBy = 0; }
            else if (t.Owner == HomeTitle.Commune && t.Rent == 0) terms = "abrigo";
            else
            {
                terms = "aluguel";
                if (t.Rent == 0 && world.FindBuilding(id) is { } house)
                    t.Rent = HousePricing.RentOf(world, HousePricing.Of(world, house, HousePricing.Demand(world, house.City, tenants ??= HousePricing.Tenants(world))));
            }
            ctx.LogEvent(WorldEventKind.HouseOccupied, $"{t.Building}|{now}|{t.Owner}|{terms}|{t.Rent}", sourceSystem: TenureSystem.SystemName);
        }
    }
}
