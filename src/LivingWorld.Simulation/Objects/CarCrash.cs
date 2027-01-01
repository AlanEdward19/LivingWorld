using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1433: a batida do veículo da casa (<see cref="HomeCrash"/>), a mesma regra para quem o motor decide e para o corpo do jogador. A sorte sai uma vez, na partida, pelas causas reais de quem dirige; o choque
/// acontece no ponto da rota em que caiu, contra o que está ao lado da rua ali: gente, carro parado, árvore ou prédio. Massa e velocidade dizem o estrago dos dois lados; quem bateu paga, fica devendo ou foge.</summary>
internal static class CarCrash
{
    /// <summary>O sufixo do evento (<see cref="BodyTaskSystem"/>): <c>casa|saída|célula|crash</c>; a célula -1 é a direção do jogador.</summary>
    public const string EventKind = "crash";

    /// <summary>A que distância da rota (células) uma coisa ainda é atingida por quem sai da pista.</summary>
    private const int SwerveCells = 2;

    private const double FenceShare = 4; // a cerca quebra quatro vezes mais fácil que a parede, e pesa isso a menos na casa

    private const string Death = "batida";

    /// <summary>O motivo do caso de quem feriu ou matou alguém com o veículo: foi sem querer, e a pena não é a de quem quis matar.</summary>
    internal const string Motive = "volante";

    public static HomeCrash? RulesOf(WorldState world) => HomeFreight.HaulOf(world)?.Crash;

    // ---------------- o veículo batido ----------------

    /// <summary>O motivo de o veículo não sair: na oficina ou quebrado; nulo se ele anda.</summary>
    public static string? Stuck(WorldState world, Building? home) =>
        home?.Vehicle is not { DamagePm: > 0 } own || RulesOf(world) is not { } rules ? null
            : own.MendMs is not null ? "o veículo está no conserto" : own.DamagePm >= rules.BrokenPm ? "o veículo está quebrado: precisa de conserto" : null;

    /// <summary>Quanto da velocidade o veículo ainda faz (1 = inteiro).</summary>
    public static double Pace(WorldState world, Building? home) =>
        home?.Vehicle is { DamagePm: > 0 and var pm } && RulesOf(world) is { } rules ? 1 - rules.SlowShare * Math.Min(1000, pm) / 1000.0 : 1;

    /// <summary>Quem se feriu numa batida há pouco não quer dirigir.</summary>
    public static bool Afraid(WorldState world, Building? home, Npc npc) =>
        home?.Vehicle is { Shy: { } who, ShyMs: { } until } && who == npc.Id.Value && world.CurrentDate.TotalMilliseconds < until;

    /// <summary>O que custa consertar este estrago.</summary>
    public static long CostOf(HomeCrash rules, HomeVehicle model, int damagePm) => Math.Max(1, (long)Math.Ceiling((model.Price ?? 0) * rules.CostShare * damagePm / 1000));

    /// <summary>De hora em hora: o conserto que acabou, e a casa que manda consertar com o dinheiro dela. A do jogador espera a ordem dele (<see cref="Order"/>), a menos que outro adulto da casa a dê.</summary>
    public static void Hourly(WorldState world, TickContext ctx, long nowMs)
    {
        if (RulesOf(world) is not { } rules || HomeFreight.HaulOf(world) is not { } haul) return;
        foreach (var home in world.Buildings)
        {
            if (home.Vehicle is not { DamagePm: { } pm and > 0 } own) continue;
            if (own.MendMs is { } done)
            {
                if (nowMs < done) continue;
                int left = own.MendTo ?? 0;
                home.Vehicle = own with { DamagePm = left > 0 ? left : null, MendMs = null, MendTo = null };
                ctx.LogEvent(WorldEventKind.VehicleMended, string.Create(CultureInfo.InvariantCulture, $"{HouseOf(world, home)?.Id.Value ?? -1}|{home.Position?.X}|{home.Position?.Y}|{(left > 0 ? 0 : CostOf(rules, Vehicles.Of(haul, home)!, pm))}|{left}"), BodyTaskSystem.SystemName);
                world.TouchBuildings();
                continue;
            }

            if (HouseOf(world, home) is not { } house || InUse(world, home)) continue;
            if (house.Members.Select(world.FindNpc).OfType<Npc>().All(n => !n.IsAlive || n.ControllerId is not null || n.AgeYears(world.CurrentDate) < 16)) continue; // gastar é de quem conduz
            Mend(world, haul, rules, home, house, own, pm, nowMs);
        }
    }

