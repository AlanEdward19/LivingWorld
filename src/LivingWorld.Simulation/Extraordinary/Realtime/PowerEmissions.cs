using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o que emana de uma substância, lugar, animal ou objeto. Enfraquece o portador vulnerável ao tipo e acumula dose em
/// qualquer pessoa que fique perto; a genética de cada um muda o quanto a dose pesa. Conferido de hora em hora e, a fraqueza, também no
/// uso e na troca de forma.</summary>
internal static class PowerEmissions
{
    /// <summary>Um emissor e onde ele está: o lugar e a jazida não se movem; o animal e o objeto são achados a cada conferência.</summary>
    internal sealed class Source(PowerEmitter emitter, PowerEmission emission, List<CellCoord> at, double cells, PowerWeaknessRule? rule)
    {
        /// <summary>#1155: a regra do tipo que ele emana, ou nulo.</summary>
        public PowerWeaknessRule? Rule => rule;
        public PowerEmitter Emitter => emitter;
        public PowerEmission Emission => emission;
        public List<CellCoord> At => at;
        public double MostSquared { get; } = cells * cells;
        public int Cells { get; } = (int)Math.Ceiling(cells);
    }

    /// <summary><see cref="Doses"/>: por exposição, na ordem do dado, os emissores que a alimentam.</summary>
    /// <param name="Reaches">Por fraqueza com regra (#1155), o que emana o tipo dela.</param>
    internal sealed record Field(PowerOriginRules Rules, Source[] Sources, Source[][] Doses, Reach[] Reaches);

    private static readonly ConditionalWeakTable<WorldMap, ConcurrentDictionary<int, List<CellCoord>>> DepositsByMap = [];

    /// <summary>Os emissores do mundo, na ordem do dado: montados uma vez por mundo.</summary>
    private static Field FieldOf(WorldState world, PowerOriginRules rules) =>
        world.Emitting is { } had && ReferenceEquals(had.Rules, rules) ? had : Build(world, rules);

    /// <summary>Quanto mais longe da cidade fica cada fonte que o mapa não tem.</summary>
    private const int StrayCells = 8;

    private static Field Build(WorldState world, PowerOriginRules rules)
    {
        var sources = new List<Source>();
        bool settled = true; // sem cidade ainda, o lugar perto dela se decide quando houver uma
        foreach (var emitter in rules.Emitters)
            if (PowerFormTokens.Emission(emitter.Source) is { IsSuccess: true, Value: var emission })
            {
                // #1369: o pacote escrito para outro mapa: o endereço que este não tem vira um lugar perto da cidade, cada um mais longe que o anterior
                bool stray = emission.Kind == PowerEmissionKind.Place && !world.Map.TryGetCell(new CellCoord(emission.X, emission.Y), out _);
                bool sought = emission.Kind == PowerEmissionKind.Near || stray;
                CellCoord? near = sought ? PowerPlaces.Near(world, stray ? Math.Min(StrayCells * (sources.Count + 1), PowerFormTokens.MaxNearCells) : emission.X, emitter.Id, ground: false) : null;
                settled &= !sought || near is not null;
                sources.Add(new Source(emitter, emission, emission.Kind switch
                {
                    _ when sought => near is { } at ? [at] : [],
                    PowerEmissionKind.Place => [new CellCoord(emission.X, emission.Y)],
                    PowerEmissionKind.Resource => Deposits(world.Map, emission.X),
                    _ => [],
                }, emitter.RadiusM / world.Players.CellM, PowerWeakness.RuleOf(world, emitter.Type)));
            }
        var field = new Field(rules, sources.ToArray(),
            rules.Exposures.Select(x => sources.Where(s => s.Emitter.DosePerHour > 0 && s.Emitter.Type == x.Type).ToArray()).ToArray(),
            [.. (rules.Weaknesses ?? []).Select(rule => sources.Where(s => ReferenceEquals(s.Rule, rule)).ToList()).Where(of => of.Count > 0)
                .Select(of => new Reach(of[0].Rule!, of))]);
        if (settled) world.Emitting = field;
        return field;
    }

