using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#304: a invenção no sandbox. Quem tem oficina, habilidade e um motivo (o que não coube em casa ou na freguesia, ou andar demais) imagina uma peça: uma que leva outra no mesmo lugar, ou dá medidas a um veículo de força humana que a
/// física julga. Paga a madeira, gasta as próprias horas de bancada e pode falhar. O que dá certo entra no catálogo do mundo como dado (objeto, preço, material, desejo), e daí segue os caminhos de sempre:
/// a bancada faz, a loja vende, a casa compra por vontade, o corpo usa. Outra pessoa aprende fazendo a primeira cópia.</summary>
public static class Making
{
    public const string SourceName = "making";
    public const string Walking = "andar";
    private const int FirstResource = 1000; // acima dos recursos do cenário

    internal static MakingRules? Rules(WorldState world) => world.ObjectCatalog?.Making;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    // ---------------- a falta de andar ----------------

    /// <summary>As horas que a casa de <paramref name="npc"/> andou até as lojas na última semana (o dia velho pesa 1/7 a menos por dia).</summary>
    public static double WalkedHours(WorldState world, Npc npc, long nowMs) =>
        npc.Household is { } hid && world.Makings?.Walked.Find(w => w.Household == hid.Value) is { } walked ? Faded(walked, nowMs / DayMs(world)) / 60 : 0;

    private static double Faded(WalkedHome w, long day)
    {
        double minutes = w.Minutes;
        for (long d = w.Day; d < day && minutes > 0.5; d++) minutes *= 6.0 / 7;
        return minutes > 0.5 ? minutes : 0;
    }

    private sealed record Rides(HomeCatalog Catalog, int[] At);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<HomePiece>, Rides> Ridden = new();

    /// <summary>Quais móveis da casa são veículos: achados uma vez por mobília (quem trabalha longe pergunta isso várias vezes por hora).</summary>
    private static int[] RidesOf(IReadOnlyList<HomePiece> pieces, HomeCatalog catalog)
    {
        if (Ridden.TryGetValue(pieces, out var known) && ReferenceEquals(known.Catalog, catalog)) return known.At;
        int[] at = [.. Enumerable.Range(0, pieces.Count).Where(i => pieces[i].Spot is not null && catalog.Item(pieces[i].Id)?.Ride is not null)];
        Ridden.AddOrUpdate(pieces, new Rides(catalog, at));
        return at;
    }

    /// <summary>O veículo da casa que está em casa, o mais rápido; nulo se não tem ou se outra pessoa o levou.</summary>
    private static (Building Home, int Piece, HomeItem Item)? RideAtHome(WorldState world, Npc npc, long nowMs)
    {
        if (world.Makings is not { Kinds.Count: > 0 } ledger || world.ObjectCatalog is not { Home: { } homeCatalog } catalog || HomeLife.HomeOf(world, npc) is not { } home) return null;
        (Building, int, HomeItem)? best = null;
        double fastest = 0;
        var pieces = HomeFurniture.Of(home, catalog);
        foreach (int i in RidesOf(pieces, homeCatalog))
        {
            if (homeCatalog.Item(pieces[i].Id) is not { Ride: { } ride } item || ride.Mps <= fastest) continue;
            if (ledger.Out.Exists(o => o.Building == home.Id.Value && o.Piece == i && o.BackMs > nowMs)) continue;
            (best, fastest) = ((home, i, item), ride.Mps);
        }

        return best;
    }

    /// <summary>A ida até a loja no que a casa tem: a pé (<paramref name="walkMs"/>) ou no veículo que ninguém levou.</summary>
    internal static long TripMs(WorldState world, Npc npc, long walkMs, long nowMs) =>
        RideAtHome(world, npc, nowMs) is { Item.Ride: { } ride } ? Math.Min(walkMs, Math.Max(60_000L, (long)(walkMs * Math.Max(0.3, world.Players.WalkMps) / ride.Mps))) : walkMs; // #1397: quem corre mais que ele vai a pé

    /// <summary>Alguém saiu para a loja: num veículo da casa, que só volta com a pessoa, ou a pé, e as horas somam na casa.</summary>
    internal static void SetOut(WorldState world, Npc npc, (long AtMs, long BackMs) plan, bool toStore, long nowMs)
    {
        if (toStore) Leave(world, npc, 2 * (plan.AtMs - nowMs), plan.BackMs, nowMs);
    }