    /// <summary>O morador manda consertar: o motivo, se não cabe.</summary>
    public static string? Order(WorldState world, HomeHaul haul, Building home, Npc npc, bool commit)
    {
        if (RulesOf(world) is not { } rules || home.Vehicle is not { DamagePm: { } pm and > 0 } own) return "o veículo está inteiro";
        if (own.MendMs is not null) return "o veículo já está no conserto";
        if (HouseOf(world, home) is not { } house || npc.Household != house.Id) return "o veículo não é da sua casa";
        if (InUse(world, home)) return "alguém está com o veículo";
        if (pm < rules.BrokenPm && !Affords(world, house, CostOf(rules, Vehicles.Of(haul, home)!, pm))) return "a casa não tem dinheiro para o conserto";
        if (commit) Mend(world, haul, rules, home, house, own, pm, world.CurrentDate.TotalMilliseconds);
        return null;
    }

    /// <summary>O que o conserto desta casa custa agora: nulo quando ela não pode pagar e só cabe o remendo de casa.</summary>
    public static long? Price(WorldState world, HomeHaul haul, Building home) =>
        RulesOf(world) is { } rules && HouseOf(world, home) is { } house && CostOf(rules, Vehicles.Of(haul, home)!, home.Vehicle?.DamagePm ?? 0) is var cost && Affords(world, house, cost) ? cost : null;

    private static bool Affords(WorldState world, Household house, long cost) => HomeRepair.Wallets(world, house) >= cost && HomeCommands.Shop(world, world.ObjectCatalog!.Home!) is not null;

    private static bool InUse(WorldState world, Building home) => DailyCar.TripUnderWay(home) || HomeFreight.DriverOf(world, home) is not null;

    private static void Mend(WorldState world, HomeHaul haul, HomeCrash rules, Building home, Household house, OwnedVehicle own, int pm, long nowMs)
    {
        long cost = CostOf(rules, Vehicles.Of(haul, home)!, pm);
        if (Affords(world, house, cost) && HomeCommands.Shop(world, world.ObjectCatalog!.Home!) is { } shop)
        {
            shop.CreditTreasury(new Money(HomeRepair.Charge(world, house, cost)));
            home.Vehicle = own with { MendMs = nowMs + (long)(Math.Max(1, rules.FullHours * pm / 1000) * WorldMillis.PerHour), MendTo = 0 };
        }
        else if (pm >= rules.BrokenPm) home.Vehicle = own with { MendMs = nowMs + (long)(rules.PatchHours * WorldMillis.PerHour), MendTo = rules.BrokenPm - 1 }; // sem dinheiro: o remendo de casa
        else return; // amassado, mas anda: fica assim até a casa poder pagar
        world.TouchBuildings();
    }

    private static Household? HouseOf(WorldState world, Building home)
    {
        foreach (var house in world.Households)
            if (house.Dwelling == home.Id && !house.IsEmpty) return house;
        return null;
    }

    // ---------------- a sorte ----------------

    /// <summary>A chance de bater numa saída e a causa que mais pesa nela.</summary>
    internal static (double Chance, string Cause) Odds(WorldState world, HomeCrash rules, Npc driver, int minAge, long nowMs)
    {
        double chance = rules.PerMillion / 1_000_000, most = 1;
        string cause = "distracao";
        void Weigh(bool on, double factor, string name)
        {
            if (!on) return;
            chance *= factor;
            if (factor > most) (most, cause) = (factor, name);
        }

        Weigh(driver.SleepNeed.ValueAtMs(nowMs) < rules.SleepBelow, rules.Tired, "sono");
        Weigh(driver.AgeYears(world.CurrentDate) < minAge + rules.NoviceYears, rules.Novice, "impericia");
        Weigh(PowerSun.IsNight(world, nowMs), rules.Night, "noite");
        Weigh(WeatherNow.RowAt(world, driver.CurrentLocation) is { Kind: not Precipitation.None }, rules.Rain, "chuva");
        Weigh(driver.Personality.Impulsivity >= rules.HastyFrom, rules.Hasty, "pressa");
        return (Math.Min(1, chance), cause);
    }

