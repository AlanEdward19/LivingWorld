using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Projection;

/// <summary>Ocupante projetado de um interior — id do NPC + andar/célula
/// locais, mesmo shape que <see cref="InteriorOccupancy"/> sem expor tipo de Domain cru. #722: <c>Power</c> é o mesmo
/// <c>power</c> de quem está na rua (ADR-0073), ausente em quem não porta poder.</summary>
public sealed record InteriorOccupant(
    NpcId Npc, FloorLevel Floor, CellCoord LocalCell, ActionType? Action = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Domain.Population.Appearance? Appearance = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? UsingObject = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? UsingUse = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.SocialView? Social = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Thought = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] OccupantMood? Mood = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.BodyView? Body = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Objects.SymptomReading>? Symptoms = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.OutfitView? Outfit = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Api.Visual.Catalogs.PowerVisual? Power = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Api.Visual.Catalogs.ThrownVisual? Thrown = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? HeldBy = null); // #1361: quem o leva nos braços

/// <summary>#316: <c>Outfit</c> é a roupa vestida (<c>{kind, name, color?, dirt 0-100+, condition 0-100}</c>); nula sem o catálogo de roupa. A troca aparece como o uso do guarda-roupa (<c>usingUse</c>) e o <c>kind</c> muda ao fim dele.</summary>
internal static class InteriorOutfit
{
    public static LivingWorld.Simulation.Objects.OutfitView? Of(WorldState world, Npc npc) => LivingWorld.Simulation.Objects.Wardrobe.View(world, npc, world.CurrentDate.TotalMilliseconds);
}

/// <summary>#320: <c>Body</c> é o corpo caído (<c>state: fainted</c>, pose do dado, ex. <c>fallen</c>) ou quem acode (<c>aiding</c>, <c>with</c> = quem caiu, pose <c>kneel</c>); <c>Symptoms</c> são os sintomas sentidos agora
/// (<c>{id, name, intensity 0-100}</c>), só os acima de 0. Os dois somem (nulos) quando não há nada.</summary>
internal static class InteriorBody
{
    public static LivingWorld.Simulation.Objects.BodyView? Of(WorldState world, Npc npc) => LivingWorld.Simulation.Fire.FireRescue.HeldView(world, npc) ?? LivingWorld.Simulation.Objects.Fainting.ViewOf(world, npc) ?? LivingWorld.Simulation.Fire.FireCrew.ViewOf(world, npc) ?? LivingWorld.Simulation.Emergencies.EmergencyOffers.BodyOf(world, npc) ?? LivingWorld.Simulation.Population.Family.ChildCare.ViewOf(world, npc);

    public static IReadOnlyList<LivingWorld.Simulation.Objects.SymptomReading>? SymptomsOf(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Objects.BodySymptoms.Readings(world, npc, world.CurrentDate.TotalMilliseconds);
}

/// <summary>#271: o humor de quem está no interior, como o motor o diz (a emoção dominante do catálogo de humor: nome, ícone e cor); o cliente o desenha sobre a cabeça, sem regra própria.</summary>
public sealed record OccupantMood(string Name, string Icon, string? Color);

/// <summary><see
/// cref="Occupants"/> lista todo NPC vivo com <see cref="Npc.Interior"/> apontando para
/// este prédio — <see cref="OccupancyModeled"/> passa a <c>true</c> agora que existe dado real
/// por trás.</summary>
public sealed record InteriorSnapshot(BuildingId Id, CityId City, int BuildingTypeId, bool OccupancyModeled, IReadOnlyList<InteriorOccupant> Occupants,
    BuildingLayout Layout,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] InteriorObjects? Objects = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FloorRooms>? Rooms = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] InteriorPaint? Paint = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PieceInUse>? InUse = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Objects.DoorView>? Doors = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Elevator = null) // #1369: a caixa da escada é um elevador
{
    /// <summary>#1365: as janelas que o morador abriu ou fechou; ausente = as da casa de sempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Observable.WindowLook>? Windows { get; init; }
}

