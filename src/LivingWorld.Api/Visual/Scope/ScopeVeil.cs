using LivingWorld.Api.Visual.Layers;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Study;

namespace LivingWorld.Api.Visual.Scope;

/// <summary>#1371: o que um corpo que não pode saber do bairro escondido (<c>Extraordinary.Study.Hidden</c>) recebe da cena: tudo, menos o que está lá dentro. A cena inteira é a de
/// todos; aqui ela é coberta para uma conexão só, e o delta sai da diferença entre duas cenas já cobertas, então quem entra no bairro some e quem sai aparece inteiro. Quem
/// assiste sem corpo, quem é do povo e o mundo sem o bloco não passam por aqui.</summary>
public sealed class ScopeVeil
{
    private readonly WorldState _world;
    private readonly NpcId _viewer;
    private IReadOnlyList<StudyHidden> _places;
    private LivingScopeState? _whole;
    private LivingScopeState _shown;

    private ScopeVeil(WorldState world, NpcId viewer, IReadOnlyList<StudyHidden> places, LivingScopeState whole) =>
        (_world, _viewer, _places, _whole, _shown) = (world, viewer, places, whole, Cover(whole, places));

    /// <summary>A última atualização que esta conexão já contou.</summary>
    public long Sequence { get; private set; }

    /// <summary>Os lugares que este corpo não acha agora; vazio para quem vê tudo.</summary>
    public static IReadOnlyList<StudyHidden> PlacesFor(WorldState world, long? viewer) =>
        viewer is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true } npc ? StudyVeil.HiddenFrom(world, npc) : [];

    public static bool Covers(IReadOnlyList<StudyHidden> places, CellCoord cell)
    {
        for (int i = 0; i < places.Count; i++) if (places[i].Has(cell)) return true;
        return false;
    }

    /// <summary>O prédio fica num lugar que este corpo não acha.</summary>
    public static bool CoversBuilding(WorldState world, long? viewer, long building) =>
        PlacesFor(world, viewer) is { Count: > 0 } places && world.FindBuilding(new BuildingId(building))?.Position is { } at && Covers(places, at);

    /// <summary>A ficha como o corpo deste jogador pode ler: nula se é de algo que está num lugar que ele não acha, e sem o emprego, os vínculos e a história de lá.</summary>
    public static EntityInspection? Read(WorldState world, string playerId, EntityInspection? file)
    {
        if (file is null || LivingWorld.Simulation.Players.PlayerCommands.ControlledBy(world, playerId) is not { } npc || StudyVeil.HiddenFrom(world, npc) is not { Count: > 0 } places) return file;
        CellCoord? at = file.State switch
        {
            NpcEntityState s => world.FindNpc(s.Npc.Id)?.CurrentLocation,
            BuildingEntityState s => world.FindBuilding(new BuildingId(s.Id))?.Position,
            WorkplaceEntityState s => s.Location,
            HouseholdEntityState s => s.Location,
            CropEntityState s => s.Crop.Plot,
            AnimalEntityState s => s.Animal.Position,
            ObjectEntityState s => s.Object.Location,
            LeavingEntityState s => s.Leaving.Location,
            WorkEntityState s => s.Work.Location,
            WellEntityState s => s.Well.Location,
            EntityEventView s => s.Location,
            _ => null,
        };
        if ((at is { } cell && Covers(places, cell)) || (file.State is EntityEventView told && Told.Contains(told.Kind))) return null;
        return file with
        {
            State = file.State is NpcEntityState { Npc.Employment: { } job } person && Shut("workplace", job.Id.Value.ToString()) ? person with { Npc = person.Npc with { Employment = null }, Observable = null } : file.State,
            Links = [.. file.Links.Where(l => !Shut(l.Kind, l.Id))],
            RecentEvents = [.. file.RecentEvents.Where(e => !Told.Contains(e.Kind) && (e.Location is not { } where || !Covers(places, where)))],
        };

        bool Shut(string kind, string id) => long.TryParse(id, out long number) && kind switch
        {
            "building" => world.FindBuilding(new BuildingId(number))?.Position,
            "workplace" => world.FindWorkplace(new WorkplaceId(number))?.Location,
            "household" => world.FindHousehold(new HouseholdId(number))?.Location,
            _ => null,
        } is { } where && Covers(places, where);
    }

    /// <summary>A conexão de um corpo num mundo com lugar escondido: a cena coberta (ou inteira, se ele sabe) e o véu, que confere a cada atualização se isso mudou. Sem véu para
    /// quem só assiste e para o mundo sem lugar escondido.</summary>
    public static (object? Payload, ScopeVeil? Veil) Open(WorldState world, long? viewer, object? payload, long sequence)
    {
        if (viewer is not { } id || !StudyVeil.Any(world) || world.FindNpc(new NpcId(id)) is null || SceneOf(payload) is not { } scene) return (payload, null);
        var places = PlacesFor(world, viewer);
        var veil = new ScopeVeil(world, new NpcId(id), places, scene) { Sequence = sequence };
        if (places.Count == 0) return (payload, veil);
        return (payload switch
        {
            CitySnapshot city => city with
            {
                Residents = [.. city.Residents.Where(r => !Covers(places, r.Location))],
                Buildings = [.. city.Buildings.Where(b => !Covers(places, b.Location))],
                LivingState = veil._shown,
            },
            GlobalSnapshot map => map with
            {
                ExternalNpcs = [.. map.ExternalNpcs.Where(n => !Covers(places, n.Location))],
                Layers = map.Layers.ToDictionary(l => l.Key, l => l.Value.Payload is IEnumerable<StreetCellView> roads ? LayerBuildResult.Available(roads.Where(r => !Covers(places, r.Cell)).ToList()) : l.Value),
                LivingState = veil._shown,
            },
            _ => payload,
        }, veil);
    }

    /// <summary>O estado vivo que o retrato carrega; nulo se ele não tem (o interior).</summary>
    public static LivingScopeState? SceneOf(object? payload) => payload switch { CitySnapshot city => city.LivingState, GlobalSnapshot map => map.LivingState, _ => null };

    /// <summary>A mesma atualização, só com o que este corpo pode ver mudar. Nulo = já contada, ou ele acaba de deixar de saber: aí a cena é relida e a próxima atualização mostra ao
    /// cliente a lacuna, e ele pede um retrato novo. O mesmo se faltou alguma (a fila encheu).</summary>
    public VisualDeltaEnvelope<object?>? Next(VisualDeltaEnvelope<object?> delta, Func<(LivingScopeState Scene, long Sequence)?> now)
    {
        if (delta.ToCursor.Sequence <= Sequence || delta.Payload is not ScopeTickDelta change) return null;
        bool knew = _places.Count == 0;
        if (_world.FindNpc(_viewer) is { } npc) _places = StudyVeil.HiddenFrom(_world, npc); // passou a saber (ou entrou lá) no meio do jogo, ou perdeu quem lhe contava
        if (knew && _places.Count == 0) // sabe de tudo: a de todos, sem conta nenhuma
        {
            (_whole, Sequence) = (null, delta.ToCursor.Sequence);
            return delta;
        }
        if (_whole is null || delta.FromCursor.Sequence != Sequence)
        {
            if (now() is not { } fresh) return null;
            (_whole, Sequence) = fresh;
            _shown = Cover(_whole, _places);
            return knew ? null : delta with { Payload = ScopeTickDelta.Empty(change.Tick) };
        }
        Sequence = delta.ToCursor.Sequence;
        _whole = LivingDeltaReducer.Apply(_whole, change);
        var before = _shown;
        _shown = Cover(_whole, _places);
        return delta with { Payload = ScopeDeltaBuilder.Diff(change.Tick, before, _shown) };
    }

    /// <summary>Notícia do povo que este corpo, sendo de fora, ouviria só de boca: não chega a ele. O que ele viu, sim, e a magia feita em público corre como qualquer boato.</summary>
    public static bool Hushes(WorldState world, Npc npc, WorldEventKind kind, int hops) =>
        hops > 0 && kind != WorldEventKind.PowerSecretBroken && Told.Contains(kind) && StudyVeil.HiddenFrom(world, npc).Count > 0;

    private static readonly WorldEventKind[] Told =
        [WorldEventKind.PowerLessonHeld, WorldEventKind.PowerSecretBroken, WorldEventKind.PowerSecretErased, WorldEventKind.PotionBrewed, WorldEventKind.PotionDrunk, WorldEventKind.SpellBackfired,
            WorldEventKind.PowerSchoolEntered, WorldEventKind.PowerExamHeld, WorldEventKind.PowerTrialHeld, WorldEventKind.PowerCircleJoined, WorldEventKind.PowerCupWon, WorldEventKind.PowerMatchPlayed, WorldEventKind.PowerCurseCaught,
            WorldEventKind.PowerSchoolFounded, WorldEventKind.PowerSchoolFell];

    internal static LivingScopeState Cover(LivingScopeState scene, IReadOnlyList<StudyHidden> places)
    {
        if (places.Count == 0) return scene;
        var shut = scene.Buildings.Where(b => Covers(places, b.Location)).Select(b => b.Id.Value).ToHashSet();
        var shops = scene.BuildingStates.Where(b => shut.Contains(b.BuildingId) && b.WorkplaceId is not null).Select(b => b.WorkplaceId!.Value).ToHashSet();
        bool In(CellCoord cell) => Covers(places, cell);
        return scene with
        {
            Npcs = [.. scene.Npcs.Where(n => !In(n.Location)).Select(Outside)],
            Buildings = [.. scene.Buildings.Where(b => !In(b.Location))],
            BuildingStates = [.. scene.BuildingStates.Where(b => !shut.Contains(b.BuildingId))],
            Processes = [.. scene.Processes.Where(p => p.Location is not { } at || !In(at))],
            Events = [.. scene.Events.Where(e => !Told.Contains(e.Kind) && (e.Location is not { } at || !In(at)))],
            Crops = [.. scene.Crops.Where(c => !In(c.Plot))],
            Animals = [.. scene.Animals.Where(a => !In(a.Position))],
            Leavings = [.. scene.Leavings.Where(l => !In(l.Location))],
            Objects = [.. scene.Objects.Where(o => o.Location is not { } at || !In(at))],
            Lying = [.. scene.Lying.Where(l => !In(new CellCoord((int)Math.Floor(l.X), (int)Math.Floor(l.Y))))],
            Roads = [.. scene.Roads.Where(r => !In(r.Cell))],
            Works = [.. scene.Works.Where(w => !In(w.Location))],
            Wells = [.. scene.Wells.Where(w => !In(w.Location))],
            Fairs = [.. scene.Fairs.Where(f => !In(f.Location))],
            Cars = [.. scene.Cars.Where(c => !In(c.Location))],
            Fires = [.. scene.Fires.Where(f => !In(f.Location))],
        };

        // quem vai para lá sai de casa como quem vai a qualquer lugar: o caminho acaba na beira, e o destino não é dito
        NpcVisual Outside(NpcVisual npc)
        {
            bool bound = npc.Route is { Count: > 0 } route && route.Any(In)
                || npc.ActionTarget is { } target && long.TryParse(target.Id, out long id) && (target.Kind == "workplace" ? shops : target.Kind == "building" ? shut : []).Contains(id);
            return bound
                ? npc with { ActionTarget = null, Intent = null, IntentTarget = null, IntentKey = null, Route = npc.Route is { } way ? [.. way.TakeWhile(c => !In(c))] : null }
                : npc;
        }
    }
}
