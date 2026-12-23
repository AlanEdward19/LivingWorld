using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: onde está cada vivo neste passo, montado uma vez para todos os focos (só com fogo aceso).</summary>
internal sealed class FireCrowd(WorldState world)
{
    internal readonly record struct Body(Npc Npc, CellCoord At, long? Inside);

    private List<Body>? _all;

    public List<Body> All
    {
        get
        {
            if (_all is not null) return _all;
            _all = [];
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (CareerWork.IsAway(world, npc)) continue; // fora do mapa
                bool walking = npc.CurrentAction == ActionType.Travel; // já saiu de onde a posição guardada diz
                _all.Add(new Body(npc, PlayerGround.PoseOf(world, npc), walking ? null : PlayerGround.InsideBuilding(world, npc)));
            }

            _all.Sort(static (a, b) => a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
            return _all;
        }
    }

    public void Moved(Npc npc, CellCoord to)
    {
        int i = _all!.FindIndex(b => b.Npc.Id == npc.Id);
        if (i >= 0) _all[i] = new Body(npc, to, null);
    }
}

/// <summary>#210: a gente diante do fogo: quem dorme acorda com a fumaça ou o grito, quem está dentro sai (e leva quem não anda), quem ouve
/// corre com balde, quem ficou se fere ou morre. Quem está nisso fica fora da rotina (<see cref="Fires.Holds"/>) até o fogo acabar.</summary>
internal static class FireCrew
{
    public const string Action = "fire", Fight = "fight", Flee = "flee";

    /// <summary>Quem não pode atender agora: preso noutra cena do corpo ou noutro incêndio, fora do mapa, sob ordem de um jogador.</summary>
    internal static bool Bound(WorldState world, Npc npc) =>
        npc.ControllerId is not null || Fires.Holds(npc) || Fainting.Holds(npc) || CareerWork.IsAway(world, npc) || Visits.Holds(world, npc)
        || HomeHaulTrip.Holds(world, npc) || world.Crime?.CaptivityOf(npc.Id.Value) is not null;

    internal static void React(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, WorldRng rng, long now)
    {
        double heat = fire.HeatPm / 1000.0;
        if (fire.NoticedMs == 0 && Noticed(world, rules, fire, building, crowd, rng, heat)) fire.NoticedMs = now;

        List<CellCoord>? spots = null;
        List<CellCoord> Spots() => spots ??= SpotsAround(world, fire, building);

        if (building is not null) Evacuate(world, ctx, rules, fire, building, crowd, rng, Spots, now);
        Arrive(world, ctx, rules, fire, rng, now);
        if (fire.NoticedMs > 0 && fire.Crew.Count < rules.MaxCrew) Muster(world, ctx, rules, fire, building, crowd, rng, Spots, now);
    }

    private static bool Noticed(WorldState world, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, WorldRng rng, double heat)
    {
        double sight = rules.NoticeCells * (1 + 2 * heat);
        var box = Fires.BoxOf(world, fire);
        foreach (var body in crowd.All)
        {
            bool inside = building is not null && body.Inside == fire.Target;
            if (body.Npc.CurrentAction == ActionType.Sleep)
            {
                if (inside && rng.NextDouble() < Math.Min(1, rules.WakePerStep * (1 + 5 * heat))) return true; // a fumaça o acordou
                continue;
            }

            if (Fainting.Holds(body.Npc)) continue;
            if (inside || Fires.Gap(box, (body.At.X, body.At.Y, body.At.X, body.At.Y)) <= (body.Inside is null ? sight : sight / 4)) return true; // de dentro de outra casa só se vê de perto
        }

        return false;
    }

    // ---------------------------------------------------------------- quem está dentro

    private static void Evacuate(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building building, FireCrowd crowd, WorldRng rng, Func<List<CellCoord>> spots, long now)
    {
        List<Npc>? inside = null;
        foreach (var body in crowd.All)
            if (body.Inside == fire.Target && body.Npc.IsAlive) (inside ??= []).Add(body.Npc);
        if (inside is null) return;

        long hours = ctx.CurrentTick;
        if (fire.NoticedMs > 0)
        {
            bool carrier = fire.Crew.Count > 0;
            foreach (var npc in inside) carrier |= Able(world, npc) && npc.ControllerId is null;
            foreach (var npc in inside)
            {
                bool slept = npc.CurrentAction == ActionType.Sleep;
                if (npc.ControllerId is not null)
                {
                    if (!slept) continue;
                    Fainting.Drop(world, ctx, npc, ctx.CurrentMs); // acorda; sair é decisão do jogador
                    Shaken(world, rules, npc, fire, hours);
                    continue;
                }

                if (!Able(world, npc) && !carrier) continue; // bebê, acamado ou caído sem ninguém que o leve
                Shaken(world, rules, npc, fire, hours);
                Out(world, ctx, rules, fire, npc, crowd, spots, now);
            }
        }

        if (fire.HeatPm < rules.DangerPm) return;
        foreach (var npc in inside)
        {
            if (!npc.IsAlive || PlayerGround.InsideBuilding(world, npc) != building.Id.Value || npc.CurrentAction == ActionType.Travel) continue;
            int harm = rules.HarmMin + (int)(rng.NextDouble() * (rules.HarmMax - rules.HarmMin + 1));
            Hurt(world, ctx, fire, npc, npc.Health - harm);
        }
    }

