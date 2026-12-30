using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// #1361: quem sofreu na mão de alguém que corre por poder, e sabe disso, arma o chão contra ele: a corda esticada, a graxa da oficina, a água que congela, a areia. Quem anda passa por cima; só
// a velocidade cai, seja de quem for.
public static partial class HighSpeed
{
    internal const string Snared = "corda";
    private const int ArmingHour = 20, SnareDays = 3, ReachCells = 3, RingCells = 4, HelpCells = 12, SeenCells = 14;
    private const double IceGrip = 0.15, GreaseGrip = 0.2, SandGrip = 0.4;
    private const double DaySightM = 10, NightSightM = 3; // de que distância se vê uma corda no chão

    private static readonly LifeEventKind[] Grievances = [LifeEventKind.Violence, LifeEventKind.Robbed, LifeEventKind.KinMurdered, LifeEventKind.SexualAssault, LifeEventKind.Kidnapped, LifeEventKind.KinAssaulted];

    /// <summary>Uma vez por dia, ao anoitecer: o que venceu some, e quem tem conta a acertar com quem corre arma o que tem à mão, ali onde está.</summary>
    internal static void ArmSnares(WorldState world, TickContext ctx)
    {
        if (world.Players.Fast is not { RampS: > 0 } || ctx.CurrentTick % world.Calendar.HoursPerDay != ArmingHour) return;
        if (world.Snares is { } old && old.Snares.Any(s => s.UntilTick <= ctx.CurrentTick)) world.SetSnares(old.Snares.Where(s => s.UntilTick > ctx.CurrentTick).ToList());
        foreach (var (_, runner) in world.LivingCarriers().ToList())
        {
            if (!runner.IsAlive || !WholeSprint(world, runner)) continue;
            foreach (var npc in world.AliveNpcIndex.Alive)
                if (npc.Id != runner.Id && npc.Psyche?.Memories is { Count: > 0 } lived && Plans(world, npc, runner, lived)) Arm(world, ctx, npc, runner, lived);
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
            hurt |= Grievances.Contains(lived[i].Kind);
        }
        return saw && (hurt || FriendsSnare(world, npc, runner) is not null) && npc.ControllerId is null && npc.CarriedBy is null && npc.City == runner.City && npc.CurrentAction is not (ActionType.Sleep or ActionType.Travel)
            && npc.Personality.Conscientiousness >= 40 && npc.AgeYears(world.CurrentDate) >= 14 && npc.Health >= SoundHealth && !Impacts.Down(world, npc)
            && world.Snares?.Snares.Any(s => s.By == npc.Id.Value) != true;
    }

    /// <summary>O que alguém em quem ele confia já armou contra o mesmo homem, ali perto: ele sabe onde, e ajuda a fechar o lugar.</summary>
    private static Snare? FriendsSnare(WorldState world, Npc npc, Npc runner)
    {
        if (world.Snares is not { } all) return null;
        var here = PlayerGround.PoseOf(world, npc);
        foreach (var snare in all.Snares)
            if (snare.Against == runner.Id.Value && snare.By != npc.Id.Value && Math.Max(Math.Abs(here.X - snare.X), Math.Abs(here.Y - snare.Y)) <= HelpCells
                && world.FindNpc(new NpcId(snare.By)) is { IsAlive: true } friend && (friend.Household is { } home && home == npc.Household
                    || world.Relationships.TryGetValue(new RelationshipKey(npc.Id, friend.Id), out var tie) && tie.Affection >= 25 && tie.Trust >= 25)) return snare;
        return null;
    }

    /// <summary>O cerco: o primeiro lado ainda aberto em volta da armadilha do amigo, na rua.</summary>
    private static CellCoord? OpenSide(WorldState world, Snare first)
    {
        foreach (var (dx, dy) in ((int, int)[])[(RingCells, 0), (-RingCells, 0), (0, RingCells), (0, -RingCells)])
        {
            var side = new CellCoord(first.X + dx, first.Y + dy);
            if (PlayerGround.At(world, side) is null && world.Map.TryGetCell(side, out var ground) && !ground.HasWater && !world.Snares!.Snares.Any(s => Covers(s, side))) return side;
        }
        return null;
    }