/// <summary>#325: <c>Doors</c> são as portas do prédio e o estado de cada uma (<c>{floor, a, b, front, state: open|closed|locked, why?}</c>; <c>a</c>/<c>b</c> é a aresta local, como em <c>rooms[].doors</c>; <c>front</c> é a da rua).
/// O cliente desenha a folha aberta ou fechada onde o motor diz; ausente sem o bloco <c>DayPlan.rhythm.doors</c> no dado.</summary>
internal static class InteriorDoors
{
    public static IReadOnlyList<LivingWorld.Simulation.Objects.DoorView>? Of(WorldState world, Building building) => LivingWorld.Simulation.Objects.Doors.View(world, building);
}

/// <summary>#306: uma peça da mobília (índice, como em <c>lights</c>) com um uso do catálogo acontecendo AGORA (a fase de fazer, não a de ir até ela) e qual uso.
/// O cliente liga o efeito do uso (vapor do banho, fumaça do fogão, tela da TV) só enquanto o motor o diz.</summary>
public sealed record PieceInUse(int Piece, string Use);

/// <summary>#264: a pintura que o morador deu ao piso (<c>kind: floor</c>, célula em <c>x,y</c>) e às paredes (<c>wall</c>, aresta de <c>x,y</c> a <c>bx,by</c>); <c>Colors</c> é o hex de cada tinta. Só o que foi pintado.</summary>
public sealed record InteriorPaint(IReadOnlyList<PaintMark> Marks, IReadOnlyDictionary<string, string> Colors);

/// <summary>Peça de mobília: id do catálogo + índice de variação determinístico (ADR-0034). O cliente compartilha mesh/material por (Id, Variation).</summary>
/// <summary>#237: <c>Floor</c>, <c>Cell</c> (local da planta) e <c>Facing</c> (graus em torno de Y, fundo da peça para a parede) são o lugar que o motor deu à peça
/// (<see cref="LivingWorld.Simulation.Objects.HomeFurniture"/>); o cliente desenha ali. Sem <c>Cell</c> a peça não coube sem fechar o caminho (não se desenha).</summary>
public sealed record PlacedObject(string Id, int Variation,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Floor = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CellCoord? Cell = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Facing = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Lit = null);

/// <summary>Objetos do interior (#47 fatia 1): o catálogo do cenário e a mobília do tipo do prédio, em ordem. Ausente = mundo sem <c>Objects</c>
/// (o cliente cai no <c>assets.json</c>).</summary>
public sealed record InteriorObjects(int Format, IReadOnlyList<LivingWorld.Domain.Objects.ObjectDescriptor> Catalog, IReadOnlyList<PlacedObject> Furniture)
{
    /// <summary>#1505: por andar, as cores do estilo da casa: por material (<c>wood</c>) ou por modelo e material (<c>sofa.fabric</c>); nulo = as do catálogo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<IReadOnlyDictionary<string, string>>? Styles { get; init; }
}

public static class InteriorProjector
{
    /// <summary>Só os ocupantes (sem a planta): o que o delta de interior compara a cada tick. Nulo se o prédio não existe.</summary>
    public static IReadOnlyList<InteriorOccupant>? BuildOccupants(WorldState world, BuildingId buildingId)
    {
        var building = world.Buildings.FirstOrDefault(b => b.Id == buildingId);
        if (building is null) return null;
        var plan = BuildingLayoutGenerator.Generate(building);
        return world.Npcs
            .Where(n => n.IsAlive && n.Interior is { } interior && interior.Building == buildingId && IsInside(plan, interior))
            .Select(n => new InteriorOccupant(n.Id, n.Interior!.Floor, n.Interior!.LocalCell, LivingWorld.Simulation.Players.Talks.ShownAction(world, n), n.Appearance, UsingObjectOf(world, building, n), UsingUseOf(world, building, n), SocialOf(world, n), ThoughtOf(world, n), MoodOf(world, n), InteriorBody.Of(world, n), InteriorBody.SymptomsOf(world, n), InteriorOutfit.Of(world, n), Catalogs.PowerVisual.Of(world, n.Id), Catalogs.ThrownVisual.Of(world, n), LivingWorld.Simulation.Players.LiftedPeople.BearerOf(world, n)?.Id.Value))
            .Concat(Dead(world, buildingId)).Concat(Waked(world, buildingId))
            .ToArray();
    }