    /// <summary>As células do mapa com o recurso: o mapa não muda, então a varredura acontece uma vez por recurso.</summary>
    private static List<CellCoord> Deposits(WorldMap map, int resource) => DepositsByMap.GetOrCreateValue(map)
        .GetOrAdd(resource, id => map.Cells.Where(c => c.Resources.Any(r => r.Id == id)).Select(c => c.Coord).ToList());

    /// <summary>#1369: onde estão as pedras deste tipo que não se movem: x, y e o alcance, em células.</summary>
    public static IReadOnlyList<IReadOnlyList<double>> StonesOf(WorldState world, string type) =>
        world.Extraordinary.Origins is not { Emitters.Count: > 0 } rules ? [] :
        [.. FieldOf(world, rules).Sources.Where(s => s.Emitter.Type == type && s.Emission.Kind is PowerEmissionKind.Place or PowerEmissionKind.Near)
            .SelectMany(s => s.At.Where(at => at.X >= 0 && at.Y >= 0 && at.X < world.Map.Width && at.Y < world.Map.Height).Select(at => (IReadOnlyList<double>)[at.X, at.Y, Math.Round(s.Emitter.RadiusM / world.Players.CellM, 1)]))];

    private static bool Moves(Source source) => source.Emission.Kind is PowerEmissionKind.Animal or PowerEmissionKind.Artifact or PowerEmissionKind.Sky;

    /// <summary>Acha agora o que se move.</summary>
    private static void Locate(WorldState world, Source source)
    {
        if (!Moves(source) || source.Emission.Kind == PowerEmissionKind.Sky) return; // o céu é conferido uma vez por hora, antes disto
        source.At.Clear();
        if (source.Emission.Kind == PowerEmissionKind.Artifact) PowerArtifacts.Places(world, source.Emission.Key, source.At);
        else
            foreach (var animal in world.Fauna)
                if (animal.IsAlive && animal.Species == source.Emission.Key) source.At.Add(animal.Position);
    }

    private static bool Reaches(WorldState world, Source source, CellCoord cell)
    {
        if (source.Emission.Kind == PowerEmissionKind.Sky) return PowerSkySources.Reaches(world, source.Emitter.Id, cell);
        for (int i = 0; i < source.At.Count; i++)
        {
            double dx = source.At[i].X - cell.X, dy = source.At[i].Y - cell.Y;
            if (dx * dx + dy * dy <= source.MostSquared) return true;
        }
        return false;
    }

    // --- fraqueza ---

    /// <summary>O tipo que cala este poder agora, ou nulo. Só lê: a recusa confere por aqui, sem gravar.</summary>
    internal static string? WeaknessOf(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, string powerId) =>
        Weakening(world, carrier, PlayerGround.PoseOf(world, npc), located: false) ?? PowerWeakness.Silencer(world, npc, carrier, powerId);

    /// <summary>#1441: o que ainda vem pela frente de quem corre: quantos metros faltam (0 = já lá) até onde o emissor corta os poderes desta pessoa de uma vez, e que parte deles sobra ali.
    /// Só conta o que está no rumo (<paramref name="way"/>, de tamanho 1): o que ficou para trás ou ao lado do caminho não segura ninguém. Entre vários, o que a deixa com menos por <paramref name="perM"/> (a parte que ela perde sozinha por metro). O que se move conta onde foi achado da última vez.</summary>
    internal static (double Meters, double Keeps)? AheadOf(WorldState world, Npc npc, ExtraordinaryCarrierState carrier, CellCoord cell, (double X, double Y) way, double within, double perM)
    {
        if (world.Extraordinary.Origins is not { Emitters.Count: > 0 } rules) return null;
        (double Meters, double Keeps)? best = null;
        foreach (var source in FieldOf(world, rules).Sources)
        {
            double cut = source.Rule is { } r ? r.FullDoseSeconds > 0 ? 0 : Math.Min(1, r.CutPercent / 100) : 1, full = source.Rule?.FullWithinM ?? source.Emitter.RadiusM; // a dose que cresce com o tempo já é aos poucos
            if (cut <= 0) continue;
            foreach (var at in source.At)
            {
                double dx = (at.X - cell.X) * world.Players.CellM, dy = (at.Y - cell.Y) * world.Players.CellM, meters = 0;
                if (dx * dx + dy * dy > full * full)
                {
                    double along = dx * way.X + dy * way.Y, aside = Math.Abs(dy * way.X - dx * way.Y);
                    if (along <= 0 || aside > full + world.Players.CellM) continue;
                    meters = Math.Max(0, along - Math.Sqrt(Math.Max(0, full * full - aside * aside)));
                }

                if (meters >= within || best is { } had && 1 - cut + meters * perM >= had.Keeps + had.Meters * perM) continue; // quase sempre longe: a distância antes do resto
                if (source.Rule is { } rule ? PowerWeakness.Subject(world, npc, carrier, rule) && !PowerBarriers.Walled(world, at, cell, rule)
                    : Array.IndexOf(PowerEffects.Weaknesses(world, carrier), source.Emitter.Type) >= 0) best = (meters, 1 - cut);
            }
        }
        return best;
    }

