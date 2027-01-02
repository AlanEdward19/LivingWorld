using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1369: erguer um carro parado, levá-lo sobre a cabeça e arremessá-lo. O músculo e a força do poder dizem quem consegue; o peso tira velocidade; o arremesso segue o peso, a força e a gravidade
/// daqui, e fere ou derruba quem está onde ele cai (<see cref="Impacts.Rammed"/>) e o prédio em que bate (<see cref="StructureDamage"/>). Vale igual para quem é jogado e para quem não é.</summary>
public static class CarLift
{
    public const string Kind = "car", LiftVerb = "lift", PutVerb = "putdown", ThrowVerb = "throw";

    /// <summary>O evento que confere, a cada segundo de mundo, quem ergue um carro.</summary>
    internal const string BeatEvent = "car-arms";

    /// <summary>Quantos quilos cada quilo de músculo ergue do chão, com as pernas e as costas: o recorde humano fica perto disto.</summary>
    private const double KgPerMuscleKg = 5;

    /// <summary>O carro sem peso no dado: quilos por metro cúbico da pegada dele.</summary>
    private const double KgPerCubicM = 105;

    /// <summary>De que altura (m) ele sai das mãos, por quantos metros elas o empurram, e a altura de quem é atingido.</summary>
    private const double HandsM = 2.2, PushM = 1.2, BodyM = 1.8;

    /// <summary>Quanto estrago faz no prédio cada quilojoule da batida.</summary>
    private const double DamagePerKj = 1;

    /// <summary>Do meio do carro ao corpo: a metade da lataria e um passo.</summary>
    private const int ReachCells = 3;

    /// <summary>O peso (kg) do carro das casas, ou nulo num mundo sem carro.</summary>
    internal static double? CarKg(WorldState world) =>
        DailyCar.RulesOf(world) is null || HomeFreight.HaulOf(world) is not { } haul || HomeFreight.VehicleOf(haul) is not { SizeM: { Count: >= 2 } size } car ? null
            : car.MassKg ?? size[0] * size[1] * (size.Count > 2 ? size[2] : 1.5) * KgPerCubicM;

    /// <summary>O peso (kg) que ele ergue sobre a cabeça.</summary>
    internal static double MostKg(WorldState world, Npc npc) => npc.MuscleMass * KgPerMuscleKg * AttributeMechanic.StrengthMultiplier(world, npc) * AttributeMechanic.LiftMultiplier(world, npc);

    /// <summary>Quem está com o carro desta casa nas mãos, ou nulo.</summary>
    internal static Npc? HolderOf(WorldState world, Building home) => home.Edit?.Car?.By is { } by ? world.FindNpc(new NpcId(by)) : null;

    /// <summary>Onde o carro largado está: com quem o leva, ou onde ficou.</summary>
    internal static CellCoord CellOf(WorldState world, CarSpot car) =>
        car.By is { } by && world.FindNpc(new NpcId(by)) is { } npc ? PlayerGround.PoseOf(world, npc) : new CellCoord(car.X, car.Y);

    /// <summary>A casa cujo carro esta pessoa tem nas mãos, ou nulo. Só procura por quem tem poder manifesto: sem ele ninguém ergue um carro.</summary>
    internal static Building? HomeOfHeld(WorldState world, Npc npc)
    {
        return !world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is null ? null : Held(world, npc);
    }

    /// <summary>O mesmo sem perguntar do poder: quem o perdeu com o carro no alto ainda o tem nas mãos, até ele cair.</summary>
    private static Building? Held(WorldState world, Npc npc)
    {
        foreach (var home in world.Buildings) if (home.Edit?.Car?.By == npc.Id.Value) return home;
        return null;
    }

    /// <summary>Quanto da velocidade sobra com o carro nas mãos (1 = tudo).</summary>
    internal static double Share(WorldState world, Npc npc) => HomeOfHeld(world, npc) is not null && CarKg(world) is { } kg ? 1 - 0.5 * Math.Min(1, kg / Math.Max(1, MostKg(world, npc))) : 1;

    private static bool Strong(WorldState world, Npc npc) => CarKg(world) is { } kg && MostKg(world, npc) >= kg;

