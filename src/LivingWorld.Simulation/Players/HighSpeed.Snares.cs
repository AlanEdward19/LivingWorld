using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #1361: quem sofreu na mão de alguém que corre por poder, e sabe disso, arma o chão contra ele: a corda esticada, a gordura da cozinha, a água que congela, a areia: com o que tem em casa, e indo até lá. Quem anda passa por cima; só
// a velocidade cai, seja de quem for.
public static partial class HighSpeed
{
    internal const string Snared = "corda", ArmEvent = "snare";
    internal const int SnareDays = 3;
    private const int ArmingHour = 20, ReachCells = 3, RingCells = 4, HelpCells = 12, SeenCells = 14, WalkCells = 60;
    private const double IceGrip = 0.15, GreaseGrip = 0.2, SandGrip = 0.4;
    private const double DaySightM = 10, NightSightM = 3; // de que distância se vê uma corda no chão

    private static readonly LifeEventKind[] Grievances = [LifeEventKind.Violence, LifeEventKind.Robbed, LifeEventKind.KinMurdered, LifeEventKind.SexualAssault, LifeEventKind.Kidnapped, LifeEventKind.KinAssaulted];

    /// <summary>Uma vez por dia, ao anoitecer: o que venceu some, e quem tem conta a acertar com quem corre vai armar o que tem à mão.</summary>
    internal static void ArmSnares(WorldState world, TickContext ctx)
    {
        if (world.Players.Fast is not { RampS: > 0 } || ctx.CurrentTick % world.Calendar.HoursPerDay != ArmingHour) return;
        if (world.Snares is { } old && old.Snares.Any(s => s.UntilTick <= ctx.CurrentTick)) world.SetSnares(old.Snares.Where(s => s.UntilTick > ctx.CurrentTick).ToList());
        SnareNews.Forget(world, ctx.CurrentTick);
        HashSet<long>? busy = null;
        foreach (var (_, runner) in world.LivingCarriers().ToList())
        {
            if (!runner.IsAlive || !WholeSprint(world, runner)) continue;
            foreach (var npc in world.AliveNpcIndex.Alive.ToList())
                if (npc.Id != runner.Id && busy?.Contains(npc.Id.Value) != true && npc.Psyche?.Memories is { Count: > 0 } lived && Plans(world, npc, runner, lived) && Arm(world, ctx, npc, runner, lived))
                    (busy ??= []).Add(npc.Id.Value);
        }
    }

    /// <summary>Sabe que é ele quem corre, tem do que se vingar ou se proteger, e é de planejar?</summary>
    private static bool Plans(WorldState world, Npc npc, Npc runner, IReadOnlyList<EpisodicMemory> lived)
    {
        bool saw = false, hurt = false;
        for (int i = 0; i < lived.Count; i++)
        {
            if (lived[i].Other != runner.Id.Value) continue;
            saw |= lived[i].Kind == LifeEventKind.SawPower;
            hurt |= Grievances.Contains(lived[i].Kind) && (runner.Id.Value != 0 || lived[i].Kind != LifeEventKind.Robbed || world.Crime?.GrudgeOf(npc.Id.Value, 0) is not null); // o furto sem suspeito também se guarda com 0
        }
        return saw && npc.City == runner.City && npc.Personality.Conscientiousness >= 40 && npc.AgeYears(world.CurrentDate) >= 14 && Able(world, npc)
            && world.Snares?.Snares.Any(s => s.By == npc.Id.Value) != true && (hurt || FriendsSnare(world, npc, runner) is not null);
    }

    /// <summary>Dono de si, são, solto e desocupado: quem está preso, levado por alguém, de cama ou conduzido por um jogador não arma nada.</summary>
    private static bool Able(WorldState world, Npc npc) =>
        npc.IsAlive && npc.CarriedBy is null && npc.Arms is null && npc.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && npc.Health >= SoundHealth && !Impacts.Down(world, npc)
        && !world.IsHeld(npc.Id) && !world.IsTakenAway(npc.Id) && !SickBehavior.IsBedridden(world, npc.Id) && PassageWitnesses.Unbound(world, npc);