    /// <summary>Em quantos passos a proximidade se mede: andar uma célula não muda o efeito a cada vez.</summary>
    private const int NearSteps = 20;

    private const int MaxMeasuredCells = 1 << 20;

    /// <summary>#1155: o que emana o tipo de uma regra. O que não se move é medido uma vez por célula, para todos os portadores, e de novo quando um prédio
    /// muda (a parede pode barrar).</summary>
    internal sealed class Reach
    {
        public PowerWeaknessRule Rule { get; }
        public Source[] Still { get; }
        public Source[] Moving { get; }
        private readonly bool _walls;
        private readonly int _x, _y, _width, _height;
        private Measured? _measured;

        public Reach(PowerWeaknessRule rule, List<Source> of)
        {
            (Rule, Still, Moving) = (rule, [.. of.Where(s => !Moves(s) && s.At.Count > 0)], [.. of.Where(Moves)]);
            _walls = PowerBarriers.Walls(rule);
            if (Still.Length == 0) return;
            (_x, _y) = (Still.Min(s => s.At.Min(c => c.X) - s.Cells), Still.Min(s => s.At.Min(c => c.Y) - s.Cells));
            (_width, _height) = (Still.Max(s => s.At.Max(c => c.X) + s.Cells) - _x + 1, Still.Max(s => s.At.Max(c => c.Y) + s.Cells) - _y + 1);
        }

        public int StillPm(WorldState world, CellCoord cell)
        {
            int x = cell.X - _x, y = cell.Y - _y;
            if ((uint)x >= (uint)_width || (uint)y >= (uint)_height) return 0;
            if ((long)_width * _height > MaxMeasuredCells) return Measure();
            if (_walls) BuildingGroundIndex.Covered(world, cell); // refaz a foto dos prédios se algum mudou
            var measured = _measured;
            if (measured is null || _walls && !ReferenceEquals(measured.Ground, world.GroundCover)) _measured = measured = new(_walls ? world.GroundCover : null, new short[_width * _height]);
            ref short known = ref measured.Near[y * _width + x]; // 0 = ainda não medida; senão, a medida mais um
            if (known == 0) known = (short)(Measure() + 1);
            return known - 1;

            int Measure()
            {
                int best = 0;
                foreach (var source in Still) best = Nearest(world, cell, Rule, source, source.At, best);
                return best;
            }
        }
    }

    private sealed record Measured(BuildingGroundIndex.Snapshot? Ground, short[] Near);

    /// <summary>#1155: quão perto a pessoa está do que emana o tipo da regra (milésimos, em <see cref="NearSteps"/> passos): 1000 até onde o efeito é
    /// inteiro, e dali em linha reta até nada no alcance do emissor. O que está barrado não conta.</summary>
    internal static int NearPm(WorldState world, CellCoord cell, PowerWeaknessRule rule, bool located)
    {
        if (world.Extraordinary.Origins is not { Emitters.Count: > 0 } rules) return 0;
        foreach (var reach in FieldOf(world, rules).Reaches)
        {
            if (!ReferenceEquals(reach.Rule, rule)) continue;
            int best = reach.StillPm(world, cell);
            foreach (var source in reach.Moving)
            {
                if (source.Emission.Kind == PowerEmissionKind.Sky)
                {
                    if (best < 1000 && PowerSkySources.Reaches(world, source.Emitter.Id, cell)) best = 1000;
                    continue;
                }
                if (!located) Locate(world, source);
                best = Nearest(world, cell, rule, source,
                    source.Emission.Kind == PowerEmissionKind.Artifact && PowerBarriers.Boxes(rule) ? PowerBarriers.Unboxed(world, source.Emission.Key, rule) : source.At, best);
            }
            return best;
        }
        return 0;
    }