    /// <summary>#1188: quem morreu aqui dentro e ainda não foi levado: no chão, na célula em que caiu.</summary>
    private static IEnumerable<InteriorOccupant> Dead(WorldState world, BuildingId buildingId) =>
        from body in world.LyingDead ?? []
        where body.Inside?.Building == buildingId
        let npc = world.FindNpc(new NpcId(body.NpcId))
        where npc is not null
        select new InteriorOccupant(npc.Id, body.Inside!.Floor, body.Inside.LocalCell, null, npc.Appearance,
            Body: new LivingWorld.Simulation.Objects.BodyView("dead", LivingWorld.Domain.Objects.Gendered.Pick("Morto", "Morta", npc.Sex), "fallen", null), Outfit: InteriorOutfit.Of(world, npc));

    /// <summary>#1461: quem está sendo velado aqui dentro.</summary>
    private static IEnumerable<InteriorOccupant> Waked(WorldState world, BuildingId buildingId) =>
        from burial in (world.Burials ?? []).Concat(world.Graves ?? [])
        where burial.Stage != LivingWorld.Domain.Population.BurialStage.Grave && burial.Inside?.Building == buildingId
        let npc = world.FindNpc(new NpcId(burial.NpcId))
        where npc is not null
        select new InteriorOccupant(npc.Id, burial.Inside!.Floor, burial.Inside.LocalCell, null, npc.Appearance,
            Body: new LivingWorld.Simulation.Objects.BodyView("dead", burial.Stage switch
            {
                LivingWorld.Domain.Population.BurialStage.Wake => "No velório",
                LivingWorld.Domain.Population.BurialStage.Carried => LivingWorld.Domain.Objects.Gendered.Pick("Morto", "Morta", npc.Sex),
                _ => "Restos",
            }, "fallen", null), Outfit: InteriorOutfit.Of(world, npc));

    /// <summary>#223: quem trabalha no campo em volta do prédio (posto fora da planta) não é ocupante do interior.</summary>
    private static bool IsInside(BuildingLayout layout, LivingWorld.Domain.Population.InteriorOccupancy interior) =>
        interior.Floor.Value >= 0 && interior.Floor.Value < layout.FloorLayouts.Count
        && layout.FloorLayouts[interior.Floor.Value].Cells.Any(c => c.Cell == interior.LocalCell);

    public static Result<InteriorSnapshot> Build(WorldState world, BuildingId buildingId)
    {
        var building = world.Buildings.FirstOrDefault(b => b.Id == buildingId);
        if (building is null) return Result<InteriorSnapshot>.Fail($"prédio {buildingId} não encontrado");

        var layout = BuildingLayoutGenerator.Generate(building);
        var occupants = world.Npcs
            .Where(n => n.IsAlive && n.Interior is { } interior && interior.Building == buildingId && IsInside(layout, interior))
            .Select(n => new InteriorOccupant(n.Id, n.Interior!.Floor, n.Interior!.LocalCell, LivingWorld.Simulation.Players.Talks.ShownAction(world, n), n.Appearance, UsingObjectOf(world, building, n), UsingUseOf(world, building, n), SocialOf(world, n), ThoughtOf(world, n), MoodOf(world, n), InteriorBody.Of(world, n), InteriorBody.SymptomsOf(world, n), InteriorOutfit.Of(world, n), Catalogs.PowerVisual.Of(world, n.Id), Catalogs.ThrownVisual.Of(world, n), LivingWorld.Simulation.Players.LiftedPeople.BearerOf(world, n)?.Id.Value))
            .Concat(Dead(world, buildingId)).Concat(Waked(world, buildingId))
            .ToArray();

        return Result<InteriorSnapshot>.Ok(new InteriorSnapshot(building.Id, building.City, building.BuildingTypeId, OccupancyModeled: true, occupants,
            layout, BuildObjects(world, building), Laid(LivingWorld.Simulation.Cities.BuildingRooms.Of(building, world.ObjectCatalog).Floors, world.ObjectCatalog?.Rooms, StylesOf(world, building)), PaintOf(world, building),
            InUsePieces(world, building.Id) is { Count: > 0 } inUse ? inUse : null, InteriorDoors.Of(world, building),
            world.ObjectCatalog?.Rooms?.HasElevator(layout.Floors) == true ? true : null)
        { Windows = building.Edit?.Windows is { Count: > 0 } windows ? Observable.HomeLooks.WindowsOf(windows) : null });
    }