    /// <summary>Onde ele já o viu passar, se está ali agora; senão, a própria porta.</summary>
    private static void Arm(WorldState world, TickContext ctx, Npc npc, Npc runner, IReadOnlyList<EpisodicMemory> lived)
    {
        var here = PlayerGround.PoseOf(world, npc);
        CellCoord? spot = FriendsSnare(world, npc, runner) is { } first ? OpenSide(world, first) : null;
        for (int i = lived.Count - 1; i >= 0 && spot is null; i--)
            if (lived[i].Other == runner.Id.Value && lived[i].Place is { } passed && Near(here, passed)) spot = passed;
        if (spot is null && npc.Household is { } id && world.FindHousehold(id)?.Dwelling is { } home && PlayerGround.InsideBuilding(world, npc) == home.Value
            && world.FindBuilding(home) is { } house && PlayerGround.DoorOf(house) is { } door) spot = door.Doorstep;
        if (spot is not { } at || PlayerGround.At(world, at) is not null || !world.Map.TryGetCell(at, out var ground) || ground.HasWater) return;
        double? grip = WeatherNow.TemperatureAt(world, at, ctx.CurrentTick) < 0 ? IceGrip
            : npc.Personality.Openness >= 50 ? null // a corda pede ideia
            : npc.Employer is not null ? GreaseGrip : SandGrip;
        world.SetSnares([.. world.Snares?.Snares ?? [], new Snare(at.X, at.Y, npc.Id.Value, runner.Id.Value, ctx.CurrentTick + SnareDays * world.Calendar.HoursPerDay, grip)]);
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, $"{npc.Name} {(grip is null ? "esticou uma corda" : grip == IceGrip ? "jogou água no chão para congelar" : grip == GreaseGrip ? "espalhou graxa no chão" : "espalhou areia no chão")} à espera de {runner.Name}",
            60, ctx.CurrentTick, [runner.Id], at, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger, runner.Id);
    }

    /// <summary>As armadilhas que se veem dali, na rua; nulo = nenhuma.</summary>
    public static IReadOnlyList<SnareView>? SnaresNear(WorldState world, Npc npc)
    {
        if (world.Snares is not { } all || PlayerGround.InsideBuilding(world, npc) is not null) return null;
        var at = PlayerGround.PoseOf(world, npc);
        var near = all.Snares.Where(s => Math.Max(Math.Abs(s.X - at.X), Math.Abs(s.Y - at.Y)) <= SeenCells)
            .Select(s => new SnareView(s.X, s.Y, s.Grip switch { null => "rope", IceGrip => "ice", GreaseGrip => "grease", _ => "sand" })).ToList();
        return near.Count > 0 ? near : null;
    }

    private static bool Near(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= ReachCells;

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
            if (snare.Grip is null && snare.By != npc.Id.Value && Covers(snare, cell))
                return (PowerSun.IsNight(world, world.CurrentDate.TotalMilliseconds) ? NightSightM : DaySightM) / mps * Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, npc)) >= DodgeS ? null : snare;
        return null;
    }

    /// <summary>Correu de um ponto a outro (em milésimos de célula): se havia uma corda no meio, ela o derruba. Quem a esticou responde pelo tombo.</summary>
    /// <returns>Se caiu.</returns>
    internal static bool Trips(WorldState world, TickContext ctx, Npc npc, long fromX, long fromY, long toX, long toY, double mps)
    {
        if (world.Snares is null || !Fast(world, mps)) return false;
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
        Impacts.Push(world, ctx, npc, ux, uy, Impacts.MassKg(world, npc) * mps, Snared, world.FindNpc(new NpcId(rope.By)) is { IsAlive: true } by ? by : null, defended: false,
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