    /// <summary>Saiu de carro: sorteia se bate e onde. Só marca o evento; o mundo não muda até lá.</summary>
    /// <param name="cells">Quantas células a rota tem; 0 = o jogador ao volante, e o ponto é um instante até <paramref name="spanMs"/>.</param>
    internal static void Plan(WorldState world, TickContext ctx, Building home, Npc driver, long outMs, int cells, long spanMs, CarTrip? trip = null)
    {
        if (RulesOf(world) is not { } rules || cells == 1) return;
        var rng = ctx.OneShot($"crash-{home.Id.Value}-{outMs}");
        double luck = rng.NextDouble(), where = rng.NextDouble();
        if (luck >= Odds(world, rules, driver, HomeFreight.HaulOf(world)?.Daily?.MinAgeYears ?? 18, outMs).Chance) return;
        int cell = cells == 0 ? -1 : 1 + (int)(where * (cells - 1));
        if (trip?.Waits is [var brakes, ..] && brakes.At > 0) cell = brakes.At; // quem não freou a tempo bate onde devia ter parado
        long at = outMs + (cells == 0 ? (long)((0.2 + 0.6 * where) * spanMs) : trip!.ArriveMs(cell, false));
        ctx.ScheduleEventAtMs(at, BodyTaskSystem.SystemName, $"{home.Id.Value}|{outMs}|{cell}|{EventKind}");
    }

    /// <summary>O evento da batida: vale se a saída ainda é a mesma e quem dirige ainda está ao volante.</summary>
    internal static void OnEvent(WorldState world, TickContext ctx, Building home, long outMs, int cell)
    {
        if (cell >= 0)
        {
            if (DailyCar.DriverAt(world, home, outMs, cell) is var (driver, from, at, mps)) Hit(world, ctx, home, driver, from, at, mps, byPlayer: false);
        }
        else if (HomeFreight.DriverOf(world, home) is { } who && who.BodyTask!.StartedAtMs == outMs) Bump(world, ctx, home, who);
    }

    /// <summary>Freou tarde: bateu no carro de <paramref name="other"/>, que alguém dirigia.</summary>
    internal static void Into(WorldState world, TickContext ctx, Building home, Npc driver, Building other, CellCoord from, CellCoord at, double mps) => Hit(world, ctx, home, driver, from, at, mps, byPlayer: false, other);

    /// <summary>O jogador ao volante bateu onde está.</summary>
    internal static void Bump(WorldState world, TickContext ctx, Building home, Npc driver)
    {
        if (RulesOf(world) is null || HomeFreight.DrivingMps(world, driver) is not { } mps) return;
        var at = PlayerGround.PoseOf(world, driver);
        var (x, y) = driver.Fine is { } fine ? (Math.Sign(fine.HeadingX), Math.Sign(fine.HeadingY)) : (0, 0);
        Hit(world, ctx, home, driver, new CellCoord(at.X - x, at.Y - y), at, mps, byPlayer: true);
    }

    // ---------------- o choque ----------------