    private static void Hurt(WorldState world, TickContext ctx, ActiveFire fire, Npc npc, int health)
    {
        if (health > 0) { npc.SetHealth(health); return; }
        fire.Dead++;
        npc.SetHealth(0);
        NpcDeath.Apply(world, ctx, npc, WorldEventKind.Accident, "fogo");
    }

    /// <summary>Anda e entende: não é criança pequena, não está caído nem de cama.</summary>
    private static bool Able(WorldState world, Npc npc) =>
        npc.AgeYears(world.CurrentDate) >= 5 && !Fainting.Holds(npc) && !world.Infections.Any(i => i.Npc == npc.Id && i.Bedridden && i.EndTick > world.CurrentDate.TotalHours);

    private static void Shaken(WorldState world, FireRules rules, Npc npc, ActiveFire fire, long hours)
    {
        if (world.NeedsRules.Psyche.Enabled && npc.AgeYears(world.CurrentDate) >= 3)
            PsycheMechanic.Experience(world, npc, LivingWorld.Domain.Cognition.LifeEventKind.HouseFire, 0, hours, 1.0, rules.Escaped);
    }

    private static void Out(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, FireCrowd crowd, Func<List<CellCoord>> spots, long now)
    {
        bool free = !Bound(world, npc);
        if (free) Fainting.Drop(world, ctx, npc, ctx.CurrentMs);
        npc.ExitBuilding();
        var around = spots();
        var to = around.Count > 0 ? around[(int)(npc.Id.Value % Math.Min(around.Count, 12))] : npc.CurrentLocation;
        npc.SetFine(null);
        npc.MoveTo(to, ctx.CurrentTick);
        crowd.Moved(npc, to);
        if (!free) return; // caído ou de visita: quem o levou o deixou lá fora, a cena dele segue
        bool fights = CanFight(world, rules, npc) && fire.Crew.Count < rules.MaxCrew;
        Hold(npc, fire, ctx.CurrentMs, rules, fights ? Fight : Flee, to);
        if (fights) fire.Crew.Add(new FireHand { Npc = npc.Id.Value, ArrivesMs = now });
    }

    private static void Hold(Npc npc, ActiveFire fire, long now, FireRules rules, string use, CellCoord to)
    {
        long until = now + rules.MaxHoldMinutes * 60_000L;
        npc.SetBodyTask(new BodyTask(Action, now, until) { Use = use, Units = fire.Id, Building = fire.Kind == FireTarget.Building ? fire.Target : 0, CellX = to.X, CellY = to.Y });
        npc.Step(until, 0, now);
    }

    // ---------------------------------------------------------------- quem acode

    internal static bool CanFight(WorldState world, FireRules rules, Npc npc) =>
        npc.AgeYears(world.CurrentDate) is var age && age >= rules.HelperMinAge && age <= rules.HelperMaxAge && npc.Health > 30 && Able(world, npc);