    private static int Nearest(WorldState world, CellCoord cell, PowerWeaknessRule rule, Source source, List<CellCoord> places, int best)
    {
        foreach (var at in places)
        {
            double dx = at.X - cell.X, dy = at.Y - cell.Y, squared = dx * dx + dy * dy;
            if (squared > source.MostSquared) continue;
            double meters = Math.Sqrt(squared) * world.Players.CellM, reach = source.Emitter.RadiusM;
            int near = rule.FullWithinM is not { } full || meters <= full ? 1000 : 1000 / NearSteps * (int)Math.Ceiling(NearSteps * (reach - meters) / (reach - full));
            if (near > best && !PowerBarriers.Walled(world, at, cell, rule)) best = near;
        }
        return best;
    }

    private static string? Weakening(WorldState world, ExtraordinaryCarrierState carrier, CellCoord cell, bool located)
    {
        if (world.Extraordinary.Origins is not { Emitters.Count: > 0 } rules) return null;
        string[]? types = null;
        foreach (var source in FieldOf(world, rules).Sources)
        {
            if (source.Rule is not null || !Moves(source) && !Reaches(world, source, cell)) continue; // quase sempre longe: a distância antes do resto
            types ??= PowerEffects.Weaknesses(world, carrier);
            if (types.Length == 0) return null;
            if (Array.IndexOf(types, source.Emitter.Type) < 0) continue;
            if (!located) Locate(world, source);
            if (Reaches(world, source, cell)) return source.Emitter.Type;
        }
        return null;
    }

    /// <summary>A conferência da hora: as fontes são achadas uma vez só para todos os portadores.</summary>
    internal static void RefreshAll(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        if (rules.Emitters.Count == 0 && rules.Weaknesses is null) return;
        foreach (var source in FieldOf(world, rules).Sources) Locate(world, source);
        foreach (var (state, npc) in world.LivingCarriers())
        {
            if (state.Runtime is not ({ WeakenedBy: not null } or { Weakened: not null }) && PowerEffects.Weaknesses(world, state).Length == 0) continue;
            PowerWeakness.Settle(world, ctx, npc, located: true, world.CarrierOf(npc.Id)); // acertar um pode largar outro que ele levava
        }
    }

    private sealed record Shared(WorldRngRegistry Rng, TickContext Context);

    private static readonly ConditionalWeakTable<WorldState, Shared> Between = [];

    /// <summary>O contexto de quem muda de lugar ou de ação sem que um sistema passe o dele: um por mundo, refeito se o sorteio do mundo troca (a
    /// linhagem do multiverso).</summary>
    internal static TickContext BetweenTicks(WorldState world)
    {
        if (Between.TryGetValue(world, out var had) && ReferenceEquals(had.Rng, world.Rng)) return had.Context;
        var made = new Shared(world.Rng, new TickContext(world, world.Rng, world.Scheduler));
        Between.AddOrUpdate(world, made);
        return made.Context;
    }

    /// <summary>Grava se o portador está enfraquecido agora; a forma e o voo que não se sustentam caem. <paramref name="settling"/>: quem chama acerta o
    /// corpo em seguida e marca ele o próximo instante.</summary>
    internal static void Refresh(WorldState world, TickContext? ctx, Npc npc, bool located = false, bool settling = false) =>
        Refreshed(world, ctx, npc, world.CarrierOf(npc.Id), located, settling);