    internal static void Offers(WorldState world, Npc npc, CellCoord at, BuildingId? inside, List<InteractionOffer> offers)
    {
        if (!world.FineTime || !world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true }) return;
        if (HomeOfHeld(world, npc) is { } held)
        {
            offers.Insert(0, Of(held, at, [new(ThrowVerb, "Arremessar o carro", 0, null, false), new(PutVerb, "Pôr o carro no chão", 0, null, false)]));
            return;
        }
        if (inside is not null || npc.Arms is not null || npc.CarriedBy is not null || !Strong(world, npc) || PowerMobility.Aloft(world, npc)) return;
        foreach (var (id, cell, _, _, trip) in DailyCar.InCity(world, npc.City))
            if ((trip is null || trip.Lost && !trip.Off) && Math.Max(Math.Abs(cell.X - at.X), Math.Abs(cell.Y - at.Y)) <= ReachCells && world.FindBuilding(new BuildingId(id)) is { } home && HolderOf(world, home) is null)
            {
                offers.Add(Of(home, cell, [new(LiftVerb, "Erguer o carro", 0, null, false)]));
                return;
            }
    }

    private static InteractionOffer Of(Building home, CellCoord at, IReadOnlyList<OfferUse> uses) =>
        new(Kind, home.Id.Value, "Carro", [.. uses.Select(u => u.Id)], at.X, at.Y, []) { Uses = uses };

    /// <param name="degrees">Para onde arremessa: 0 é o norte, 90 o leste; nulo: para onde o corpo ia.</param>
    internal static Result<Unit> Apply(WorldState world, TickContext ctx, Npc npc, long id, string verb, int? degrees)
    {
        if (Impacts.Refusal(world, npc) is { } down) return Result<Unit>.Fail(down);
        if (world.FindBuilding(new BuildingId(id)) is not { } home) return Result<Unit>.Fail($"{PlayerCommands.NotFound} interact: carro {id}");
        if (verb == LiftVerb)
        {
            var from = HomeFreight.CarCell(world, home);
            var edit = home.Edit ??= new HomeEdit();
            edit.Trip = null; // o que alguém deixou parado na rua: a ida acabou
            edit.Car = new CarSpot(from.X, from.Y, By: npc.Id.Value);
            world.CarsStray = null; // #1426: nas mãos de alguém, já não está largado na rua
            HomeFreight.Touched(world, home);
            Showed(world, ctx, npc);
            Next(ctx, npc);
        }
        else if (verb == PutVerb) Drop(world, ctx, npc);
        else Throw(world, ctx, npc, home, degrees);
        return Result<Unit>.Ok(Unit.Value);
    }

    private static void Next(TickContext ctx, Npc npc) => ctx.ScheduleEventAtMs(ctx.CurrentMs + WorldMillis.PerSecond, ImpactSystem.SystemName, $"{BeatEvent}|{npc.Id.Value}");

    /// <summary>Um segundo depois: morreu, entrou num prédio ou perdeu a força (o caco, a luz de outro sol): o carro cai.</summary>
    internal static void Beat(WorldState world, TickContext ctx, string payload)
    {
        if (!long.TryParse(payload.AsSpan(BeatEvent.Length + 1), out long id) || world.FindNpc(new NpcId(id)) is not { } npc || Held(world, npc) is null) return;
        if (!npc.IsAlive || !Strong(world, npc) || PlayerGround.InsideBuilding(world, npc) is not null) Drop(world, ctx, npc);
        else Next(ctx, npc);
    }

    /// <summary>O carro sai das mãos ali mesmo: no chão, ele o pousa; do alto, cai.</summary>
    internal static void Drop(WorldState world, TickContext ctx, Npc npc)
    {
        if (Held(world, npc) is not { } home) return;
        double high = PowerMobility.HeightM(world, npc);
        var at = PlayerGround.PoseOf(world, npc);
        Rest(world, ctx, npc, home, at, high > 1 ? Math.Sqrt(2 * Gravity(world) * high) : 0, 0, 0);
    }

    private static double Gravity(WorldState world) => 9.81 * Math.Max(0.05, PowerBody.EnvironmentOf(world).GravityG);

    /// <summary>A velocidade (m/s) com que ele sai das mãos: o que a força empurra, além do peso.</summary>
    internal static double ThrowMps(double mostKg, double carKg) => Math.Sqrt(2 * PushM * 9.81 * mostKg / Math.Max(1, carKg));

    private static void Throw(WorldState world, TickContext ctx, Npc npc, Building home, int? degrees)
    {
        double kg = CarKg(world) ?? 1200, g = Gravity(world), mps = ThrowMps(MostKg(world, npc), kg);
        var (ux, uy) = degrees is { } turn ? (DeterministicMath.SinTurns(turn / 360.0), -DeterministicMath.CosTurns(turn / 360.0))
            : npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) ? ((double)pose.HeadingX, (double)pose.HeadingY) : (0.0, 1.0);
        double size = Math.Sqrt(ux * ux + uy * uy);
        (ux, uy) = (ux / size, uy / size);
        double flat = mps * Math.Sqrt(0.5), high = HandsM + PowerMobility.HeightM(world, npc);
        double seconds = (flat + Math.Sqrt(flat * flat + 2 * g * high)) / g, cellM = Math.Max(0.1, world.Players.CellM), meters = flat * seconds;
        var (x, y) = PlayerCombat.Where(world, npc);
        var last = new CellCoord((int)Math.Floor(x), (int)Math.Floor(y));
        for (double gone = 0.25; gone * cellM <= meters; gone += 0.25)
        {
            var cell = new CellCoord((int)Math.Floor(x + ux * gone), (int)Math.Floor(y + uy * gone));
            if (cell == last) continue;
            if (!world.Map.TryGetCell(cell, out _)) break;
            double t = gone * cellM / flat, above = high + flat * t - g * t * t / 2;
            if (BuildingGroundIndex.Covering(world, cell) is { } wall && PowerMobility.HeightM(wall) > above)
            {
                StructureDamage.Strike(world, ctx, npc, wall, kg * mps * mps / 2000 * DamagePerKj);
                break;
            }
            last = cell;
        }
        Showed(world, ctx, npc);
        Rest(world, ctx, npc, home, last, Math.Sqrt(mps * mps + 2 * g * high), ux, uy);
    }

    /// <summary>O carro para em <paramref name="at"/>: quem está ali é atingido, e a rua ouve.</summary>
    private static void Rest(WorldState world, TickContext ctx, Npc npc, Building home, CellCoord at, double mps, double ux, double uy)
    {
        home.Edit!.Car = HomeFreight.FrontOf(world, home)?.Park == at ? null : CarBays.SpotAt(world, home, at);
        world.CarsStray = null;
        HomeFreight.Touched(world, home);
        Noise.Outside(world, ctx, home, at, npc.Id.Value, Noise.EventCar, world.CurrentDate.TotalMilliseconds);
        if (mps <= 0 || CarKg(world) is not { } kg) return;
        var under = world.AliveNpcIndex.Alive.Where(o => o.Id != npc.Id && o.City == npc.City && o.Interior is null && PlayerGround.PoseOf(world, o) is var there
            && Math.Max(Math.Abs(there.X - at.X), Math.Abs(there.Y - at.Y)) <= 1 && PowerMobility.HeightM(world, o) < BodyM).OrderBy(o => o.Id.Value).ToList();
        foreach (var hit in under) Impacts.Rammed(world, ctx, hit, ux, uy, kg, mps, HighSpeed.Crash, npc);
    }

    /// <summary>Quem vê alguém com um carro nas mãos vê o poder que lhe dá a força.</summary>
    private static void Showed(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { IsManifested: true } carrier) return;
        foreach (string id in carrier.PowerIds)
            if (PowerEffects.Find(world, id) is { Manifestations.Count: > 0 } power && power.Effects.Any(e => AttributeMechanic.Lift.TryParse(e, out _) || AttributeMechanic.Strength.TryParse(e, out _) || NativeBodyMechanic.Native.TryParse(e, out _)))
            {
                PowerWitness.Shown(world, ctx, npc, power);
                return;
            }
    }
}