    /// <summary>A ida ao trabalho de quem sai do mapa: no veículo que está em casa (o turno todo com a pessoa) ou a pé. Devolve o tempo da ida.</summary>
    internal static long Commute(WorldState world, Npc npc, long walkMs, long endMs, long nowMs)
    {
        if (Rules(world) is not { Ride: not null }) return walkMs;
        long trip = TripMs(world, npc, walkMs, nowMs);
        Leave(world, npc, 2 * walkMs, endMs + trip, nowMs);
        return trip;
    }

    private static void Leave(WorldState world, Npc npc, long walkMs, long backMs, long nowMs)
    {
        if (Rules(world) is not { Ride: not null } || npc.Household is not { } hid) return;
        var ledger = world.MakingsLedger();
        ledger.Out.RemoveAll(o => o.BackMs <= nowMs);
        if (RideAtHome(world, npc, nowMs) is { } ride)
        {
            ledger.Out.Add(new RideOut(ride.Home.Id.Value, ride.Piece, backMs));
            if (ledger.Kind(ride.Item.Object) is { } kind)
            {
                kind.Trips++;
                if (kind.Inventor != npc.Id.Value) kind.OtherTrips++;
            }
        }
        else
        {
            long day = nowMs / DayMs(world);
            int at = ledger.Walked.FindIndex(w => w.Household == hid.Value);
            var walked = new WalkedHome(hid.Value, day, (at >= 0 ? Faded(ledger.Walked[at], day) : 0) + walkMs / 60_000.0);
            if (at >= 0) ledger.Walked[at] = walked; else ledger.Walked.Add(walked);
        }

        world.MakingsChanged();
    }

    // ---------------- a falta de lugar ----------------

    /// <summary>A casa quis a peça, podia pagar e não havia onde pôr. Sempre verdadeiro (quem chama segue adiante).</summary>
    internal static bool NoRoom(WorldState world, long household, string objectId, long nowMs)
    {
        if (Rules(world) is not { } rules) return true;
        long day = nowMs / DayMs(world);
        int at = world.Makings?.Cramped.FindIndex(c => c.Household == household && c.Object == objectId) ?? -1;
        if (at >= 0 && world.Makings!.Cramped[at].Day == day) return true;
        var ledger = world.MakingsLedger();
        if (at >= 0) ledger.Cramped[at] = new CrampedHome(household, objectId, day);
        else
        {
            ledger.Cramped.RemoveAll(c => day - c.Day > rules.RememberDays);
            ledger.Cramped.Add(new CrampedHome(household, objectId, day));
        }

        world.MakingsChanged();
        return true;
    }

    internal static bool Cramped(WorldState world, long household, string objectId, long nowMs) =>
        Rules(world) is { } rules && world.Makings?.Cramped.Exists(c => c.Household == household && c.Object == objectId && nowMs / DayMs(world) - c.Day <= rules.RememberDays) == true;

    // ---------------- a ideia ----------------