    /// <summary>O mesmo, com o portador que quem chama já tem em mãos (#1224); devolve o de depois, sem o procurar de novo se nada mudou.</summary>
    internal static ExtraordinaryCarrierState? Refreshed(WorldState world, TickContext? ctx, Npc npc, ExtraordinaryCarrierState? carrier, bool located, bool settling)
    {
        if (world.Extraordinary.Origins is null || carrier is null) return carrier;
        var cell = PlayerGround.PoseOf(world, npc);
        string? type = Weakening(world, carrier, cell, located);
        var weakened = PowerWeakness.Next(world, npc, carrier, cell, located);
        if (type != carrier.Runtime?.WeakenedBy || !ReferenceEquals(weakened, carrier.Runtime?.Weakened))
        {
            Write(world, ctx ?? BetweenTicks(world), npc, type, weakened, settling);
            return world.CarrierOf(npc.Id);
        }

        return carrier;
    }

    /// <summary>Grava o que o enfraquece agora; o que não se sustenta com isso cai.</summary>
    internal static void Write(WorldState world, TickContext ctx, Npc npc, string? type, IReadOnlyList<PowerWeakened>? weakened, bool settling = false)
    {
        var carrier = world.CarrierOf(npc.Id)!;
        bool falls = type is not null || weakened is not null && Grounded(world, carrier, weakened);
        if (falls && weakened is not null && (carrier.Runtime?.Air is not null || PowerEffects.Flying(world, carrier).Length > 0))
            weakened = [.. weakened]; // parar o voo pode medir de novo
        if (falls) PowerMobility.StopFlight(world, ctx, npc); // antes de enfraquecer: a altura vem do voo que ainda tem
        PowerWeakness.Commit(world, ctx, npc, type, weakened, settling);
        PowerForms.CheckLoss(world, ctx, npc);
        if (falls) PowerMobility.ForceDown(world, ctx, npc);
        PowerForms.Reschedule(world, ctx, npc);
        HighSpeed.Falter(world, ctx, npc); // #1361
    }

    /// <summary>O poder que o tem no ar (ou, viajando, todos com que voa) fica calado por inteiro?</summary>
    private static bool Grounded(WorldState world, ExtraordinaryCarrierState carrier, IReadOnlyList<PowerWeakened> weakened)
    {
        if (carrier.Runtime?.Air is { } air) return PowerWeakness.CutPm(world, weakened, air.PowerId) >= 1000;
        var flying = PowerEffects.Flying(world, carrier);
        for (int i = 0; i < flying.Length; i++)
            if (PowerWeakness.CutPm(world, weakened, flying[i].Id) < 1000) return false;
        return flying.Length > 0;
    }

    // --- dose ---

    /// <summary>Uma hora de exposição para quem está perto; passado o limiar, os poderes chegam a quem a genética permite.</summary>
    internal static void Expose(WorldState world, TickContext ctx, PowerOriginRules rules)
    {
        if (rules.Exposures.Count == 0) return;
        var field = FieldOf(world, rules);
        bool anywhere = false;
        foreach (var source in field.Sources)
        {
            Locate(world, source);
            anywhere |= source.At.Count > 0 || source.Emission.Kind == PowerEmissionKind.Sky && world.PowerOrigins?.Sky is not null;
        }
        if (anywhere || world.PowerOrigins is { Doses.Count: > 0 }) Take(world, ctx, rules, field); // senão, nada emana em lugar nenhum e ninguém guarda dose
    }

