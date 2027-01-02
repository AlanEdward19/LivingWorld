using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o objeto que dá poder é uma peça comum (<see cref="CraftedItem"/>): tem casa dona, gasta, cai no chão com quem morre
/// longe, é achado e furtado pelos mesmos caminhos. Aqui só se decide quem o porta, se ele aceita a pessoa e o que dá e tira.</summary>
public static partial class PowerArtifacts
{
    /// <summary>Por que o cenário não comporta os objetos que declara (o campo e o motivo), ou nulo.</summary>
    internal static string? Problem(WorldState world)
    {
        if (world.Extraordinary is not { Enabled: true, Origins.Artifacts: { Count: > 0 } artifacts }) return null;
        // perguntado toda hora, e a resposta só muda com o dado: guardada enquanto objetos, materiais e mapa são os mesmos. Derivado, fora do estado
        var materials = world.InventionOn ? world.InventionRules!.Materials : null;
        if (Answers.TryGetValue(world, out var had) && ReferenceEquals(had.Artifacts, artifacts) && ReferenceEquals(had.Materials, materials) && ReferenceEquals(had.Map, world.Map))
            return had.Problem;
        string? problem = Check(world, artifacts);
        Answers.AddOrUpdate(world, new Answer(artifacts, materials, world.Map, problem));
        return problem;
    }

    private sealed record Answer(IReadOnlyList<PowerArtifact> Artifacts, IReadOnlyList<MaterialSpec>? Materials, WorldMap Map, string? Problem);

    private static readonly ConditionalWeakTable<WorldState, Answer> Answers = [];

    private static string? Check(WorldState world, IReadOnlyList<PowerArtifact> artifacts)
    {
        const string at = "Extraordinary.Origins.Artifacts";
        if (!world.InventionOn) return $"{at}: os objetos precisam do bloco Invention ligado";
        foreach (var artifact in artifacts)
        {
            if (artifact.At is { } cell && !world.Map.TryGetCell(cell, out _)) return $"{at}[{artifact.Id}].At: fora do mapa";
            if (artifact.Parts.FirstOrDefault(p => !Known(p.Material) || p.Coating != 0 && !Known(p.Coating)) is { LengthMm: > 0 } part)
                return $"{at}[{artifact.Id}].Parts: material {(Known(part.Material) ? part.Coating : part.Material)} não existe em Invention";
        }
        return null;

        bool Known(int material) => world.InventionRules!.Materials.Any(m => m.Id == material);
    }