    internal static void Hit(WorldState world, TickContext ctx, Building home, Npc driver, CellCoord from, CellCoord at, double mps, bool byPlayer, Building? into = null)
    {
        if (RulesOf(world) is not { } rules || HomeFreight.HaulOf(world) is not { } haul || Vehicles.Of(haul, home) is not { } model) return;
        long now = world.CurrentDate.TotalMilliseconds;
        double mass = model.MassKg ?? 1200, share = 0.5 + ctx.OneShot($"crash-hit-{home.Id.Value}-{now}").NextDouble(); // de raspão ou de frente
        double joules = 0.5 * mass * mps * mps * share;
        string cause = Odds(world, rules, driver, haul.Daily?.MinAgeYears ?? 18, now).Cause, what = "none", outcome = "nada";
        long target = -1, due = 0;
        Npc? wronged = null, struck = null; // struck: quem dirigia o outro carro
        double theirMps = 0; // o tranco que o outro carro leva
        if (into is null && Walker(world, driver, at) is { } walker)
        {
            (what, target, wronged) = ("person", walker.Id.Value, walker);
            Impacts.Rammed(world, ctx, walker, at.X - from.X, at.Y - from.Y, mass, mps, Impacts.Vehicle, driver);
            joules *= Impacts.MassKg(world, walker) / mass; // um corpo pouco amassa o veículo
            due = CostOf(rules, model, 100);
        }
        else if ((into ?? Parked(world, haul, home, at)) is { } other)
        {
            (what, target, joules) = ("vehicle", other.Id.Value, joules / 2);
            var theirs = Vehicles.Of(haul, other)!;
            int pm = Dent(world, haul, rules, other, joules, now);
            due = CostOf(rules, theirs, pm);
            struck = HomeFreight.DriverOf(world, other) ?? (other.Edit?.Trip is { Lost: false } ride && DailyCar.Spot(ride, now) is not null ? world.FindNpc(new NpcId(ride.Driver)) : null);
            theirMps = mps * mass / (mass + (theirs.MassKg ?? 1200));
            if (Stuck(world, other) is not null) // o outro também não segue
            {
                if (HomeFreight.DriverOf(world, other) is { ControllerId: not null } held) HomeFreight.StopAt(world, ctx, held, other, PlayerGround.PoseOf(world, held));
                else DailyCar.Halt(world, ctx, other, now);
            }

            wronged = HouseOf(world, other) is { } owners ? world.FindNpc(owners.Head) : null;
        }
        else if (Tree(world, at) is { } tree)
        {
            what = "tree";
            target = tree.Cell.X * 100_000L + tree.Cell.Y;
            PlayerNature.Take(world, tree.Cell, now, (long)(joules / rules.TreeJ)); // lascada ou, com força bastante, derrubada: volta a crescer como a cortada
        }
        else if (Wall(world, at) is var (wall, fence))
        {
            (what, target) = (fence ? "fence" : "building", wall.Id.Value);
            int before = wall.DamagePm;
            bool flees = Flees(driver);
            StructureDamage.Strike(world, ctx, flees ? driver : null, wall, joules / rules.WallJ / (fence ? FenceShare : 1)); // quem foge responde se foi visto
            due = wall.DamagePm > before ? RepairWorks.CostOf(world, wall.DamagePm - before) : 0;
            wronged = world.FindNpc(new NpcId(RepairWorks.OwnerOf(world, wall).Owner));
        }

        int damage = Dent(world, haul, rules, home, joules, now);
        if (due > 0) outcome = Settle(world, ctx, driver, wronged, due);
        int harm = (int)Math.Round(Math.Max(0, mps - rules.SafeMps) * rules.HarmPerMps * share * (model.Open == true ? rules.OpenFactor : 1));
        if (what == "person") harm /= 2;
        if (harm > 0 && home.Vehicle is { } own) home.Vehicle = own with { Shy = driver.Id.Value, ShyMs = now + (long)(rules.ShyDays * world.Calendar.HoursPerDay * WorldMillis.PerHour) };
        ctx.LogEvent(WorldEventKind.VehicleCrashed, string.Create(CultureInfo.InvariantCulture, $"{driver.Id.Value}|{wronged?.Id.Value ?? -1}|{at.X}|{at.Y}|{what}|{target}|{cause}|{damage}|{harm}|{outcome}"), BodyTaskSystem.SystemName);
        Noise.Outside(world, ctx, home, at, driver.Id.Value, Noise.EventCar, now);
        if (harm > 0) Hurt(world, ctx, driver, harm);
        int theirHarm = (int)Math.Round(Math.Max(0, theirMps - rules.SafeMps) * rules.HarmPerMps * share);
        if (struck is { IsAlive: true } hurt && theirHarm > 0) Hurt(world, ctx, hurt, theirHarm, driver);
        if (!driver.IsAlive || Fainting.Down(driver) || Stuck(world, home) is not null) // ali ele fica
        {
            if (byPlayer) HomeFreight.StopAt(world, ctx, driver, home, at);
            else DailyCar.Halt(world, ctx, home, now);
        }

        world.TouchBuildings();
    }

    /// <summary>A energia no veículo da casa: o estrago que ela fez, em milésimos do que as peças dele aguentam.</summary>
    private static int Dent(WorldState world, HomeHaul haul, HomeCrash rules, Building home, double joules, long nowMs)
    {
        var model = Vehicles.Of(haul, home)!;
        double strength = model.Shape?.Sum(p => p.StrengthJ ?? 0) is > 0 and var parts ? parts : (model.MassKg ?? 1200) * rules.BodyJPerKg;
        int pm = (int)Math.Clamp(Math.Round(1000 * joules / strength), 1, 1000);
        var own = home.Vehicle ?? new OwnedVehicle(model.Id, model.Color, nowMs);
        home.Vehicle = own with { DamagePm = Math.Min(1000, (own.DamagePm ?? 0) + pm), MendTo = own.MendMs is null ? null : Math.Min(1000, (own.MendTo ?? 0) + pm) }; // no conserto, o que já foi pago vale: só o amassado novo fica para depois
        return pm;
    }