    private static void Muster(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Building? building, FireCrowd crowd, WorldRng rng, Func<List<CellCoord>> spots, long now)
    {
        var box = Fires.BoxOf(world, fire);
        List<(double Far, Npc Npc, CellCoord At, bool Slept)>? near = null;
        foreach (var body in crowd.All)
        {
            double far = Fires.Gap(box, (body.At.X, body.At.Y, body.At.X, body.At.Y));
            bool slept = body.Npc.CurrentAction == ActionType.Sleep;
            if (far > rules.AlarmCells || slept && far > rules.ShoutCells) continue;
            if (!body.Npc.IsAlive || Bound(world, body.Npc) || !CanFight(world, rules, body.Npc)) continue;
            if (slept && rng.NextDouble() >= rules.HearPerStep) continue; // ainda não ouviu
            (near ??= []).Add((far, body.Npc, body.At, slept));
        }

        if (near is null) return;
        near.Sort(static (a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        long clock = ctx.CurrentMs;
        foreach (var (far, npc, at, slept) in near)
        {
            if (fire.Crew.Count >= rules.MaxCrew) return;
            // a vontade é uma por pessoa e por incêndio: quem não quis não é perguntado de novo a cada passo
            bool own = building is not null && (npc.Household is { } h && world.FindHousehold(h)?.Dwelling == building.Id || npc.Employer is { } w && world.FindWorkplace(w)?.Building == building.Id);
            if (!own && ctx.OneShot($"fire-help:{fire.Outbreak}:{npc.Id.Value}").NextDouble() >= 0.3 + 0.7 * npc.Personality.Altruism / 100.0) continue;
            Fainting.Drop(world, ctx, npc, clock);
            npc.ExitBuilding();
            npc.SetFine(null);
            if (npc.CurrentLocation != at) npc.MoveTo(at, ctx.CurrentTick); // quem viajava larga a viagem onde está
            var around = spots();
            var to = around.Count > 0 ? around[(fire.Crew.Count * 5 + 3) % around.Count] : new CellCoord(fire.X, fire.Y);
            long arrives = now + (long)(far * WorldScale.CellMeters * 1.3 / rules.RunMps * 1000) + (slept ? rules.RiseSeconds * 1000L : 0);
            Hold(npc, fire, clock, rules, Fight, to);
            if (at != to)
            {
                npc.SetCurrentActionAtMs(ActionType.Travel, clock);
                npc.SetTravelLeg(to, Math.Max(clock + 1, arrives));
            }

            fire.Crew.Add(new FireHand { Npc = npc.Id.Value, ArrivesMs = arrives });
        }
    }

    private static void Arrive(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, WorldRng rng, long now)
    {
        for (int i = fire.Crew.Count - 1; i >= 0; i--)
        {
            var hand = fire.Crew[i];
            if (world.FindNpc(new NpcId(hand.Npc)) is not { IsAlive: true } npc || !Fires.Holds(npc)) { fire.Crew.RemoveAt(i); continue; }
            if (ctx.CurrentMs >= npc.BodyTask!.UntilMs) { fire.Crew.RemoveAt(i); Free(world, npc); continue; } // exausto: volta à vida dele
            if (now < hand.ArrivesMs) continue;
            if (npc.CurrentAction == ActionType.Travel)
            {
                npc.MoveTo(new CellCoord(npc.BodyTask.CellX, npc.BodyTask.CellY), ctx.CurrentTick);
                npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
            }

            // brasa, telha que cai: queima leve em quem apaga, raramente
            if (rng.NextDouble() < 0.01 * fire.HeatPm / 1000) npc.SetHealth(Math.Max(Math.Min(npc.Health, AliveNpcIndex.EndangeredHealth + 1), npc.Health - 10));
        }
    }

    /// <summary>Quanto de calor (milésimos) a gente tira neste passo: a água da casa primeiro, depois a fonte mais perto a pé, a encanada e a
    /// brigada; sem água, só abafar e abrir aceiro.</summary>
    internal static double Douse(WorldState world, FireRules rules, ActiveFire fire, Building? building, long now)
    {
        long stepMs = rules.StepMinutes * 60_000L;
        double hands = 0; // gente × passo inteiro
        foreach (var hand in fire.Crew) hands += Math.Clamp((now - hand.ArrivesMs) / (double)stepMs, hand.ArrivesMs <= now ? 0.2 : 0, 1);
        if (fire.NoticedMs > 0)
            foreach (var body in world.AliveNpcIndex.Alive) // o corpo de um jogador ao lado do fogo, do lado de fora, também leva balde
                if (body.ControllerId is not null && CanFight(world, rules, body) && body.CurrentAction != ActionType.Sleep && Fires.Gap(world, fire, PlayerGround.PoseOf(world, body)) is > 0 and <= 4) hands++;
        double litres = 0;
        if (rules.Brigade is { } brigade && fire.NoticedMs > 0 && now >= fire.NoticedMs + brigade.ArrivesMinutes * 60_000L) litres += (double)brigade.LitresPerMinute * rules.StepMinutes;
        // o fogo pequeno se alcança inteiro; no telhado em chamas quase toda a água se perde no caminho
        double grip = rules.HeatPmPerLitre * 0.3 / (0.1 + fire.HeatPm / 1000.0);
        if (hands <= 0) return litres * grip;

        double seconds = rules.StepMinutes * 60;
        litres += hands * rules.PipedLitresPerMinute * rules.StepMinutes;
        double busy = 0; // parte do passo gasta com a água de casa
        double fromHome = hands * rules.BucketLitres * seconds / (rules.FillSeconds + 10);
        if (building is not null && FromStock(world, rules, building, fromHome) is var used and > 0)
        {
            litres += used;
            busy = used / fromHome;
        }

        if (busy < 1 && NaturalWaterSystem.NearestWater(world, new CellCoord(fire.X, fire.Y), rules.WaterCells) is { } spring)
        {
            double metres = Fires.Gap(world, fire, spring.Cell) * WorldScale.CellMeters * 1.3;
            litres += (1 - busy) * hands * rules.BucketLitres * seconds / (2 * metres / rules.RunMps + rules.FillSeconds) * WeatherNow.SpringYield(world, spring.Cell);
        }

        return litres * grip + hands * rules.BeatPm;
    }

    private static double FromStock(WorldState world, FireRules rules, Building building, double wanted)
    {
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        double got = 0;
        foreach (var household in world.Households)
        {
            if (household.Dwelling != building.Id || got >= wanted) continue;
            long units = Math.Min(household.Stock.GetValueOrDefault(water), (long)Math.Ceiling((wanted - got) / rules.LitresPerStockUnit));
            if (units <= 0 || !household.Withdraw(water, units).IsSuccess) continue;
            world.RecordResourceConsumed(water, units);
            got += units * rules.LitresPerStockUnit;
        }

        return Math.Min(got, wanted);
    }

    // ---------------------------------------------------------------- o fim

    /// <summary>Solta quem apagava ou esperava este foco. Devolve quantos de fora da casa ajudaram.</summary>
    internal static int Release(WorldState world, ActiveFire fire, long now)
    {
        int helpers = 0;
        foreach (var hand in fire.Crew)
            if (hand.ArrivesMs <= now) helpers++;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (Fires.Holds(npc) && npc.BodyTask!.Units == fire.Id) Free(world, npc);
        return helpers;
    }

    internal static void ReleaseAll(WorldState world)
    {
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (Fires.Holds(npc)) Free(world, npc);
    }

    private static void Free(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.CurrentAction == ActionType.Travel)
        {
            var at = PlayerGround.PoseOf(world, npc); // ia a caminho: para onde chegou
            npc.MoveTo(at, world.CurrentDate.TotalHours);
            npc.SetCurrentActionAtMs(ActionType.Idle, now);
        }

        npc.SetBodyTask(null);
        npc.Step(now, 0, now);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, world.FineTime ? now + 1 : (world.CurrentDate.TotalHours + 1) * WorldMillis.PerHour);
    }