    /// <summary>O que alguém em quem ele confia armou contra o mesmo homem, e que ele vê dali ou sabe por morar com quem armou: ele ajuda a fechar o lugar.</summary>
    private static Snare? FriendsSnare(WorldState world, Npc npc, Npc runner)
    {
        if (world.Snares is not { } all) return null;
        var here = PlayerGround.PoseOf(world, npc);
        foreach (var snare in all.Snares)
        {
            if (snare.Against != runner.Id.Value || snare.By == npc.Id.Value || Math.Max(Math.Abs(here.X - snare.X), Math.Abs(here.Y - snare.Y)) > HelpCells
                || world.FindNpc(new NpcId(snare.By)) is not { IsAlive: true } friend) continue;
            if (friend.Household is { } home && home == npc.Household) return snare;
            if (world.Relationships.TryGetValue(new RelationshipKey(npc.Id, friend.Id), out var tie) && tie.Affection >= 25 && tie.Trust >= 25
                && PowerWitness.SeesGround(world, npc, new CellCoord(snare.X, snare.Y))) return snare;
        }
        return null;
    }

    /// <summary>O cerco: o primeiro lado ainda aberto em volta da armadilha do amigo, na rua, aonde ele consegue ir.</summary>
    private static CellCoord? OpenSide(WorldState world, Npc npc, Snare first)
    {
        foreach (var (dx, dy) in ((int, int)[])[(RingCells, 0), (-RingCells, 0), (0, RingCells), (0, -RingCells)])
        {
            var side = new CellCoord(first.X + dx, first.Y + dy);
            if (Street(world, side) && !world.Snares!.Snares.Any(s => Covers(s, side)) && Reaches(world, npc, side)) return side;
        }
        return null;
    }

    private static bool Street(WorldState world, CellCoord cell) => PlayerGround.At(world, cell) is null && world.Map.TryGetCell(cell, out var ground) && !ground.HasWater;

    /// <summary>De onde ele sai a pé: o chão em que está ou, dentro de um prédio, a soleira.</summary>
    private static CellCoord Leaves(WorldState world, Npc npc) =>
        PlayerGround.InsideBuilding(world, npc) is { } inside && world.FindBuilding(new BuildingId(inside)) is { } house && PlayerGround.DoorOf(house) is { } door ? door.Doorstep : PlayerGround.PoseOf(world, npc);

    /// <summary>Há caminho a pé até ali, e curto? Uma parede no meio é volta a dar, não atalho.</summary>
    private static bool Reaches(WorldState world, Npc npc, CellCoord to)
    {
        var from = Leaves(world, npc);
        return from == to || PlayerWalk.Route(world, npc, 0, from, to, c => PlayerGround.At(world, c), null, WalkCells) is not null;
    }

    /// <summary>Onde ele já o viu passar, ali perto; senão, a própria porta. Escolhe o que tem com que armar, sai e vai até lá a pé.</summary>
    /// <returns>Se foi.</returns>
    private static bool Arm(WorldState world, TickContext ctx, Npc npc, Npc runner, IReadOnlyList<EpisodicMemory> lived)
    {
        var here = PlayerGround.PoseOf(world, npc);
        CellCoord? spot = FriendsSnare(world, npc, runner) is { } first ? OpenSide(world, npc, first) : null;
        for (int i = lived.Count - 1; i >= 0 && spot is null; i--)
            if (lived[i].Other == runner.Id.Value && lived[i].Place is { } passed && Near(here, passed) && Street(world, passed) && Reaches(world, npc, passed)) spot = passed;
        if (spot is null && npc.Household is { } id && world.FindHousehold(id)?.Dwelling is { } home && PlayerGround.InsideBuilding(world, npc) == home.Value
            && world.FindBuilding(home) is { } house && PlayerGround.DoorOf(house) is { } door && Street(world, door.Doorstep)) spot = door.Doorstep;
        if (spot is not { } at) return false;
        foreach (string kind in Ideas(world, ctx, npc, at))
        {
            if (Source(world, npc, kind, at) is not (true, var via) || via is { } fetch && !Reaches(world, npc, fetch)) continue;
            if (!world.FineTime) return Place(world, ctx, npc, runner, at, kind);
            var leaves = Leaves(world, npc);
            if (npc.Interior is not null) npc.ExitBuilding();
            npc.SetFine(null);
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            if (npc.CurrentLocation != leaves) npc.MoveTo(leaves, ctx.CurrentTick);
            long now = world.CurrentDate.TotalMilliseconds;
            Next(world, ctx, npc, now, runner.Id.Value, at, kind, via, now + StepMs(world));
            return true;
        }
        return false;
    }