    /// <summary>Id do primeiro objeto da mobília do tipo de prédio que atende à ação do NPC e que ele pode usar (mesma regra do motor,
    /// <see cref="LivingWorld.Simulation.Objects.ObjectUse.Serving"/>). Nulo sem catálogo: o cliente fica com a pose da ação (ADR-0037).</summary>
    private static string? UsingObjectOf(WorldState world, Building building, Npc npc)
    {
        // #255: quem usa uma peça do catálogo (banho, vaso, TV) aparece nela, com a pose e o lugar do uso
        if (npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action, Use: { } use } task && task.Building == building.Id.Value
            && LivingWorld.Simulation.Objects.ObjectUsage.Resolve(world, task.Building, task.Piece, use) is { IsSuccess: true } resolved)
            return resolved.Value!.Descriptor.Id;
        if (LivingWorld.Simulation.Cities.WorkPosts.At(world, building, npc) is { } post) return post.Object; // #1369: a mesa, o balcão ou a máquina em que trabalha
        if (LivingWorld.Simulation.Objects.SleepPlace.Of(world, building, npc) is { } bed) return bed.Descriptor.Id; // #314: quem dorme aparece na peça em que o motor o deitou (a cama comprada, o sofá), não na primeira cama do tipo de prédio
        if (npc.CurrentAction == ActionType.Sleep && world.ObjectCatalog?.FamilyBedsFor(building) is not null) return null; // #516: com a cama de cada um, quem está fora das peças de dormir dorme no chão, e não na cama de outro
        return world.ObjectCatalog is { } catalog && npc.CurrentAction is { } action
            ? LivingWorld.Simulation.Objects.ObjectUse.Serving(world, catalog, building, action, npc)?.Id
            : null;
    }

    /// <summary>#306: as peças (índice na mobília) em uso agora neste prédio — alguém, jogador ou não, na fase de fazer de um uso do catálogo —, em ordem de peça e uso; vazio sem nenhuma.</summary>
    public static IReadOnlyList<PieceInUse> InUsePieces(WorldState world, BuildingId buildingId)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        List<PieceInUse>? found = null;
        foreach (var n in world.AliveNpcIndex.Alive)
            if (n.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action, Doing: true, Use: { } use } task && task.Building == buildingId.Value && now < task.UntilMs)
                (found ??= []).Add(new PieceInUse(task.Piece, use));
        if (found is null) return [];
        found.Sort((a, b) => a.Piece != b.Piece ? a.Piece.CompareTo(b.Piece) : string.CompareOrdinal(a.Use, b.Use));
        return found;
    }

    /// <summary>#258: as peças (índice na mobília) com a luz ligada neste prédio, em ordem; vazio sem nenhuma.</summary>
    public static IReadOnlyList<int> LitPieces(WorldState world, BuildingId buildingId) =>
        world.Lights is not { } ledger ? [] : ledger.On.Where(l => l.Building == buildingId.Value).Select(l => l.Piece).OrderBy(p => p).ToArray();

    /// <summary>#255: o id do uso do catálogo em curso (o cliente acha a pose e o lugar no descritor); nulo fora de um uso. #314: quem cochila no sofá tem o uso do assento
    /// (a pose sentada, recostada); na cama, nulo (o ponto de uso de dormir deita o corpo).</summary>
    private static string? UsingUseOf(WorldState world, Building building, Npc npc) =>
        npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action, Use: { } use } ? use
        : LivingWorld.Simulation.Objects.SleepPlace.Of(world, building, npc) is { IsBed: false } doze ? doze.Use.Id
        : LivingWorld.Simulation.Cities.WorkPosts.At(world, building, npc)?.Use;

    private static string? ThoughtOf(WorldState world, Npc npc) => LivingWorld.Simulation.Players.PlayerTasks.ThoughtOf(world, npc);

    /// <summary>#271: a emoção dominante do catálogo de humor (nome, ícone, cor); nulo sem catálogo.</summary>
    private static OccupantMood? MoodOf(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (LivingWorld.Simulation.Objects.MoodMechanic.EmotionOf(world, npc, now) is not { } e) return null;
        var look = LivingWorld.Simulation.Objects.SocialInteractions.Shaken(world, npc, now) is null ? null : world.ObjectCatalog?.Social?.Mood?.StruckLook; // #1426: o golpe recente troca a palavra, o ícone e a cor
        return new OccupantMood(LivingWorld.Simulation.Objects.SocialInteractions.Said(world, npc, now) ?? e.Name, look?.Icon ?? e.Icon, look?.Color ?? e.Color);
    }

    /// <summary>#259: a interação social em curso do ocupante (com quem, o gesto, a fase): o cliente o vira para o outro e toca o gesto; nulo fora de uma.</summary>
    private static LivingWorld.Simulation.Objects.SocialView? SocialOf(WorldState world, Npc npc) =>
        npc.BodyTask is { Action: LivingWorld.Simulation.Objects.SocialInteractions.Action } task ? LivingWorld.Simulation.Objects.SocialInteractions.ViewOf(world, task) : null;

    private static InteriorPaint? PaintOf(WorldState world, Building building)
    {
        if (building.Edit is not { Paints.Count: > 0 } edit || world.ObjectCatalog?.Home is not { } home) return null;
        var colors = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var mark in edit.Paints)
            if (home.Paint(mark.Paint) is { } paint) colors[paint.Id] = paint.Color;
        return new InteriorPaint(edit.Paints, colors);
    }

    /// <summary>#1369: cada cômodo com o piso que o cenário deu ao tipo dele (<c>Rooms.kinds[].floor</c>).</summary>
    private static IReadOnlyList<FloorRooms> Laid(IReadOnlyList<FloorRooms> floors, RoomCatalog? catalog, IReadOnlyList<LivingWorld.Simulation.Packs.Presentation.PresentationHouseStyle> styles)
    {
        if (styles.Count == 0 && (catalog is null || catalog.Kinds.All(k => k.Floor is null))) return floors;
        return [.. floors.Select((f, floor) => f with { Rooms = [.. f.Rooms.Select(r => r with
        {
            Floor = styles.Count > 0 && r.Kind is { } own && styles[floor].Floors.TryGetValue(own, out var laid) ? laid : catalog?.Kinds.FirstOrDefault(k => k.Id == r.Kind)?.Floor,
            Wall = styles.Count > 0 && r.Kind is { } painted ? styles[floor].Walls.GetValueOrDefault(painted) : null,
        })] })];
    }

    private static IReadOnlyList<LivingWorld.Simulation.Packs.Presentation.PresentationHouseStyle> StylesOf(WorldState world, Building building) =>
        LivingWorld.Simulation.Objects.HouseStyles.Of(world, building, LivingWorld.Simulation.Cities.BuildingRooms.Of(building, world.ObjectCatalog).Floors);

    private static InteriorObjects? BuildObjects(WorldState world, Building building)
    {
        if (world.ObjectCatalog is not { } catalog) return null;
        // camas de hospedagem: uma por vaga de moradia, só em prédio com receita de hospedagem (o mesmo número do marcador da cidade)
        int lodgingBeds = world.CityCatalog.BuildingRecipes.TryGetValue(building.BuildingTypeId, out var recipe) && recipe.Lodging is not null
            ? LivingWorld.Simulation.Cities.DwellingCapacity.Of(world, building) : 0;
        var furniture = LivingWorld.Simulation.Objects.HomeFurniture.Of(building, catalog, lodgingBeds)
            .Select((piece, i) => piece.Spot is { } spot
                ? new PlacedObject(piece.Id, piece.Variation, spot.Floor, spot.Cell, spot.Facing, world.LightIsOn(building.Id.Value, i) ? true : null) // #258: a luz ligada, como o motor a guarda
                : new PlacedObject(piece.Id, piece.Variation))
            .ToList();
        var served = LivingWorld.Simulation.Objects.HomeRepair.Served(world, catalog.Objects);
        if (building.Position is { } origin && world.Households.Any(h => h.Dwelling == building.Id && !h.IsEmpty)
            && LivingWorld.Simulation.Objects.HomeStorage.Of(world, building) is { Piece: null } sack) // #1451: a casa sem móvel de guardar guarda a comida num saco no chão
        {
            furniture.Add(new PlacedObject(sack.Id, 0, sack.Floor, new CellCoord(sack.Cell.X - origin.X, sack.Cell.Y - origin.Y), 0));
            served = [.. served, LivingWorld.Simulation.Objects.HomeStorage.Sack];
        }

        return new InteriorObjects(catalog.Format, LivingWorld.Simulation.Objects.ObjectLooks.Dressed(served), furniture) { Styles = StylesOf(world, building) is { Count: > 0 } styles ? [.. styles.Select(s => s.Pieces)] : null }; // #427: a peça que se conserta mostra o uso de consertar
    }
}