    /// <summary>As células livres em volta do foco, da mais perto da porta (ou do canto) para a mais longe.</summary>
    private static List<CellCoord> SpotsAround(WorldState world, ActiveFire fire, Building? building)
    {
        var box = Fires.BoxOf(world, fire);
        var door = building is not null && PlayerGround.DoorOf(building) is { } d ? d.Doorstep : new CellCoord(fire.X, fire.Y);
        var spots = new List<(int Far, CellCoord Cell)>();
        for (int y = box.Y0 - 3; y <= box.Y1 + 3; y++)
            for (int x = box.X0 - 3; x <= box.X1 + 3; x++)
            {
                if (x >= box.X0 - 1 && x <= box.X1 + 1 && y >= box.Y0 - 1 && y <= box.Y1 + 1) continue;
                var cell = new CellCoord(x, y);
                if (!world.Map.TryGetCell(cell, out var ground) || ground.HasWater || BuildingGroundIndex.Covering(world, cell) is not null) continue;
                spots.Add((Math.Abs(x - door.X) + Math.Abs(y - door.Y), cell));
            }

        spots.Sort(static (a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.Cell.Y != b.Cell.Y ? a.Cell.Y.CompareTo(b.Cell.Y) : a.Cell.X.CompareTo(b.Cell.X));
        return spots.ConvertAll(static s => s.Cell);
    }

    /// <summary>O corpo diante do fogo, para o cliente: apagando ou esperando do lado de fora.</summary>
    internal static BodyView? ViewOf(Npc npc) => npc.CurrentAction != ActionType.Travel && npc.BodyTask is { Action: Action } task // correndo para lá, é quem viaja
        ? new BodyView(task.Use == Fight ? "firefighting" : "fleeing", task.Use == Fight ? "Apagando o incêndio" : "Fugindo do fogo", task.Use == Fight ? "douse" : "watch", null) : null;
}