    // --- o material e a ida ---

    private const string Rope = "rope", Grease = "grease", Ice = "ice", Sand = "sand";

    private static double? GripOf(string kind) => kind switch { Ice => IceGrip, Grease => GreaseGrip, Sand => SandGrip, _ => null };

    private static string KindOf(double? grip) => grip switch { null => Rope, IceGrip => Ice, GreaseGrip => Grease, _ => Sand };

    /// <summary>O que lhe ocorre usar, na ordem: a água quando gela, a corda para quem tem ideias, a gordura, a areia.</summary>
    private static IEnumerable<string> Ideas(WorldState world, TickContext ctx, Npc npc, CellCoord at)
    {
        if (WeatherNow.TemperatureAt(world, at, ctx.CurrentTick) < 0) yield return Ice;
        if (npc.Personality.Openness >= 50) yield return Rope;
        yield return Grease;
        yield return Sand;
    }

    /// <summary>Tem com que fazer? E onde o apanha antes de ir; nulo = já está com ele, ou ali mesmo.</summary>
    private static (bool Has, CellCoord? Via) Source(WorldState world, Npc npc, string kind, CellCoord at)
    {
        if (kind == Sand) return Loose(world, at) ? (true, null) : Nearest(world, at, c => Loose(world, c)) is { } dug ? (true, dug) : (false, null);
        if (kind != Rope && world.Invention?.CarriedQuantity(npc.Id.Value, Good(world, kind).Id) > 0) return (true, null);
        var house = npc.Household is { } id ? world.FindHousehold(id) : null;
        CellCoord? door = house?.Dwelling is { } home && world.FindBuilding(home) is { } built && PlayerGround.DoorOf(built) is { } step ? step.Doorstep : null;
        if (door is not null && (kind == Rope ? Spare(npc) is not null : house!.Stock.GetValueOrDefault(Good(world, kind)) > (kind == Grease ? 2 * house.Members.Count : 0)))
            return (true, PlayerGround.InsideBuilding(world, npc) == house!.Dwelling!.Value.Value ? null : door);
        return kind == Ice && Nearest(world, at, c => Street(world, c) && Beside(world, c)) is { } shore ? (true, shore) : (false, null);
    }

    /// <summary>A gordura sai da comida da casa; a água, da que ela guarda.</summary>
    private static ResourceType Good(WorldState world, string kind) => new(kind == Ice ? world.EconomyRules.WaterResourceId : world.EconomyRules.FoodResourceId);

    /// <summary>A peça mais gasta do armário, se não faz falta: rasgada em tiras e amarrada, é a corda.</summary>
    private static Garment? Spare(Npc npc)
    {
        if (npc.Wardrobe is not { Items.Count: > 2 } wardrobe) return null;
        Garment? worst = null;
        foreach (var piece in wardrobe.Items)
            if (piece.Place == GarmentPlace.Closet && piece.Id != wardrobe.Worn && piece.Id != wardrobe.Over && (worst is null || piece.Condition < worst.Condition)) worst = piece;
        return worst;
    }

    private static bool Loose(WorldState world, CellCoord cell) => Street(world, cell) && !Paved(world, cell);