    /// <summary>De hora em hora: na hora do dado, quem tem oficina pesa o motivo e, se decide, começa o protótipo. O protótipo de quem morreu ou saiu da oficina se perde.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, CareerLedger careers, CareerCatalog catalog, long nowMs)
    {
        if (Rules(world) is not { } rules || nowMs % DayMs(world) / WorldMillis.PerHour != rules.Hour) return;
        if (world.Makings is { Works.Count: > 0 } open)
            foreach (var work in open.Works.ToList())
                if (world.FindNpc(new NpcId(work.Npc)) is not { IsAlive: true } || careers.Crafts?.Find(c => c.Seq == work.Seq) is not { } order || careers.JobOf(work.Npc)?.Employer != order.Employer)
                {
                    open.Works.Remove(work);
                    careers.Crafts?.RemoveAll(c => c.Seq == work.Seq);
                    if (careers.Crafts is { Count: 0 }) careers.Crafts = null;
                    world.MakingsChanged();
                    world.CareersChanged();
                }

        foreach (var job in careers.Jobs.OrderBy(j => j.Npc).ToList())
            if (catalog.Find(job.Career) is { Workshop: not null } && world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true } npc && world.FindWorkplace(new WorkplaceId(job.Employer)) is { Closed: false } shop)
                Consider(world, ctx, rules, careers, npc, shop, nowMs);
    }

    internal static double SkillOf(MakingRules rules, Npc npc)
    {
        double best = 0;
        foreach (int id in rules.Skills) best = Math.Max(best, npc.Skills.Get(new SkillType(id)));
        return best;
    }

    private static void Consider(WorldState world, TickContext ctx, MakingRules rules, CareerLedger careers, Npc npc, Workplace shop, long nowMs)
    {
        double skill = SkillOf(rules, npc);
        long day = nowMs / DayMs(world);
        var ledger = world.Makings;
        if (skill < rules.MinSkill || (ledger?.Kinds.Count ?? 0) + (ledger?.Works.Count ?? 0) >= rules.MaxKinds) return;
        if (ledger is not null && (ledger.Works.Exists(w => w.Npc == npc.Id.Value) || ledger.Tries.Find(t => t.Npc == npc.Id.Value) is { } last && day - last.Day < rules.GapDays)) return;
        var rng = world.Rng.OneShot($"making-{npc.Id.Value}-{day}");
        double wit = (0.5 + npc.Personality.Openness / 100.0) * (rules.Aspiration is { } dream && MoodMechanic.AspirationOf(world, npc)?.Id == dream ? rules.AspirationFactor : 1);
        foreach (var (motive, force) in Motives(world, rules, npc, nowMs).OrderByDescending(m => m.Force).ThenBy(m => m.Motive, StringComparer.Ordinal))
        {
            if (rng.NextDouble() >= rules.DailyChance * force * wit) continue;
            var idea = motive == Walking ? ImagineRide(world, rules, skill, rng) : Combine(world, motive, skill, nowMs, rng);
            if (idea is null) continue;
            var plan = motive == Walking ? RidePiece(world, rules, npc, idea.Ride!, "", 0) : Joined(world, rules, idea.A!, idea.B!, motive, "", 0);
            if (plan is not { } piece) continue;
            var materials = piece.Item.Craft!.Materials;
            long cost = 0;
            foreach (var (key, units) in materials) cost += units * PriceOf(world, rules, int.Parse(key, CultureInfo.InvariantCulture));
            long reserve = HomePlan.Of(world)?.Goals is { } goals ? IncomeBudget.SpendingReserve(world, npc, goals, nowMs) : 0;
            if (!Workshop.Has(shop, piece.Item.Craft) || HomePlan.AboveReserve(world, npc, reserve) < cost || !npc.TryDebitWallet(new Money(cost)).IsSuccess) return; // sem material ou sem dinheiro sobrando, a ideia espera
            shop.CreditTreasury(new Money(cost));
            foreach (var (key, units) in materials)
            {
                var resource = new ResourceType(int.Parse(key, CultureInfo.InvariantCulture));
                shop.Withdraw(resource, units);
                world.RecordTrade(shop.Id, resource, day, units, units * PriceOf(world, rules, resource.Id));
            }

            var order = Workshop.Add(world, careers, shop.Id.Value, "", 0, 0, piece.Item.Craft.Hours, nowMs);
            order.Started = true;
            order.Maker = npc.Id.Value;
            world.MakingsLedger().Works.Add(idea with { Seq = order.Seq, Npc = npc.Id.Value, Motive = motive });
            Tried(world.MakingsLedger(), npc.Id.Value, day, failed: false);
            world.MakingsChanged();
            HomePlan.Note(world, npc, nowMs, Text(rules, "started", npc, piece.Object.Name, Why(world, rules, motive)));
            return;
        }
    }

    private static void Tried(MakingLedger ledger, long npc, long day, bool failed)
    {
        int i = ledger.Tries.FindIndex(t => t.Npc == npc);
        var next = new MakingTry(npc, day, (i >= 0 ? ledger.Tries[i].Failures : 0) + (failed ? 1 : 0));
        if (i >= 0) ledger.Tries[i] = next; else ledger.Tries.Add(next);
    }

    /// <summary>A freguesia já tem uma peça nova para esta falta: só a falta de casa faz pensar noutra.</summary>
    private static bool Answered(WorldState world, string motive) => world.Makings?.Kinds.Exists(k => k.Motive == motive) == true;

    /// <summary>O que a madeira e a peça pronta que entra noutra custam a quem as leva à bancada.</summary>
    private static long PriceOf(WorldState world, MakingRules rules, int resource)
    {
        if (resource == rules.Material) return rules.MaterialPrice;
        foreach (var item in world.ObjectCatalog!.Home!.Items) if (item.Resource == resource) return item.Price;
        return rules.MaterialPrice;
    }

    /// <summary>As faltas da casa da pessoa e, com peso menor, as da freguesia, de 0 a 1 cada: a peça que não coube (o motivo é o id dela) e andar demais.</summary>
    private static List<(string Motive, double Force)> Motives(WorldState world, MakingRules rules, Npc npc, long nowMs)
    {
        var motives = new List<(string, double)>();
        if (world.Makings is not { } ledger) return motives;
        long day = nowMs / DayMs(world), mine = npc.Household?.Value ?? -1;
        int homes = Math.Max(1, world.Households.Count(h => h.Dwelling is not null && h.Id.Value != mine));
        foreach (var wanted in ledger.Cramped.Where(c => day - c.Day <= rules.RememberDays).GroupBy(c => c.Object).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            double others = Answered(world, wanted.Key) ? 0 : wanted.Count(c => c.Household != mine) / (double)homes;
            if ((wanted.Any(c => c.Household == mine) ? 1 : 0) + rules.TradeShare * others is > 0 and var force) motives.Add((wanted.Key, force));
        }

        if (rules.Ride is { } ride)
        {
            double others = 0;
            if (!Answered(world, Walking))
                foreach (var w in ledger.Walked)
                    if (w.Household != mine) others += Math.Clamp(Faded(w, day) / 60 / ride.WalkedHours, 0, 1);
            if (Math.Clamp(WalkedHours(world, npc, nowMs) / ride.WalkedHours, 0, 1) + rules.TradeShare * others / homes is > 0 and var force) motives.Add((Walking, force));
        }

        return motives;
    }

    // ---------------- uma peça que leva a outra ----------------

    /// <summary>A peça que pode levar outra: de bancada, com um uso que é dela (não delega a dormir ou comer, não gasta a despensa).</summary>
    private static bool Carries(ObjectCatalog catalog, HomeItem item) =>
        item is { Craft: not null, Ride: null, Price: > 0 } && catalog.Find(item.Object)?.Uses is { Count: > 0 } uses && uses.Any(u => Plain(u) && !u.Hidden) && uses.All(Plain);

    private static bool Plain(ObjectUseDef u) => u.Action is null && u.Consumes is null && u.Produces is null && !u.Remedy;

    /// <summary>Qual peça das casas apertadas faria uma só com a que não coube (a mais pesada leva a outra e cabe no lugar da que já estava), pelo que parece custar (o erro cai com a habilidade); nulo se nenhuma serve ou se todas já existem.</summary>
    private static MakingWork? Combine(WorldState world, string wanted, double skill, long nowMs, WorldRng rng)
    {
        var catalog = world.ObjectCatalog!;
        if (catalog.Home!.Item(wanted) is not { Ride: null, Price: > 0 } b || catalog.Find(wanted) is not { } objB || objB.Uses?.All(Plain) == false) return null;
        var owned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var house in world.Households)
            if (Cramped(world, house.Id.Value, wanted, nowMs) && house.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { } home)
                foreach (var piece in HomeFurniture.Of(home, catalog)) if (piece.Spot is not null) owned.Add(piece.Id);
        MakingWork? best = null;
        double top = double.MaxValue;
        double weight = KgOf(catalog, wanted);
        foreach (var had in catalog.Home.Items) // a que já está na casa e dá o lugar
        {
            if (!owned.Contains(had.Object) || had.Includes(wanted) || b.Includes(had.Object) || catalog.Find(had.Object) is not { } objHad) continue;
            var (body, rider, objBody, objRider) = weight > KgOf(catalog, had.Object) ? (b, had, objB, objHad) : (had, b, objHad, objB); // a mais pesada leva a outra
            if (!Carries(catalog, body) || rider.Ride is not null || objRider.Uses?.All(Plain) == false || RoomsOf(body, rider) is { Count: 0 } || Area(objBody) > Area(objHad)) continue;
            if (objRider.Uses is { Count: > 0 } extra && extra.All(u => objBody.Uses!.Any(x => x.Id == u.Id))) continue; // faria a mesma coisa duas vezes
            var parts = PartsOf(body).Concat(PartsOf(rider)).Order(StringComparer.Ordinal).ToList();
            if (parts.Count > 3 || catalog.Home.Items.Any(i => i.Parts?.Order(StringComparer.Ordinal).SequenceEqual(parts) == true)) continue;
            double believed = (had.Price + b.Price) * (1 + (rng.NextDouble() - 0.5) * (1.5 - skill / 100));
            if (believed < top) (top, best) = (believed, new MakingWork(0, 0, wanted, body.Object, rider.Object));
        }

        return best;
    }

    private static double KgOf(ObjectCatalog catalog, string id) => catalog.Home!.Haul?.HeftOf(id)?.Kg ?? 0;

    private static int Area(ObjectDescriptor piece) => ObjectFootprint.SizeOf(piece) is var (w, d) ? w * d : 1;

    private static IReadOnlyList<string> PartsOf(HomeItem item) => item.Parts ?? [item.Object];

    /// <summary>Os cômodos em que as duas podem ficar (nulo = em qualquer um; vazio = em nenhum).</summary>
    private static List<string>? RoomsOf(HomeItem a, HomeItem b) =>
        a.Rooms is { Count: > 0 } ra ? b.Rooms is { Count: > 0 } rb ? ra.Intersect(rb).ToList() : ra.ToList() : b.Rooms is { Count: > 0 } only ? only.ToList() : null;

    private readonly record struct Piece(ObjectDescriptor Object, HomeItem Item, HomeHeft Heft, PlanGoal Wish);

    /// <summary>A peça <paramref name="a"/> com <paramref name="b"/> embutida, no lugar da que a casa já tinha (a que não é <paramref name="wanted"/>): os usos, a beleza, o peso, as horas, o material e o preço das duas (a que não é de bancada entra pronta).</summary>
    private static Piece? Joined(WorldState world, MakingRules rules, string a, string b, string wanted, string id, int resource)
    {
        var catalog = world.ObjectCatalog!;
        if (catalog.Home!.Item(a) is not { Craft: { } craftA } itemA || catalog.Home.Item(b) is not { } itemB || catalog.Find(a) is not { Uses: { } usesA } objA || catalog.Find(b) is not { } objB) return null;
        string had = a == wanted ? b : a;
        var uses = usesA.ToList();
        foreach (var u in objB.Uses ?? []) if (!uses.Exists(x => x.Id == u.Id)) uses.Add(u);
        var parts = PartsOf(itemA).Concat(PartsOf(itemB)).ToList();
        var names = parts.Select(p => catalog.Find(p)?.Name ?? p).ToList();
        string name = rules.Texts["name"].Replace("{a}", names[0]).Replace("{b}", string.Join(" e ", names.Skip(1).Select(Lower)));
        double top = objA.Model is { SizeM.Count: >= 3 } model ? model.SizeM[2] : 0;
        var shape = objA.Shape.ToList();
        foreach (var p in objB.Shape) shape.Add(p with { Offset = [p.Offset[0], Cm(top + p.Offset[1]), p.Offset[2]] });
        var materials = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var (k, v) in craftA.Materials) materials[k] = v;
        foreach (var (k, v) in itemB.Craft?.Materials ?? new Dictionary<string, long> { [itemB.Resource.ToString(CultureInfo.InvariantCulture)] = 1 }) materials[k] = materials.GetValueOrDefault(k) + v;
        int hours = craftA.Hours + (itemB.Craft?.Hours ?? 0) + rules.JointHours;
        long price = Math.Max(itemA.Price + itemB.Price + rules.JointHours * rules.PricePerHour, Floor(rules, hours, materials.GetValueOrDefault(rules.Material.ToString(CultureInfo.InvariantCulture))));
        var descriptor = objA with
        {
            Id = id,
            Name = name,
            Shape = shape,
            Uses = uses,
            Light = objA.Light ?? objB.Light,
            Model = objA.Model is { } ma && objB.Model is { } mb ? ma with { With = [.. ma.With ?? [], mb with { With = null }, .. mb.With ?? []] } : objA.Model,
        };
        var item = itemA with { Object = id, Price = price, Beauty = itemA.Beauty + itemB.Beauty, Resource = resource, Craft = new HomeCraft(hours, materials), Rooms = RoomsOf(itemA, itemB), Parts = parts };
        var heftA = catalog.Home.Haul?.HeftOf(a) ?? new HomeHeft(0, 0);
        var heftB = catalog.Home.Haul?.HeftOf(b) ?? new HomeHeft(0, 0);
        var wish = new PlanGoal(id, id, rules.Texts["wish"], rules.Wish.Chance, [new PlanClause("cramped", wanted), new PlanClause("owns", had, Min: 1), new PlanClause("owns", id, Max: 0)], rules.Wish.Traits, Replaces: had, Save: true);
        return new Piece(descriptor, item, new HomeHeft(heftA.Kg + heftB.Kg, heftA.Liters + heftB.Liters), wish);
    }

    // ---------------- o veículo ----------------

    /// <summary>As medidas que parecem render mais, entre várias que a pessoa imagina; o que ela acha da madeira e do chão erra conforme o que não sabe.</summary>
    private static MakingWork? ImagineRide(WorldState world, MakingRules rules, double skill, WorldRng rng)
    {
        var real = rules.Ride!;
        double noise = real.JudgmentNoise * (1 - skill / 100), fastest = Math.Max(0.3, world.Players.WalkMps) * real.MinGain;
        string? parent = null;
        foreach (var k in world.Makings?.Kinds ?? [])
            if (k.Ride is { } known && known.Speed(real) * 1.05 > fastest) (fastest, parent) = (known.Speed(real) * 1.05, k.Id); // quem conhece um quer um melhor
        var believed = real with
        {
            BendMpa = real.BendMpa * (1 + noise * (2 * rng.NextDouble() - 1)),
            Rolling = real.Rolling * (1 + noise * (2 * rng.NextDouble() - 1)),
        };
        RideShape? best = null;
        double top = 0;
        for (int i = 0; i < real.Tries; i++)
        {
            var shape = new RideShape(2 + (int)(rng.NextDouble() * 3), Cm(0.25 + 0.7 * rng.NextDouble()), Cm(0.03 + 0.05 * rng.NextDouble()), Cm(0.7 + 0.8 * rng.NextDouble()), Cm(0.03 + 0.08 * rng.NextDouble()));
            double speed = shape.Speed(believed);
            if (speed < fastest || !shape.Holds(believed)) continue;
            double score = speed - shape.MassKg(real) / 50;
            if (best is null || score > top) (top, best) = (score, shape);
        }

        return best is null ? null : new MakingWork(0, 0, Walking, parent, null, best);
    }

    private static Piece RidePiece(WorldState world, MakingRules rules, Npc maker, RideShape shape, string id, int resource)
    {
        var r = rules.Ride!;
        double mass = shape.MassKg(r);
        long units = Math.Max(1, (long)Math.Ceiling(mass / r.KgPerUnit));
        int hours = (int)Math.Ceiling(mass * r.HoursPerKg) + rules.JointHours, model = 1 + (world.Makings?.Kinds.Count(k => k.Ride is not null) ?? 0);
        double height = Cm(shape.Diameter / 2 + shape.Beam + 0.25), width = shape.Wheels == 2 ? 0.45 : 0.7;
        string name = rules.Texts["ride"].Replace("{n}", shape.Wheels.ToString(CultureInfo.InvariantCulture)).Replace("{who}", maker.Name);
        if (model > 1) name += $" ({model})";
        var parts = new List<ObjectPart> { new("box", [Cm(shape.Beam * 2), Cm(shape.Beam), Cm(shape.Length)], [0, Cm(shape.Diameter / 2 + shape.Beam / 2), 0], r.Color) };
        var descriptor = new ObjectDescriptor(id, "vehicle", parts, 0, [], Name: name,
            Model: new ObjectModel("ride", [width, Cm(shape.Length + shape.Diameter), height], new Dictionary<string, string> { ["wood"] = r.Color, ["wheels"] = shape.Wheels.ToString(CultureInfo.InvariantCulture), ["diameter"] = shape.Diameter.ToString(CultureInfo.InvariantCulture) }, "center"));
        var item = new HomeItem(id, world.ObjectCatalog!.Home!.Categories[^1].Id, Floor(rules, hours, units), 0, resource,
            Craft: new HomeCraft(hours, new Dictionary<string, long> { [rules.Material.ToString(CultureInfo.InvariantCulture)] = units }), Ride: new HomeRide(Cm(shape.Speed(r)), shape.Wheels));
        return new Piece(descriptor, item, new HomeHeft(Tenth(mass), Math.Ceiling(width * (shape.Length + shape.Diameter) * height * 1000)),
            new PlanGoal(id, id, rules.Texts["wishRide"], rules.Wish.Chance, [new PlanClause("walked", Above: r.WalkedHours), new PlanClause("owns", id, Max: 0)], rules.Wish.Traits, Save: true));
    }

    // ---------------- da bancada ao mundo ----------------

    /// <summary>A primeira vez que alguém faz uma peça que outro inventou leva mais tempo: é assim que se aprende.</summary>
    internal static void FirstCopy(WorldState world, CraftOrder piece, long worker)
    {
        if (Rules(world) is not { } rules || world.Makings?.Kind(piece.Object) is not { } kind || kind.Makers.Contains(worker)) return;
        piece.Maker = worker;
        piece.NeedMs = (long)(piece.NeedMs * rules.CopyHoursFactor);
    }

    /// <summary>A primeira cópia de quem morreu ou deixou a oficina passa a <paramref name="worker"/>, de onde parou: quem já sabe a termina no tempo comum, quem não sabe aprende com ela. O protótipo não passa a ninguém (a ideia era de quem o fazia).</summary>
    internal static bool TakeOver(WorldState world, CareerLedger careers, CraftOrder piece, long worker)
    {
        if (piece.Maker is not { } maker || world.FindNpc(new NpcId(maker)) is { IsAlive: true } && careers.JobOf(maker)?.Employer == piece.Employer) return false;
        if (world.Makings is { } ledger)
            foreach (var w in ledger.Works) if (w.Seq == piece.Seq) return false;
        piece.Maker = null;
        if (world.ObjectCatalog?.Home?.Item(piece.Object)?.Craft is { } craft) piece.NeedMs = Math.Max(1, craft.Hours) * (long)WorldMillis.PerHour;
        FirstCopy(world, piece, worker);
        piece.NeedMs = Math.Max(piece.NeedMs, piece.DoneMs); // o que já foi feito não se perde
        return true;
    }

    /// <summary>A bancada terminou uma peça de <see cref="CraftOrder.Maker"/>. Falso = era a primeira cópia (segue para a prateleira, e quem a fez agora sabe); verdadeiro = era um protótipo, resolvido aqui.</summary>
    internal static bool Finished(WorldState world, TickContext? ctx, CraftOrder order, long nowMs)
    {
        if (Rules(world) is not { } rules || world.Makings is not { } ledger || order.Maker is not { } maker || world.FindNpc(new NpcId(maker)) is not { } npc) return order.Object.Length == 0;
        if (rules.Skills.Count > 0) npc.GainSkill(new SkillType(rules.Skills[0]), rules.PracticePerHour * order.NeedMs / WorldMillis.PerHour, 100); // fazer o que nunca se fez ensina
        int at = ledger.Works.FindIndex(w => w.Seq == order.Seq);
        if (at < 0)
        {
            if (ledger.Kind(order.Object) is not { } known || known.Makers.Contains(npc.Id.Value)) return order.Object.Length == 0;
            known.Makers.Add(npc.Id.Value);
            world.MakingsChanged();
            ctx?.LogEvent(WorldEventKind.PieceCopied, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{known.Inventor}|{known.Id}|{known.Name}"), SourceName);
            HomePlan.Note(world, npc, nowMs, Text(rules, "copied", npc, known.Name, ""));
            return false;
        }

        var work = ledger.Works[at];
        ledger.Works.RemoveAt(at);
        world.MakingsChanged();
        double skill = SkillOf(rules, npc);
        string id = $"made-{ledger.Kinds.Count + 1}";
        int resource = Math.Max(FirstResource, world.ObjectCatalog!.Home!.Items.Max(i => i.Resource) + 1);
        var made = work.Ride is { } shape ? RidePiece(world, rules, npc, shape, id, resource) : Joined(world, rules, work.A!, work.B!, work.Motive, id, resource);
        if (made is not { } piece) return true;
        string? failed = work.Ride is { } ride
            ? !ride.Holds(rules.Ride!) ? "quebrou" : ride.Speed(rules.Ride!) < Math.Max(0.3, world.Players.WalkMps) * rules.Ride!.MinGain ? "lento" : null
            : world.Rng.OneShot($"making-done-{npc.Id.Value}-{order.Seq}").NextDouble() < rules.SuccessBase + rules.SuccessPerSkill * skill ? null : "encaixe";
        if (failed is not null)
        {
            Tried(ledger, npc.Id.Value, nowMs / DayMs(world), failed: true);
            ctx?.LogEvent(WorldEventKind.PieceTrialFailed, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{piece.Object.Name}|{work.Motive}|{failed}"), SourceName);
            HomePlan.Note(world, npc, nowMs, Text(rules, "failed", npc, piece.Object.Name, rules.Texts.GetValueOrDefault(failed) ?? failed));
            return true;
        }

        world.AddKind(piece.Object, piece.Item, piece.Heft, piece.Wish);
        ledger.Kinds.Add(new MadeKind
        {
            Id = id,
            Name = piece.Object.Name!,
            Inventor = npc.Id.Value,
            AtMs = nowMs,
            Motive = work.Motive,
            A = work.A,
            B = work.B,
            Makers = [npc.Id.Value],
            Ride = work.Ride,
        });
        ctx?.LogEvent(WorldEventKind.PieceInvented, string.Create(CultureInfo.InvariantCulture,
            $"{npc.Id.Value}|{id}|{piece.Object.Name}|{work.Motive}|{work.A}|{work.B}|{piece.Item.Price}|{order.NeedMs / WorldMillis.PerHour}"), SourceName);
        HomePlan.Note(world, npc, nowMs, Text(rules, "invented", npc, piece.Object.Name, Why(world, rules, work.Motive)));
        Keep(world, npc, order, piece);
        return true;
    }

    /// <summary>O protótipo é de quem o fez: espera na loja em nome da casa dele e vai para lá como qualquer compra; sem lugar em casa, fica à venda na prateleira.</summary>
    private static void Keep(WorldState world, Npc npc, CraftOrder order, Piece piece)
    {
        var catalog = world.ObjectCatalog!;
        if (HomeLife.HomeOf(world, npc) is { } home && HomePlan.HasRoom(home, catalog, catalog.Home!, piece.Wish))
        {
            HomeCommands.Editable(world, home);
            HomeFreight.Reserve(world, home, piece.Object.Id, 0, 0, 0);
            HomePlan.Retag(world, home, home.Edit!.Parcels.Count - 1, npc.Id.Value);
        }
        else world.FindWorkplace(new WorkplaceId(order.Employer))?.Deposit(new ResourceType(piece.Item.Resource), 1, world.EconomyRules);
    }

    private static long Floor(MakingRules rules, int hours, long units) => hours * rules.PricePerHour + units * rules.PricePerUnit;

    private static string Why(WorldState world, MakingRules rules, string motive) =>
        motive == Walking ? rules.Texts["walking"] : rules.Texts["lack"].Replace("{item}", Lower(world.ObjectCatalog?.Find(motive)?.Name ?? motive));

    private static string? Text(MakingRules rules, string key, Npc who, string? item, string why) =>
        rules.Texts.GetValueOrDefault(key)?.Replace("{who}", who.Name).Replace("{item}", item).Replace("{why}", why);

    private static string Lower(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
    private static double Tenth(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
    private static double Cm(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