    /// <summary>O tranco em quem está no volante; <paramref name="by"/>: quem bateu nele, que responde se ele morrer.</summary>
    private static void Hurt(WorldState world, TickContext ctx, Npc npc, int harm, Npc? by = null)
    {
        if (npc.Health - harm <= AliveNpcIndex.EndangeredHealth)
        {
            if (by is not null && world.CrimeOn)
            {
                Violence.Wound(world, ctx, by, npc, Motive, harm, lethal: true, ctx.OneShot($"crash-death-{npc.Id.Value}-{world.CurrentDate.TotalMilliseconds}"), defense: false);
                return;
            }

            NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, Death);
            return;
        }

        npc.SetHealth(npc.Health - harm);
        PowerCombat.Wounded(world, ctx, npc);
    }

    /// <summary>Quem pouco se importa com a regra e com os outros vai embora sem responder. O corpo do jogador nunca foge sozinho.</summary>
    private static bool Flees(Npc driver) => driver.ControllerId is null && driver.Personality.Conscientiousness + driver.Personality.Altruism < 70;

    /// <summary>O prejuízo de quem foi atingido: a casa de quem bateu paga o que tem; o que falta, ou a fuga, vira mágoa. De quem morreu na hora, recebe a família.</summary>
    private static string Settle(WorldState world, TickContext ctx, Npc driver, Npc? wronged, long due)
    {
        if (wronged is { IsAlive: false }) wronged = Violence.KinOf(world, wronged).Find(k => k.Id != driver.Id && (k.Household is null || k.Household != driver.Household));
        if (wronged is null || wronged.Household is { } same && same == driver.Household) return "nada";
        bool flees = Flees(driver);
        long paid = flees || driver.Household is not { } id || world.FindHousehold(id) is not { } house ? 0 : HomeRepair.Charge(world, house, due);
        if (paid > 0) wronged.CreditWallet(new Money(paid));
        if (paid >= due) return "pagou";
        if (world.CrimeOn) Violence.AddGrudge(world, wronged.Id.Value, driver.Id.Value, "dano", world.CrimeRules!.Violence.AssaultGrudge / 2, ctx.CurrentTick);
        return flees ? "fugiu" : "deve";
    }

    // ---------------- o que há ao lado da rua ----------------

    private static int Far(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    internal static Npc? Walker(WorldState world, Npc driver, CellCoord at)
    {
        Npc? best = null;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.Id != driver.Id && npc is { IsAway: false, Interior: null } && npc.City == driver.City && DailyCar.TripOf(world, npc) is null && !(npc.BodyTask is { } task && HomeHaulTrip.InCar(task)) && Far(PlayerGround.PoseOf(world, npc), at) <= 1
                && PlayerGround.InsideBuilding(world, npc) is null && (best is null || npc.Id.Value < best.Id.Value)) best = npc;
        return best;
    }

    private static Building? Parked(WorldState world, HomeHaul haul, Building own, CellCoord at)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (var car in DailyCar.InCity(world, own.City).Where(c => c.Trip is not { Off: true } trip || DailyCar.Spot(trip, now) is not null)
            .Select(c => (c.Home, Cell: c.Trip is { } trip && DailyCar.Spot(trip, now) is { } moving ? moving : c.Cell)).OrderBy(c => Far(c.Cell, at)).ThenBy(c => c.Home))
            if (car.Home != own.Id.Value && Far(car.Cell, at) <= SwerveCells && world.FindBuilding(new BuildingId(car.Home)) is { } home && Vehicles.Of(haul, home) is not null) return home;
        return null;
    }

    private static PlayerNature.Tree? Tree(WorldState world, CellCoord at) =>
        Around(at).Select(c => PlayerNature.TreeAt(world, c)).FirstOrDefault(t => t is { } tree && PlayerNature.Left(world, tree.Cell, world.CurrentDate.TotalMilliseconds) > 0);

    /// <summary>A parede, ou a cerca do quintal, mais perto: a cerca é da casa, e o dano e o conserto vão na conta dela.</summary>
    private static (Building Of, bool Fence)? Wall(WorldState world, CellCoord at)
    {
        foreach (var cell in Around(at))
        {
            if (PlayerGround.At(world, cell)?.Building is { Position: not null, DamagePm: < 1000 } wall) return (wall, false);
            if (StreetRoutes.YardOwnerAt(world, cell) is { } id && world.FindBuilding(new BuildingId(id)) is { DamagePm: < 1000 } home) return (home, true);
        }

        return null;
    }

    /// <summary>As células em volta, da mais perto para a mais longe, sempre na mesma ordem.</summary>
    private static IEnumerable<CellCoord> Around(CellCoord at)
    {
        for (int r = 0; r <= SwerveCells; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r) yield return new CellCoord(at.X + dx, at.Y + dy);
    }
}