    private static PowerArtifact? RuleOf(WorldState world, PowerArtifactState state) =>
        world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == state.ArtifactId);

    private static CraftedItem? ItemOf(WorldState world, long itemId)
    {
        foreach (var item in world.Invention?.Items ?? [])
            if (item.Id == itemId) return item;
        return null;
    }

    private static Leaving? GroundOf(WorldState world, long itemId)
    {
        foreach (var leaving in world.Invention?.Leavings ?? [])
            if (leaving.ItemId == itemId) return leaving;
        return null;
    }

    /// <summary>Onde estão os objetos deste id (menos as peças que <paramref name="hidden"/> tira): com quem os porta, no chão ou na casa dona.</summary>
    internal static void Places(WorldState world, string artifactId, List<CellCoord> places, Func<long, bool>? hidden = null)
    {
        foreach (var state in world.PowerOrigins?.Artifacts ?? [])
            if (state.ArtifactId == artifactId && hidden?.Invoke(state.ItemId) != true && PlaceOf(world, state) is { } at) places.Add(at);
    }

    private static CellCoord? PlaceOf(WorldState world, PowerArtifactState state)
    {
        if (GroundOf(world, state.ItemId) is { } ground) return new CellCoord(ground.X, ground.Y);
        if (WithTheAway(world, state)) return null;
        if (state.BearerId >= 0 && world.FindNpc(new NpcId(state.BearerId)) is { IsAlive: true } bearer) return PlayerGround.PoseOf(world, bearer);
        return ItemOf(world, state.ItemId) is { } item ? world.FindHousehold(new HouseholdId(item.HouseholdId))?.Location : null;
    }

    /// <summary>O personagem próprio saiu do jogo com ele (#63): fora do mundo os dois, até a volta ou até ser dado por morto.</summary>
    private static bool WithTheAway(WorldState world, PowerArtifactState state) =>
        state.BearerId >= 0 && world.FindNpc(new NpcId(state.BearerId)) is { } bearer && (WillReturn(bearer) || bearer.IsAway && world.Multiverse?.IsAbsent(bearer.Id) == true); // #690: em outro universo, está com ele lá

    /// <summary>Fora do jogo e não dado por morto nesta ausência (a marca de uma ausência anterior fica no corpo).</summary>
    private static bool WillReturn(Npc npc) => npc.IsAway && (npc.PresumedDeadAtTick is not { } declared || declared < npc.DisappearedAtTick);

    private static void Put(WorldState world, PowerArtifactState state)
    {
        var origins = world.PowerOrigins!;
        world.SetPowerOrigins(origins with { Artifacts = origins.Artifacts.Select(a => a.ItemId == state.ItemId ? state : a).ToList() });
    }

    /// <summary>#825: o mundo nasce com os objetos do cenário já no lugar e com quem os porta. Aqui ainda ninguém guarda a história: a aquisição entra
    /// no registro no primeiro passo do relógio (<see cref="OnOpened"/>).</summary>
    /// <param name="holders">#1505: com quem o cenário pôs cada objeto; os outros ficam onde o pacote diz.</param>
    internal static void Opening(WorldState world, IReadOnlyDictionary<string, NpcId>? holders = null)
    {
        if (holders is { Count: > 0 } && world.Extraordinary is { Enabled: true, Origins: { } given } && world.PowerOrigins is not { Placed: true } && Problem(world) is null)
        {
            var had = world.PowerOrigins ?? new PowerOriginState([], []);
            var placed = given.Artifacts.Where(a => holders.ContainsKey(a.Id) && world.FindNpc(holders[a.Id])?.Household is not null).Select(a =>
            {
                var home = world.FindHousehold(world.FindNpc(holders[a.Id])!.Household!.Value)!;
                return Made(world, new TickContext(world, world.Rng, world.Scheduler), a, home.Id.Value, home.City) with { BearerId = holders[a.Id].Value };
            }).ToList();
            world.SetPowerOrigins(had with { Artifacts = [.. had.Artifacts, .. placed] });
            world.Invention!.Touch();
        }
        if (world.Extraordinary is { Enabled: true, Origins: { } origins }) Hourly(world, new TickContext(world, world.Rng, world.Scheduler), origins, opening: true);
    }

    /// <summary>O primeiro passo do mundo que nasceu com o objeto: registra o que ele deu, se a pessoa ainda o tem.</summary>
    internal static void OnOpened(WorldState world, TickContext ctx, Npc npc, string artifactId, bool manifests)
    {
        if (world.CarrierOf(npc.Id) is not { } carrier || world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ArtifactId == artifactId && a.BearerId == npc.Id.Value) is not { Granted: { } granted }) return;
        foreach (string power in granted)
        {
            if (!carrier.PowerIds.Contains(power, StringComparer.Ordinal)) continue;
            ExtraordinaryStateSystem.LogAcquired(world, ctx, npc, carrier, power, $"artifact:{artifactId}", null, manifests && carrier.IsManifested);
            manifests = false; // um objeto de vários poderes manifesta a pessoa uma vez só
        }
    }

    /// <summary>De hora em hora: põe no mundo os objetos do cenário (uma vez), tira os gastos, desfaz o laço de quem os perdeu e faz o de
    /// quem os tem à mão.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, PowerOriginRules rules, bool opening = false)
    {
        if (rules.Artifacts.Count == 0 || Problem(world) is not null) return;
        if (world.PowerOrigins is not { Placed: true }) // a dose de quem está exposto pode ter aberto o livro antes: a marca é dos objetos
        {
            if (world.Households.All(h => h.IsEmpty)) return; // sem casa nenhuma ainda não há quem o tenha
            PlaceAll(world, ctx, rules);
            Study.StudyKits.Start(world, ctx); // #1371: a peça de cada um do povo
        }
        if (world.PowerOrigins!.Artifacts.Count == 0) return; // nada chegou ainda
        foreach (var state in world.PowerOrigins!.Artifacts.ToList())
        {
            if (ItemOf(world, state.ItemId) is not { } item || item.ExpiresTick <= ctx.CurrentTick)
            {
                Release(world, ctx, state, "gastou");
                Remove(world, state.ItemId);
                continue;
            }
            bool ground = GroundOf(world, state.ItemId) is not null;
            if (!ground && WithTheAway(world, state))
            {
                Wait(world, state);
                continue;
            }
            var bearer = ground ? null : world.FindNpc(new NpcId(state.BearerId));
            // quem o porta mudou de casa (#825), ou o viajante arranjou uma aqui (#690): a peça vai com ele
            if ((state.Bonded || item.HouseholdId == OnBody) && bearer is { IsAlive: true, Household: { } settled } && settled.Value != item.HouseholdId)
            {
                world.Invention!.GiveItem(item.Id, settled.Value, bearer.City);
                item = ItemOf(world, state.ItemId)!.Value;
            }
            bool kept = bearer is { IsAlive: true } && (bearer.Household?.Value ?? OnBody) == item.HouseholdId;
            if (!ground && !kept && Abandoned(world, item)) ground = Forsake(world, ctx, state, item);
            var now = kept ? state : Release(world, ctx, state, "perdeu");
            if (!ground && RuleOf(world, state) is { } rule) Bind(world, ctx, now, rule, item, opening);
        }
    }

    private static void PlaceAll(WorldState world, TickContext ctx, PowerOriginRules rules) =>
        world.SetPowerOrigins((world.PowerOrigins ?? new PowerOriginState([], [])) with { Artifacts = [.. world.PowerOrigins?.Artifacts ?? [], .. rules.Artifacts.Where(a => a.Arrival is null && !Study.StudyKits.Owns(world, a.Id) && !Study.StudyLegends.Owns(world, a.Id) && world.PowerOrigins?.Artifacts.Any(s => s.ArtifactId == a.Id) is not true).Select(a => Place(world, ctx, a))], Placed = true });

    /// <summary>Uma hora fora do mundo: a peça não envelhece nem o laço avança.</summary>
    private static void Wait(WorldState world, PowerArtifactState state)
    {
        var items = world.Invention!.Items;
        int i = items.FindIndex(x => x.Id == state.ItemId);
        items[i] = items[i] with { ExpiresTick = items[i].ExpiresTick + 1 };
        world.Invention.Touch();
        if (!state.Bonded) Put(world, state with { SinceTick = state.SinceTick + 1 });
    }

    private static bool Abandoned(WorldState world, CraftedItem item) =>
        world.FindHousehold(new HouseholdId(item.HouseholdId)) is not { } home
        || home.Members.All(m => world.FindNpc(m) is not { } n || !n.IsAlive && !WillReturn(n));

    /// <summary>A casa dona acabou: a peça fica onde ela era (ou onde caiu quem a portava), sem dono, para quem a achar.</summary>
    private static bool Forsake(WorldState world, TickContext ctx, PowerArtifactState state, CraftedItem item)
    {
        var at = world.FindHousehold(new HouseholdId(item.HouseholdId))?.Location ?? world.FindNpc(new NpcId(state.BearerId))?.CurrentLocation;
        if (at is not { } cell || !world.InventionRules!.Leavings.Enabled) return false;
        world.Invention!.LetGo(item.Id);
        world.Invention.PutLeaving(new Leaving(++world.Invention.LastLeavingId, cell.X, cell.Y, -1, -1, state.BearerId, ctx.CurrentTick, item.Id));
        return true;
    }

    private static PowerArtifactState Place(WorldState world, TickContext ctx, PowerArtifact artifact)
    {
        var home = world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).First();
        var at = artifact.Near is { } near ? PowerPlaces.Near(world, PowerFormTokens.Near(near).Value, artifact.Id, ground: true) : artifact.At;
        bool ground = at is not null && world.InventionRules!.Leavings.Enabled;
        var state = Made(world, ctx, artifact, ground ? -1 : home.Id.Value, home.City);
        var ledger = world.Invention!;
        if (ground) ledger.PutLeaving(new Leaving(++ledger.LastLeavingId, at!.Value.X, at.Value.Y, -1, -1, -1, ctx.CurrentTick, state.ItemId));
        ledger.Touch();
        return state;
    }

    /// <summary>#697: o objeto que chegou depois do começo entra na casa que o tem. Devolve o id da peça.</summary>
    internal static long Bring(WorldState world, TickContext ctx, PowerArtifact artifact, Household home, long makerId) =>
        Add(world, ctx, artifact, home.Id.Value, home.City, makerId);

    /// <summary>#697: o objeto que chegou depois do começo fica no chão, sem dono, para quem o achar.</summary>
    internal static (long Item, long Leaving) Drop(WorldState world, TickContext ctx, PowerArtifact artifact, CellCoord at)
    {
        long item = Add(world, ctx, artifact, -1, world.Households.OrderBy(h => h.Id.Value).FirstOrDefault()?.City ?? default, -1);
        var ledger = world.Invention!;
        ledger.PutLeaving(new Leaving(++ledger.LastLeavingId, at.X, at.Y, -1, -1, -1, ctx.CurrentTick, item));
        return (item, ledger.LastLeavingId);
    }

    private static long Add(WorldState world, TickContext ctx, PowerArtifact artifact, long household, CityId city, long makerId)
    {
        var state = Made(world, ctx, artifact, household, city, makerId);
        var origins = world.PowerOrigins ?? new PowerOriginState([], []);
        world.SetPowerOrigins(origins with { Artifacts = [.. origins.Artifacts, state] });
        return state.ItemId;
    }

    /// <summary>#697: o registro da chegada fica com a peça: é a causa do que ela fizer.</summary>
    internal static void Remember(WorldState world, long itemId, long eventId)
    {
        if (world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ItemId == itemId) is { } state) Put(world, state with { Event = eventId });
    }

    /// <summary>#697: a casa que tem a peça à mão (não caída nem fora do mundo) e desde quando a peça existe.</summary>
    internal static (Household Home, long BuiltTick)? HomeOf(WorldState world, PowerArtifactState state) =>
        GroundOf(world, state.ItemId) is null && !WithTheAway(world, state) && ItemOf(world, state.ItemId) is { } item
            && world.FindHousehold(new HouseholdId(item.HouseholdId)) is { IsEmpty: false } home ? (home, item.BuiltTick) : null;

    /// <summary>#697: a peça se gasta de vez (virou outra coisa).</summary>
    internal static void Spend(WorldState world, TickContext ctx, PowerArtifactState state)
    {
        Release(world, ctx, state, "virou outra");
        Remove(world, state.ItemId);
    }

    private static void Remove(WorldState world, long itemId)
    {
        var ledger = world.Invention!;
        ledger.LetGo(itemId);
        if (ledger.Items.RemoveAll(i => i.Id == itemId) > 0) ledger.Touch();
        var origins = world.PowerOrigins!;
        world.SetPowerOrigins(origins with { Artifacts = origins.Artifacts.Where(a => a.ItemId != itemId).ToList() });
    }

    // --- o laço ---

    private static void Bind(WorldState world, TickContext ctx, PowerArtifactState state, PowerArtifact rule, CraftedItem item, bool opening)
    {
        var home = world.FindHousehold(new HouseholdId(item.HouseholdId));
        if (state.Bonded || home is null && state.BearerId < 0) return;
        var bond = PowerFormTokens.Bond(rule.Bond).Value;
        var bearer = state.BearerId >= 0 ? world.FindNpc(new NpcId(state.BearerId)) : null;
        if (bearer is null)
        {
            // quem o tem na mão; senão o primeiro adulto da casa que o objeto aceitaria
            if (home is null) return;
            bearer = home.Members.OrderBy(m => world.Invention!.Holds(m.Value, item.Id) ? 0 : 1).ThenBy(m => m.Value)
                .Select(world.FindNpc).FirstOrDefault(n => n is { IsAlive: true } && n.AgeYears(world.CurrentDate) >= world.InventionRules!.Leavings.MinFetcherAgeYears
                    && (bond.Kind != PowerBondKind.Genotype || rule.Powers.All(p => HasGenotype(world, n, p))));
            if (bearer is null) return;
            state = state with { BearerId = bearer.Id.Value, SinceTick = ctx.CurrentTick };
            Put(world, state);
        }
        if (bond.Kind == PowerBondKind.Hours && ctx.CurrentTick - state.SinceTick < bond.Hours) return;
        var owned = world.CarrierOf(bearer.Id)?.PowerIds ?? [];
        var granted = rule.Powers.Where(p => !owned.Contains(p, StringComparer.Ordinal)).ToList();
        Put(world, state with { Granted = granted });
        if (opening && granted.Count > 0)
        {
            bool manifests = world.CarrierOf(bearer.Id) is not { IsManifested: true };
            ExtraordinaryStateSystem.Hold(world, bearer, granted, ctx.CurrentTick);
            world.Scheduler.Schedule(new ScheduledEvent(world.NextEventIdAndAdvance(), ctx.CurrentMs, PowerRealtimeSystem.SystemName, $"born|{bearer.Id.Value}|{ctx.CurrentMs}|{rule.Id}|{(manifests ? 1 : 0)}"));
            return;
        }
        foreach (string power in granted) ExtraordinaryStateSystem.Acquire(world, ctx, bearer, power, $"artifact:{rule.Id}", causeEventId: state.Event);
    }

    private static bool HasGenotype(WorldState world, Npc npc, string power) =>
        PowerGenome.Find(world, power) is { } locus && PowerGeneticsMechanic.HasAffectedGenotype(world, npc, locus);

    /// <summary>O objeto deixou a pessoa: o que ele deu vai junto, a não ser que o dado diga que fica.</summary>
    private static PowerArtifactState Release(WorldState world, TickContext ctx, PowerArtifactState state, string why)
    {
        if (state.BearerId < 0) return state;
        if (state.Granted is { } granted && RuleOf(world, state) is not { Keeps: true } && world.FindNpc(new NpcId(state.BearerId)) is { } bearer)
            foreach (string power in granted)
                if (!Inherit(world, state, power)) ExtraordinaryStateSystem.Lose(world, ctx, bearer, power, $"artifact:{state.ArtifactId}:{why}");
        var free = new PowerArtifactState(state.ItemId, state.ArtifactId) { Event = state.Event };
        Put(world, free);
        return free;
    }

    /// <summary>#1323: a casa leva a peça embora e a deixa no chão de <paramref name="at"/>, sem dono.</summary>
    internal static bool CastOut(WorldState world, TickContext ctx, PowerArtifactState state, CellCoord at)
    {
        if (!world.InventionRules!.Leavings.Enabled || ItemOf(world, state.ItemId) is not { } item) return false;
        long by = state.BearerId;
        Release(world, ctx, state, "largou");
        world.Invention!.LetGo(item.Id);
        world.Invention.PutLeaving(new Leaving(++world.Invention.LastLeavingId, at.X, at.Y, -1, -1, by, ctx.CurrentTick, item.Id));
        return true;
    }

    /// <summary>#825: outro objeto que a pessoa porta, e que já a aceitou, dá o mesmo poder? Então é ele que o dá daqui em diante.</summary>
    private static bool Inherit(WorldState world, PowerArtifactState leaving, string power)
    {
        foreach (var other in world.PowerOrigins!.Artifacts)
        {
            if (other.ItemId == leaving.ItemId || other.BearerId != leaving.BearerId || other.Granted is not { } gives || RuleOf(world, other)?.Powers.Contains(power) != true) continue;
            Put(world, other with { Granted = [.. gives, power] });
            return true;
        }
        return false;
    }

    /// <summary>Cada uso do que o objeto dá gasta a peça.</summary>
    internal static void Wear(WorldState world, TickContext ctx, Npc npc)
    {
        foreach (var state in world.PowerOrigins?.Artifacts ?? [])
        {
            if (state.BearerId != npc.Id.Value || !state.Bonded || RuleOf(world, state) is not { WearHoursPerUse: > 0 } rule) continue;
            var items = world.Invention!.Items;
            int i = items.FindIndex(x => x.Id == state.ItemId);
            if (i < 0) continue;
            items[i] = items[i] with { ExpiresTick = Math.Max(ctx.CurrentTick, items[i].ExpiresTick - rule.WearHoursPerUse) };
            world.Invention.Touch();
        }
    }

    // --- entre universos (#690) ---

    /// <summary>Casa de uma peça que ninguém tem em casa: está no corpo de um viajante sem casa aqui (ou, com espólio, no chão).</summary>
    private const long OnBody = -1;

    /// <summary>Os objetos que quem parte leva no corpo. Aqui eles ficam com o corpo dele, fora do mundo, até a volta.</summary>
    internal static List<CapsuleObject> Pack(WorldState world, NpcId id)
    {
        var packed = new List<CapsuleObject>();
        foreach (var state in world.PowerOrigins?.Artifacts ?? [])
            if (state.BearerId == id.Value && ItemOf(world, state.ItemId) is { } item)
                packed.Add(new CapsuleObject(state.ArtifactId, item.ExpiresTick - world.CurrentDate.TotalHours, item.QualityPm,
                    world.CurrentDate.TotalHours - state.SinceTick, RuleOf(world, state) is { Keeps: true }, state.Granted));
        return packed;
    }

    /// <summary>Quem chega traz os objetos que as leis daqui conhecem: o que deixou aqui é o mesmo, com a vida que lhe resta; o que perdeu lá, perdeu.
    /// <paramref name="known"/>: os que existiam de onde ele vem (dos outros, o daqui esperou por ele). Devolve os poderes de objetos que o
    /// esperaram aqui e os de objetos que não puderam vir.</summary>
    internal static (List<string> Waited, List<string> Left) Unpack(WorldState world, TickContext ctx, Npc npc, IReadOnlyList<CapsuleObject> objects, IReadOnlyList<string> known)
    {
        var (waited, left) = (new List<string>(), new List<string>());
        bool lawful = world.Extraordinary is { Enabled: true, Origins.Artifacts.Count: > 0 } && Problem(world) is null;
        var own = lawful ? world.PowerOrigins?.Artifacts.Where(a => a.BearerId == npc.Id.Value).ToList() ?? [] : [];
        foreach (var brought in objects)
        {
            if (!lawful || world.Extraordinary.Origins!.Artifacts.FirstOrDefault(a => a.Id == brought.ArtifactId) is not { } rule)
            {
                if (!brought.Keeps) left.AddRange(brought.Granted ?? []);
                continue;
            }
            int at = own.FindIndex(a => a.ArtifactId == brought.ArtifactId);
            var state = at >= 0 ? own[at] : PlaceOn(world, ctx, npc, rule);
            if (at >= 0) own.RemoveAt(at);
            var items = world.Invention!.Items;
            int i = items.FindIndex(x => x.Id == state.ItemId);
            items[i] = items[i] with { HouseholdId = npc.Household?.Value ?? OnBody, City = npc.City, ExpiresTick = ctx.CurrentTick + brought.LifeHours, QualityPm = brought.QualityPm };
            world.Invention.Touch();
            Put(world, state with { BearerId = npc.Id.Value, SinceTick = ctx.CurrentTick - brought.WornHours, Granted = brought.Granted });
        }
        foreach (var state in own)
            if (known.Contains(state.ArtifactId, StringComparer.Ordinal)) Remove(world, state.ItemId);
            else waited.AddRange(state.Granted ?? []);
        return (waited, left);
    }

    private static PowerArtifactState PlaceOn(WorldState world, TickContext ctx, Npc npc, PowerArtifact rule)
    {
        var state = Made(world, ctx, rule, OnBody, npc.City);
        var origins = world.PowerOrigins ?? new PowerOriginState([], []);
        world.SetPowerOrigins(origins with { Artifacts = [.. origins.Artifacts, state] });
        return state;
    }

    /// <summary>A peça em si, no livro das invenções.</summary>
    private static PowerArtifactState Made(WorldState world, TickContext ctx, PowerArtifact artifact, long householdId, CityId city, long makerId = -1)
    {
        var ledger = world.Invention!;
        var design = Design.Create(artifact.Parts, makerId, ctx.CurrentTick, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        long id = ledger.NextItemId++;
        ledger.Items.Add(new CraftedItem(id, design.Id, householdId, city, ctx.CurrentTick, ctx.CurrentTick + artifact.LifeHours, 1000));
        ledger.Touch();
        return new PowerArtifactState(id, artifact.Id);
    }

    // --- morte e furto ---

    /// <summary>Quem o portava morreu longe de casa: fica no chão com ele, para alguém achar, buscar ou levar. O que estava na mão de alguém não cai
    /// daqui: na do morto, vai no espólio com o resto (<see cref="Invention.Leavings"/>); na de outra pessoa da casa, segue com ela.</summary>
    internal static void Fall(WorldState world, TickContext ctx, Npc dead, long householdId, long heirId, long? cause)
    {
        foreach (var state in world.PowerOrigins?.Artifacts.Where(a => a.BearerId == dead.Id.Value).ToList() ?? [])
        {
            Release(world, ctx, state, "morreu");
            var ledger = world.Invention!;
            if (GroundOf(world, state.ItemId) is not null || ledger.HolderOf(state.ItemId) >= 0) continue;
            var at = dead.CurrentLocation;
            long id = ++ledger.LastLeavingId;
            ledger.PutLeaving(new Leaving(id, at.X, at.Y, householdId, heirId, dead.Id.Value, ctx.CurrentTick, state.ItemId));
            ctx.LogEvent(WorldEventKind.LeavingsLeft, $"{id}|{dead.Id.Value}|{householdId}|{heirId}|{at.X}|{at.Y}|0|{state.ItemId}", PowerRealtimeSystem.SystemName, cause);
        }
    }

    /// <summary>O objeto de maior valor que outra casa da cidade tem à mão do ladrão; nulo se não há, ou se ele não tem casa onde guardar.</summary>
    /// <param name="itemId">Só esta peça (a que o ladrão saiu para buscar, #164); 0 = a de maior valor.</param>
    internal static TheftTarget? Loot(WorldState world, Npc thief, long itemId = 0)
    {
        if (world.PowerOrigins is not { Artifacts.Count: > 0 } origins || thief.Household is not { } own) return null;
        TheftTarget? best = null;
        foreach (var state in origins.Artifacts)
        {
            if (itemId > 0 && state.ItemId != itemId) continue;
            if (RuleOf(world, state) is not { Value: > 0 } rule || (best?.Value ?? 0) >= rule.Value || GroundOf(world, state.ItemId) is not null
                || ItemOf(world, state.ItemId) is not { } item || item.HouseholdId == own.Value || item.City != thief.City
                || world.FindHousehold(new HouseholdId(item.HouseholdId)) is not { IsEmpty: false } home || PlaceOf(world, state) is not { } at) continue;
            var keeper = world.FindNpc(state.BearerId >= 0 ? new NpcId(state.BearerId) : home.Head);
            best = new TheftTarget(TheftTargetKind.Artifact, keeper, home, null, 0, 1, 0, rule.Value, at, ItemId: state.ItemId);
        }
        return best;
    }

    /// <summary>A peça dá poder (não é furtada como uma peça inventada qualquer, #164).</summary>
    internal static bool IsArtifact(WorldState world, long itemId)
    {
        if (world.PowerOrigins is not { Artifacts.Count: > 0 } origins) return false;
        foreach (var state in origins.Artifacts) if (state.ItemId == itemId) return true;
        return false;
    }

    /// <summary>Levado: a peça é da casa do ladrão desde já, e quem a portava perde o que ela dava.</summary>
    internal static (long Qty, long Value) Steal(WorldState world, TickContext ctx, Npc thief, in TheftTarget target)
    {
        long itemId = target.ItemId;
        if (thief.Household is not { } home || world.PowerOrigins?.Artifacts.FirstOrDefault(a => a.ItemId == itemId) is not { } state) return (0, 0);
        Release(world, ctx, state, "furto");
        world.Invention!.LetGo(itemId);
        world.Invention.GiveItem(itemId, home.Value, thief.City);
        return (1, target.Value);
    }
}