    private static bool Beside(WorldState world, CellCoord cell)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (world.Map.TryGetCell(new CellCoord(cell.X + dx, cell.Y + dy), out var ground) && ground.HasWater) return true;
        return false;
    }

    private static CellCoord? Nearest(WorldState world, CellCoord at, Func<CellCoord, bool> fits)
    {
        for (int ring = 1; ring <= HelpCells; ring++)
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx += Math.Abs(dy) == ring ? 1 : 2 * ring)
                    if (new CellCoord(at.X + dx, at.Y + dy) is var cell && fits(cell)) return cell;
        return null;
    }

    /// <summary>Gasta o material; falso se já não o tem.</summary>
    private static bool Spend(WorldState world, Npc npc, string kind, CellCoord at)
    {
        if (kind == Sand) return true;
        if (kind == Rope)
        {
            if (Spare(npc) is not { } torn) return false;
            npc.SetWardrobe(npc.Wardrobe! with { Items = [.. npc.Wardrobe.Items.Where(g => g.Id != torn.Id)] });
            return true;
        }
        var good = Good(world, kind);
        if (world.Invention?.CarriedQuantity(npc.Id.Value, good.Id) > 0) world.Invention.Carry(npc.Id.Value, good.Id, -1);
        else if (npc.Household is not { } id || world.FindHousehold(id)?.Withdraw(good, 1).IsSuccess != true) return kind == Ice && Nearest(world, at, c => Beside(world, c)) is not null; // do rio
        world.RecordResourceConsumed(good, 1);
        return true;
    }

    private static long StepMs(WorldState world) => Math.Max(200, (long)(Math.Max(0.1, world.Players.CellM) / Math.Max(0.3, world.Players.WalkMps) * 1000));

    private static void Next(WorldState world, TickContext ctx, Npc npc, long started, long against, CellCoord at, string kind, CellCoord? via, long atMs)
    {
        world.ReplaceNpcWakeAtMs(npc.Id.Value, atMs + 10 * WorldMillis.PerSecond); // está ocupado: não decide outra coisa
        ctx.ScheduleEventAtMs(atMs, ImpactSystem.SystemName, $"{ArmEvent}|{npc.Id.Value}|{started}|{against}|{at.X}|{at.Y}|{kind}{(via is { } from ? $"|{from.X}|{from.Y}" : "")}");
    }

    /// <summary>Um passo da ida: primeiro ao material, depois ao lugar. Chegou: arma.</summary>
    internal static void ArmStep(WorldState world, TickContext ctx, Npc npc, long started, string[] rest, long now)
    {
        if (rest is not [var against, var x, var y, var kind, .. var from] || world.FindNpc(new NpcId(long.Parse(against, CultureInfo.InvariantCulture))) is not { IsAlive: true } runner) return;
        if (!Able(world, npc) || npc.Interior is not null)
        {
            PlayerCommands.WakeNow(world, npc);
            return;
        }
        var at = new CellCoord(int.Parse(x, CultureInfo.InvariantCulture), int.Parse(y, CultureInfo.InvariantCulture));
        CellCoord? via = from is [var vx, var vy] ? new CellCoord(int.Parse(vx, CultureInfo.InvariantCulture), int.Parse(vy, CultureInfo.InvariantCulture)) : null;
        long foot = StepMs(world);
        var hopped = Hop(world, ctx, npc, via ?? at, now - foot, foot);
        if (!npc.IsAlive) return;
        if (!hopped.Arrived || via is not null)
        {
            Next(world, ctx, npc, started, runner.Id.Value, at, kind, hopped.Arrived ? null : via, now + hopped.NextMs);
            return;
        }
        Place(world, ctx, npc, runner, at, kind);
        PlayerCommands.WakeNow(world, npc);
    }

    private static bool Place(WorldState world, TickContext ctx, Npc npc, Npc runner, CellCoord at, string kind)
    {
        if (world.Snares?.Snares.Any(s => Covers(s, at)) == true || !Spend(world, npc, kind, at)) return false;
        var seers = PowerWitness.Watching(world, npc);
        seers.RemoveAll(n => n.Id == npc.Id);
        var snare = new Snare(at.X, at.Y, npc.Id.Value, runner.Id.Value, ctx.CurrentTick + SnareDays * world.Calendar.HoursPerDay, GripOf(kind)) { Seen = seers.Exists(n => n.Id == runner.Id) };
        world.SetSnares([.. world.Snares?.Snares ?? [], snare]);
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, $"{npc.Name} {kind switch { Rope => "esticou uma corda", Ice => "jogou água no chão para congelar", Grease => "espalhou gordura no chão", _ => "espalhou areia no chão" }} à espera de {runner.Name}",
            60, ctx.CurrentTick, [runner.Id], at, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger, runner.Id);
        if (seers.Count == 0) return true;
        ctx.LogEvent(WorldEventKind.SnareSet, $"{npc.Id.Value}|{at.X}|{at.Y}|{kind}", ImpactSystem.SystemName);
        if (Gossip.LearnSight(world, WorldEventKind.SnareSet, seers.ConvertAll(n => (n, npc.Id.Value))) is { } news) world.SetSnares(world.Snares!.Snares.Select(s => s == snare ? s with { News = news } : s).ToList());
        return true;
    }

    // --- quem cai nela ---

    /// <summary>O mundo sabe de quem é a armadilha; ele só sabe se viu armarem, se lhe contaram, ou se quem armou está ali ao lado, à vista.</summary>
    private static bool KnowsWhose(WorldState world, Npc npc, Snare snare, Npc by) =>
        snare.Seen && snare.Against == npc.Id.Value || Gossip.NameIn(npc, WorldEventKind.SnareSet) == by.Id.Value
        || PlayerGround.PoseOf(world, by) is var stands && Math.Max(Math.Abs(stands.X - snare.X), Math.Abs(stands.Y - snare.Y)) <= ReachCells && PowerWitness.InView(world, npc, by);

    /// <summary>Quem espalhou o que há neste chão, e se ele não sabe; ninguém, se o chão é só o chão.</summary>
    private static (Npc? By, bool Unseen, long? News) WhoLaid(WorldState world, Npc npc)
    {
        if (world.Snares is not { } all) return (null, false, null);
        var cell = PlayerGround.PoseOf(world, npc);
        Snare? worst = null;
        foreach (var snare in all.Snares)
            if (snare.Grip is { } left && Covers(snare, cell) && (worst is null || left < worst.Grip)) worst = snare;
        return worst is not null && worst.By != npc.Id.Value && world.FindNpc(new NpcId(worst.By)) is { IsAlive: true } by ? (by, !KnowsWhose(world, npc, worst, by), worst.News) : (null, false, null);
    }

    /// <summary>As armadilhas que se veem dali, na rua; nulo = nenhuma.</summary>
    public static IReadOnlyList<SnareView>? SnaresNear(WorldState world, Npc npc)
    {
        if (world.Snares is not { } all || PlayerGround.InsideBuilding(world, npc) is not null) return null;
        var at = PlayerGround.PoseOf(world, npc);
        var near = all.Snares.Where(s => Math.Max(Math.Abs(s.X - at.X), Math.Abs(s.Y - at.Y)) <= SeenCells)
            .Select(s => new SnareView(s.X, s.Y, KindOf(s.Grip))).ToList();
        return near.Count > 0 ? near : null;
    }

    private static bool Near(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= HelpCells;

    private static bool Covers(Snare snare, CellCoord cell) => Math.Abs(snare.X - cell.X) <= 1 && Math.Abs(snare.Y - cell.Y) <= 1;

    /// <summary>A aderência que alguém deixou neste chão; 1 = ninguém mexeu nele.</summary>
    private static double SnareGrip(WorldState world, CellCoord cell)
    {
        double grip = 1;
        if (world.Snares is { } all)
            foreach (var snare in all.Snares)
                if (snare.Grip is { } left && left < grip && Covers(snare, cell)) grip = left;
        return grip;
    }

    /// <summary>A corda esticada nesta célula em que ele tropeça a esta velocidade, ou nula: quem a vê a tempo passa por cima, e quem reage depressa a vê mais cedo.</summary>
    private static Snare? RopeAt(WorldState world, Npc npc, CellCoord cell, double mps)
    {
        if (world.Snares is not { } all) return null;
        foreach (var snare in all.Snares)
            if (snare.Grip is null && snare.By != npc.Id.Value && !(snare.Seen && snare.Against == npc.Id.Value) && Covers(snare, cell))
                return (PowerSun.IsNight(world, world.CurrentDate.TotalMilliseconds) && !LivingWorld.Simulation.Extraordinary.Study.SpellActs.Lit(world, npc) ? NightSightM : DaySightM) / mps * Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc)) >= DodgeS ? null : snare;
        return null;
    }

    /// <summary>Correu de um ponto a outro (em milésimos de célula): se havia uma corda no meio, ela o derruba. Quem a esticou responde pelo tombo.</summary>
    /// <returns>Se caiu.</returns>
    internal static bool Trips(WorldState world, TickContext ctx, Npc npc, long fromX, long fromY, long toX, long toY, double mps)
    {
        if (world.Snares is null || !Fast(world, mps) || PlayerJump.InAir(world, npc)) return false; // #1441: pulou a corda
        double dx = toX - fromX, dy = toY - fromY;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / FinePose.PerCell));
        for (int i = 0; i <= steps; i++)
        {
            var cell = new CellCoord((int)Math.Floor((fromX + dx * i / steps) / FinePose.PerCell), (int)Math.Floor((fromY + dy * i / steps) / FinePose.PerCell));
            if (RopeAt(world, npc, cell, mps) is not { } rope) continue;
            Spring(world, ctx, npc, rope, dx, dy, mps);
            return true;
        }
        return false;
    }

    /// <summary>Em que parte do caminho (0 a 1) uma corda o espera; 2 = em nenhuma.</summary>
    private static double RopeShare(WorldState world, Npc npc, CellCoord from, CellCoord to, double mps)
    {
        if (world.Snares is null) return 2;
        var cells = PowerMobility.TripCells(world, npc, from, to);
        for (int i = 1; i < cells.Count; i++)
            if (RopeAt(world, npc, cells[i], mps) is not null) return i / (double)cells.Count;
        return 2;
    }

    private static void Spring(WorldState world, TickContext ctx, Npc npc, Snare rope, double ux, double uy, double mps)
    {
        world.SetSnares(world.Snares!.Snares.Where(s => s != rope).ToList());
        var by = world.FindNpc(new NpcId(rope.By)) is { IsAlive: true } setter ? setter : null;
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Snared, by, defended: false, unseen: by is not null && !KnowsWhose(world, npc, rope, by), news: rope.News,
            shockMps: Math.Min(mps, world.Players.Impact!.MaxMps) * Math.Sqrt(Math.Sqrt(Math.Max(1, mps / world.Players.Impact.MaxMps))) * (world.Players.Fast!.ScrapeShare ?? 0.25));
        Unmasked(world, ctx, npc, mps);
    }

    /// <summary>Viajando sozinho, chegou à corda.</summary>
    private static void SpringTrip(WorldState world, TickContext ctx, Npc npc)
    {
        double mps = MpsOf(world, npc);
        if (npc.TravelLegTo is not { } to || !Fast(world, mps) || Impacts.Down(world, npc) || Way(world, npc) is not var (ux, uy)) return;
        foreach (var cell in PowerMobility.TripCells(world, npc, npc.TravelOrigin, to))
            if (RopeAt(world, npc, cell, mps) is { } rope)
            {
                Spring(world, ctx, npc, rope, ux, uy, mps);
                return;
            }
    }
}
