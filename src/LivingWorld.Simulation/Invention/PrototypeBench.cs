using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>Uma etapa do protótipo (#196): o que se faz (<c>colher</c>, <c>montar</c>), a célula onde, se é debaixo de teto e os minutos
/// de trabalho que faltam nela.</summary>
public readonly record struct PrototypeStep(string Task, int X, int Y, bool Indoors, long MinutesLeft);

/// <summary>Um protótipo em andamento (#196, canônico): quem faz, o que conclui (<see cref="Payload"/>, o mesmo texto do evento de antes),
/// as etapas que faltam em ordem e quem de fora já viu a pessoa trabalhando na peça.</summary>
public sealed class PrototypeWork
{
    public long NpcId { get; init; }
    public string Payload { get; init; } = "";
    public Guid City { get; init; }
    public List<PrototypeStep> Steps { get; init; } = [];
    public long StartTick { get; init; }
    public long LastProgressTick { get; set; }
    public long MinutesWorked { get; set; }

    /// <summary>Quando começou a sessão de trabalho em curso na bancada; -1 fora de uma.</summary>
    public long SessionTick { get; set; } = -1;

    public bool Stalled { get; set; }
    public long StartEventId { get; set; } = -1;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TransportTrialWork? TransportTrial { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? Watchers { get; set; }
}

/// <summary>O protótipo só anda pelas horas de quem está na bancada (#196, <see cref="InventionRules.PrototypeNeedsPresence"/>). Abrir
/// divide o trabalho em etapas com lugar: colher cada material onde ele nasce (a água, a mata; o que a casa já guarda poupa a coleta),
/// com as viagens que o peso pede, e montar na bancada: a oficina do dono, a margem para o que flutua, senão a casa. A pessoa vai até
/// lá pelo caminho de quem ajuda numa obra (<see cref="SiteWork"/>), nas horas livres; fome, sede, cama, noite e mau tempo param o
/// trabalho. Quem passa perto vê a peça e, se ela funcionar, guarda o design para copiar.</summary>
public static class PrototypeBench
{
    internal static bool On(WorldState world) => world.InventionOn && world.InventionRules!.PrototypeNeedsPresence;

    internal static PrototypeWork? Of(WorldState world, Npc npc)
    {
        if (world.Invention?.Prototypes is not { Count: > 0 } list) return null;
        int i = Index(list, npc.Id.Value);
        return i >= 0 ? list[i] : null;
    }

    private static int Index(List<PrototypeWork> list, long npcId)
    {
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long at = list[mid].NpcId;
            if (at == npcId) return mid;
            if (at < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    /// <summary>Quem tem um protótipo aberto está ocupado: não concebe outro nem abre encomenda.</summary>
    internal static bool Busy(WorldState world, long npcId) => world.Invention?.Prototypes is { Count: > 0 } list && Index(list, npcId) >= 0;

    /// <summary>#151: o velho que depende de cuidado não abre peça na bancada; o aposentado que se vira, sim.</summary>
    internal static bool TooFrail(WorldState world, Npc npc) => Population.Family.HouseholdCare.IsDependent(world, npc.Id);

    // ---------------------------------------------------------------- abrir

    /// <summary>Abre o protótipo de um design: <paramref name="buildMinutes"/> é o trabalho inteiro (coleta e montagem).
    /// Com o material físico (#176) ele já foi juntado: só o que veio da natureza (<paramref name="picked"/>) pede as horas de colher no lugar.</summary>
    internal static void Open(WorldState world, TickContext ctx, Npc npc, string payload, IReadOnlyList<DesignPart> parts, long buildMinutes, bool floats,
        IReadOnlyList<RawMaterials.Harvest>? picked = null, TransportTrialWork? trial = null, long? cause = null)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        var bench = BenchFor(world, npc, floats);
        var at = new CellCoord(bench.X, bench.Y);
        var steps = new List<PrototypeStep>();
        long gather = 0;
        var grams = PhysicsEvaluator.Recipe(parts, rules).ToDictionary(r => r.MaterialId, r => r.Grams);
        foreach (var (material, minutes) in PhysicsEvaluator.GatherMinutes(parts, rules))
        {
            gather += minutes;
            long need = grams.GetValueOrDefault(material), have = 0;
            bool gathered = RawMaterials.On(world) && rules.Cargo!.MaterialOf(material) is not null;
            var harvest = gathered ? picked?.FirstOrDefault(p => p.Material == material) ?? default : default;
            if (!gathered && npc.Household is { } h && need > 0)
            {
                have = Math.Min(need, ledger.StoredGrams(h.Value, material));
                if (have > 0) { ledger.Store(h.Value, material, -have); world.InventionTally.StockGramsUsed += have; }
            }
            long missing = gathered ? harvest.Grams : need - have;
            if (missing <= 0 || rules.Material(material) is not { } spec) continue;
            var source = spec.NeedsWaterNearby
                ? Shore(world, at) ?? at
                : world.FindActiveCity(npc.City) is { } city ? Cities.Works.WorkHaul.WoodsFor(world, city, at, new ResourceType(spec.ResourceId)) : at;
            // a primeira carga vem com a pessoa quando ela volta à bancada; as outras são idas e voltas a mais
            long loads = Math.Max(1, (missing + rules.FootCarryKg * 1000L - 1) / Math.Max(1, rules.FootCarryKg * 1000L));
            long trips = (long)Math.Ceiling((loads - 1) * 2 * 60 * Hours(world, source, at));
            Add(steps, new PrototypeStep("colher", source.X, source.Y, false, Math.Max(1, gathered ? harvest.Minutes : minutes * missing / Math.Max(1, need)) + trips));
        }
        Add(steps, new PrototypeStep("montar", bench.X, bench.Y, bench.Indoors, Math.Max(60, buildMinutes - gather)));
        Start(world, ctx, npc, payload, steps, trial, cause);
    }

    /// <summary>#936: a prova de um preparado: colhe cada substância onde ela nasce (a margem, a mata) e prepara na bancada.</summary>
    internal static void OpenMixture(WorldState world, TickContext ctx, Npc npc, string payload, IReadOnlyList<(SubstanceSpec Substance, int Doses)> mix, int prepareMinutes)
    {
        var bench = BenchFor(world, npc, floats: false);
        var at = new CellCoord(bench.X, bench.Y);
        var steps = new List<PrototypeStep>();
        foreach (var (substance, doses) in mix)
        {
            var source = substance.NeedsWaterNearby ? Shore(world, at) ?? at
                : world.FindActiveCity(npc.City) is { } city ? Cities.Works.WorkHaul.WoodsFor(world, city, at, new ResourceType(0)) : at;
            Add(steps, new PrototypeStep("colher", source.X, source.Y, false, Math.Max(1, (long)doses * substance.GatherMinutes)));
        }
        Add(steps, new PrototypeStep("montar", bench.X, bench.Y, bench.Indoors, Math.Max(1, prepareMinutes)));
        Start(world, ctx, npc, payload, steps);
    }

    private static void Add(List<PrototypeStep> steps, PrototypeStep step)
    {
        int same = steps.FindIndex(s => s.X == step.X && s.Y == step.Y && s.Task == step.Task);
        if (same >= 0) steps[same] = steps[same] with { MinutesLeft = steps[same].MinutesLeft + step.MinutesLeft };
        else steps.Add(step);
    }

    private static void Start(WorldState world, TickContext ctx, Npc npc, string payload, List<PrototypeStep> steps, TransportTrialWork? trial = null, long? cause = null)
    {
        var ledger = world.Invention!;
        var work = new PrototypeWork
        {
            NpcId = npc.Id.Value,
            Payload = payload,
            City = npc.City.Value,
            Steps = steps,
            StartTick = ctx.CurrentTick,
            LastProgressTick = ctx.CurrentTick,
            TransportTrial = trial,
        };
        var list = ledger.Prototypes ??= [];
        int i = Index(list, work.NpcId);
        if (i >= 0) list[i] = work; else list.Insert(~i, work);
        ledger.TouchPrototypes();
        long minutes = 0;
        foreach (var s in steps) minutes += s.MinutesLeft;
        work.StartEventId = Log(ctx, WorldEventKind.PrototypeStarted, work, steps[^1], minutes.ToString(CultureInfo.InvariantCulture), cause ?? -1);
    }

    /// <summary>A bancada: a oficina de quem é dono, a margem mais perto para o que flutua, senão a casa.</summary>
    private static PrototypeStep BenchFor(WorldState world, Npc npc, bool floats)
    {
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        var at = home?.Location ?? npc.CurrentLocation;
        if (floats && Shore(world, at) is { } shore) return new("montar", shore.X, shore.Y, false, 0);
        if (npc.Employer is { } employer && world.FindWorkplace(employer) is { Closed: false } shop && shop.Owner == npc.Id)
            return new("montar", shop.Location.X, shop.Location.Y, true, 0);
        return new("montar", at.X, at.Y, home is { IsHomeless: false }, 0);
    }

    private static CellCoord? Shore(WorldState world, CellCoord from) =>
        Economy.Supply.NaturalWaterSystem.NearestWater(world, from, world.InventionRules!.WaterObservationRadius)?.Cell;

    private static double Hours(WorldState world, CellCoord from, CellCoord to) => from == to ? 0
        : world.StreetsOn ? StreetRoutes.CostOf(world, from, to).Cost : Economy.Market.TravelTicksCache.Between(world.Map, from, to);

    // ---------------------------------------------------------------- estar lá

    /// <summary>Por que a pessoa não pode trabalhar na peça agora; nulo se pode. Fome e sede pelo piso de quem ajuda em obra.</summary>
    internal static string? BlockedBy(WorldState world, Npc npc, PrototypeWork work)
    {
        if (npc.City.Value != work.City) return "mudou";
        if (Health.SickBehavior.IsBedridden(world, npc.Id) || TooFrail(world, npc)) return "doenca";
        long now = world.CurrentDate.TotalHours;
        if (npc.HungerAt(now) < world.StreetRules.HelperNeedFloor) return "fome";
        if (npc.ThirstAt(now) < world.StreetRules.HelperNeedFloor || Economy.Supply.WaterFetch.HomeNeedsWater(world, npc)) return "sede";
        var step = work.Steps[0];
        if (!step.Indoors && !Climate.WeatherNow.OutdoorWorkable(world, new CellCoord(step.X, step.Y))) return "tempo";
        if (SiteWork.WorkOf(world, npc) is not null || SiteWork.HelpOf(world, npc) is not null) return "obra";
        return null;
    }

    /// <summary>Agora é hora de trabalhar na peça: nada impede, é hora livre da rotina e há luz (debaixo de teto, até mais tarde).</summary>
    internal static bool Now(WorldState world, Npc npc)
    {
        if (Of(world, npc) is not { } work) return false;
        int hour = world.CurrentDate.Hour, end = work.Steps[0].Indoors ? world.InventionRules!.BenchIndoorEndHour : world.StreetRules.BuildDaylightEndHour;
        if (hour < world.Calendar.HoursPerDay / 4 || hour >= end || BlockedBy(world, npc, work) is not null) return false;
        if (!world.HasWork(npc)) return true;
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
        return Careers.CareerRoutine.Now(world, npc, world.ActionCatalog, profession, stage) is not (ActionType.Work or ActionType.Sleep);
    }

    /// <summary>Só a companhia falta a quem tem a peça por fazer agora (fome, sede e sono não chamam): vai trabalhar nela em vez de ficar à toa.</summary>
    internal static bool FillsLoneliness(WorldState world, Npc npc, double urgency)
    {
        if (npc.ControllerId is not null || Of(world, npc) is null) return false;
        long now = world.CurrentDate.TotalHours;
        return 100 - Math.Min(npc.HungerAt(now), Math.Min(npc.ThirstAt(now), npc.SleepAt(now))) < urgency && Now(world, npc);
    }

    /// <summary>Onde a etapa de agora se faz, se é hora dela.</summary>
    internal static CellCoord? DestinationOf(WorldState world, Npc npc) =>
        Of(world, npc) is { } work && Now(world, npc) ? new CellCoord(work.Steps[0].X, work.Steps[0].Y) : null;

    /// <summary>A pessoa começou a trabalhar agora: se está no lugar da etapa e é hora dela, a sessão na bancada começa aqui (o turno do
    /// emprego na mesma célula não conta).</summary>
    internal static void Begin(WorldState world, Npc npc, long now)
    {
        if (Of(world, npc) is not { } work) return;
        long session = DestinationOf(world, npc) == npc.CurrentLocation ? now : -1;
        if (work.SessionTick == session) return;
        work.SessionTick = session;
        world.Invention!.TouchPrototypes();
    }

    /// <summary>A sessão acabou ou foi interrompida: as horas em que a pessoa esteve na bancada, pela força e pela capacidade dela, saem da
    /// etapa de agora. Fora do lugar, nada anda.</summary>
    internal static void Clock(WorldState world, TickContext ctx, Npc npc, long startedAt, long now)
    {
        if (Of(world, npc) is not { } work || work.SessionTick != startedAt) return;
        work.SessionTick = -1;
        var ledger = world.Invention!;
        ledger.TouchPrototypes();
        var step = work.Steps[0];
        if (npc.CurrentLocation != new CellCoord(step.X, step.Y)) return;
        if (!step.Indoors && !Climate.WeatherNow.OutdoorWorkable(world, npc.CurrentLocation)) return; // o dia que o tempo levou
        long hours = Math.Min(now - startedAt, world.StreetRules.CrewHoursPerDay);
        if (hours <= 0) return;
        double pace = AttributeMechanic.StrengthMultiplier(world, npc) * BodyMechanic.WorkCapacityMultiplier(world, npc);
        long done = Math.Max(1, (long)(hours * 60 * pace));
        work.MinutesWorked += hours * 60;
        world.InventionTally.BenchHours += hours;
        if (work.Stalled)
        {
            work.Stalled = false;
            Log(ctx, WorldEventKind.PrototypeResumed, work, step, Days(world, now - work.LastProgressTick), work.StartEventId);
        }
        work.LastProgressTick = now;
        Watch(world, npc, work);
        if (step.MinutesLeft > done) { work.Steps[0] = step with { MinutesLeft = step.MinutesLeft - done }; return; }
        work.Steps.RemoveAt(0);
        if (work.Steps.Count == 0) Finish(world, ctx, npc, work, step);
    }

    /// <summary>Quem está ao lado, é de outra casa da mesma cidade e tem o mesmo problema vê a pessoa trabalhando na peça.</summary>
    private static void Watch(WorldState world, Npc maker, PrototypeWork work)
    {
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        bool carry = work.Payload[0] == 'C';
        if (!carry && work.Payload[0] is not ('P' or 'A')) return;
        int r = rules.SightRadius, looked = 0;
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                var bucket = world.AliveNpcIndex.At(new CellCoord(maker.CurrentLocation.X + dx, maker.CurrentLocation.Y + dy));
                for (int i = 0; i < bucket.Count && looked < rules.MaxWatchersPerSighting; i++)
                {
                    var other = bucket[i];
                    if (other.Household == maker.Household || other.City != maker.City) continue;
                    looked++;
                    if ((carry ? ledger.CarryMindIndex(other.Id.Value) : ledger.MindIndex(other.Id.Value)) < 0) continue;
                    if (work.Watchers?.Contains(other.Id.Value) == true) continue;
                    (work.Watchers ??= []).Add(other.Id.Value);
                }
            }
    }

    // ---------------------------------------------------------------- fim

    private static void Finish(WorldState world, TickContext ctx, Npc npc, PrototypeWork work, PrototypeStep last)
    {
        var ledger = world.Invention!;
        long now = ctx.CurrentTick;
        Remove(ledger, work);
        if (work.TransportTrial is { } trial)
        {
            long end = Log(ctx, WorldEventKind.PrototypeEnded, work, last,
                $"maquete|0|{Days(world, now - work.StartTick)}", work.StartEventId);
            TransportModels.Complete(world, ctx, npc, work, trial, end);
            return;
        }
        int made = InventionSystem.Conclude(world, ctx, npc, work.Payload); // 0 = não funcionou
        Log(ctx, WorldEventKind.PrototypeEnded, work, last, $"{(made > 0 ? "funcionou" : "falhou")}|{made}|{Days(world, now - work.StartTick)}", work.StartEventId);
        if (made == 0 || work.Watchers is not { } watchers) return;
        bool carry = work.Payload[0] == 'C';
        foreach (long id in watchers)
        {
            int i = carry ? ledger.CarryMindIndex(id) : ledger.MindIndex(id);
            if (i < 0) continue;
            var mind = carry ? ledger.CarryMinds[i] : ledger.Minds[i];
            if (mind.SeenDesignId != 0) continue; // guarda a primeira que viu até copiá-la
            if (carry) ledger.PutCarryMind(mind with { SeenDesignId = made }); else ledger.PutMind(mind with { SeenDesignId = made });
            world.InventionTally.Sightings++;
            world.InventionTally.BenchSightings++;
        }
    }

    /// <summary>Uma vez por dia: a bancada de quem morreu, mudou de cidade ou a deixou por meses some (o material fica gasto); a que ninguém
    /// toca há dias conta como parada, com o motivo de hoje.</summary>
    internal static void Daily(WorldState world, TickContext ctx)
    {
        if (world.Invention?.Prototypes is not { Count: > 0 } list) return;
        var ledger = world.Invention;
        long now = ctx.CurrentTick;
        foreach (var work in list.ToList())
        {
            var npc = world.FindNpc(new NpcId(work.NpcId));
            long idle = now - work.LastProgressTick;
            string? gone = npc is not { IsAlive: true } ? "morte" : npc.City.Value != work.City ? "mudou"
                : idle > world.StreetRules.SiteStaleMonths * (long)world.Calendar.HoursPerMonth ? "largou" : null;
            if (gone is not null)
            {
                Remove(ledger, work);
                world.InventionTally.BenchesAbandoned++;
                Log(ctx, WorldEventKind.PrototypeEnded, work, work.Steps[0], $"{gone}|0|{Days(world, now - work.StartTick)}", work.StartEventId);
                continue;
            }
            Follow(world, npc!, work);
            if (work.Stalled || idle <= world.StreetRules.StallDays * (long)world.Calendar.HoursPerDay) continue;
            work.Stalled = true;
            ledger.TouchPrototypes();
            Log(ctx, WorldEventKind.PrototypeStalled, work, work.Steps[0], BlockedBy(world, npc!, work) ?? "sem-tempo", work.StartEventId);
        }
    }

    /// <summary>Quem mudou de casa (ou perdeu a oficina) leva a peça: a montagem passa à bancada de agora. A que ainda é dele fica onde está, e
    /// a da margem também: o que flutua não se carrega pela cidade.</summary>
    private static void Follow(WorldState world, Npc npc, PrototypeWork work)
    {
        var step = work.Steps[^1];
        bool floats = work.Payload[0] == 'P';
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home || (floats && !step.Indoors)) return;
        var cell = new CellCoord(step.X, step.Y);
        if (step.Indoors && cell == home.Location && !home.IsHomeless) return;
        if (npc.Employer is { } e && world.FindWorkplace(e) is { Closed: false } shop && shop.Owner == npc.Id && shop.Location == cell) return;
        var bench = BenchFor(world, npc, floats);
        if (bench.X == step.X && bench.Y == step.Y && bench.Indoors == step.Indoors) return;
        work.Steps[^1] = bench with { MinutesLeft = step.MinutesLeft };
        world.Invention!.TouchPrototypes();
    }

    private static void Remove(InventionLedger ledger, PrototypeWork work)
    {
        ledger.Prototypes!.Remove(work);
        if (ledger.Prototypes.Count == 0) ledger.Prototypes = null;
        ledger.TouchPrototypes();
    }

    private static string Days(WorldState world, long ticks) => (ticks / world.Calendar.HoursPerDay).ToString(CultureInfo.InvariantCulture);

    /// <summary>Payload: <c>npcId|cidadeId|etapa|x|y|...</c> (a célula nos mesmos campos dos eventos de obra).</summary>
    private static long Log(TickContext ctx, WorldEventKind kind, PrototypeWork work, PrototypeStep step, string rest, long cause = -1) =>
        ctx.LogEvent(kind, string.Create(CultureInfo.InvariantCulture, $"{work.NpcId}|{work.City}|{step.Task}|{step.X}|{step.Y}|{rest}"),
            sourceSystem: InventionSystem.SystemName, causeEventId: cause >= 0 ? cause : null);
}