    private static void Take(WorldState world, TickContext ctx, PowerOriginRules rules, Field field)
    {
        var book = world.PowerOrigins?.Doses as List<PowerDose> ?? world.PowerOrigins?.Doses.ToList() ?? [];
        bool changed = false;
        var alive = world.AliveNpcIndex.Alive; // em ordem de id, como o livro
        int first = 0; // onde começam as doses de quem está na vez
        for (int n = 0; n < alive.Count; n++)
        {
            var npc = alive[n];
            while (first < book.Count && book[first].NpcId < npc.Id.Value) first++;
            var cell = PlayerGround.PoseOf(world, npc);
            for (int e = 0; e < rules.Exposures.Count; e++)
            {
                double taken = 0;
                Source? nearby = null;
                foreach (var source in field.Doses[e])
                    if (Reaches(world, source, cell))
                    {
                        taken += source.Emitter.DosePerHour;
                        nearby ??= source;
                    }
                if (taken <= 0) continue;
                var exposure = rules.Exposures[e];
                int at = Find(book, first, npc.Id.Value, exposure.Type);
                if (at < 0) book.Insert(at = ~at, new PowerDose(npc.Id.Value, exposure.Type, 0, ctx.CurrentTick));
                var dose = book[at];
                double held = Left(world, dose, exposure, ctx.CurrentTick), weighed = taken * npc.RateGene.Value;
                (dose.Milli, dose.Tick) = ((long)Math.Round((held + weighed) * 1000), ctx.CurrentTick);
                if (exposure.Sickness is not null) dose.From = nearby!.Emitter.Id;
                changed = true;
                Hurt(npc, exposure, held, weighed, ctx.CurrentTick);
                if (held + weighed < exposure.Threshold) continue;
                foreach (string power in exposure.Powers)
                    PowerArrivals.Awaken(world, ctx, npc, power, $"exposure:{exposure.Type}", ArrivalOf(world, nearby!, cell));
            }
        }
        // uma vez por dia, a dose que já passou, ou de quem morreu, sai do livro (a de quem saiu do jogo espera a volta)
        if (ctx.CurrentTick % world.Calendar.HoursPerDay == 0)
            changed |= book.RemoveAll(d => world.FindNpc(new NpcId(d.NpcId)) switch
            {
                { IsAway: true } => false,
                { IsAlive: true } => rules.Exposures.FirstOrDefault(x => x.Type == d.Type) is not { } rule || Left(world, d, rule, ctx.CurrentTick) <= 0 && !PowerSickness.Remembers(world, d, rule, ctx.CurrentTick),
                _ => true,
            }) > 0;
        if (changed) world.SetPowerOrigins((world.PowerOrigins ?? new PowerOriginState([], book)) with { Doses = book });
    }

    internal static PowerEmitter? EmitterOf(WorldState world, string id) => world.Extraordinary.Origins?.Emitters.FirstOrDefault(e => e.Id == id);

    /// <summary>#1323: o emissor <paramref name="id"/> alcança esta célula agora?</summary>
    internal static bool Reaches(WorldState world, string id, CellCoord cell)
    {
        if (world.Extraordinary.Origins is not { } rules || Array.Find(FieldOf(world, rules).Sources, s => s.Emitter.Id == id) is not { } source) return false;
        Locate(world, source);
        return Reaches(world, source, cell);
    }

    /// <summary>#697: o que emana é um objeto que chegou ao mundo? O registro de quando chegou.</summary>
    private static long? ArrivalOf(WorldState world, Source source, CellCoord cell) => source.Emission.Kind == PowerEmissionKind.Sky ? PowerSkySources.CauseOf(world, source.Emitter.Type, cell)
        : source.Emission.Kind == PowerEmissionKind.Artifact ? world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ArtifactId == source.Emission.Key && a.Event is not null)?.Event : null;

    /// <summary>A posição da dose no livro (em ordem de pessoa e tipo), das de <paramref name="npc"/> que começam em <paramref name="first"/>, ou o
    /// complemento de onde ela entraria.</summary>
    private static int Find(List<PowerDose> book, int first, long npc, string type)
    {
        int at = first;
        for (; at < book.Count && book[at].NpcId == npc; at++)
        {
            int order = string.CompareOrdinal(book[at].Type, type);
            if (order == 0) return at;
            if (order > 0) break;
        }
        return ~at;
    }

    internal static double Left(WorldState world, PowerDose dose, PowerExposure rule, long tick) =>
        Math.Max(0, dose.Milli / 1000.0 - rule.DecayPerDay * (tick - dose.Tick) / world.Calendar.HoursPerDay);

    /// <summary>O dano da dose, inteiro quando a soma cruza cada ponto; a exposição sozinha deixa a pessoa por um fio, sem matar.</summary>
    private static void Hurt(Npc npc, PowerExposure exposure, double held, double taken, long tick)
    {
        int points = (int)(Math.Floor((held + taken) * exposure.HealthPerDose) - Math.Floor(held * exposure.HealthPerDose));
        points = Math.Min(points, NpcStatAccessors.Health.Read(npc, tick) - 1);
        if (points > 0) NpcStatAccessors.Health.SubtractRaw(npc, points, tick);
    }
}
