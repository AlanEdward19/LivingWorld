using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>Uma foto: de quem é (nulo = ninguém, ou de quem não se sabe o rosto), o que se lê nela e há quantos dias saiu.</summary>
public sealed record StudyPicture(string Title, string Text, long? Who = null, bool Masked = false, int DaysAgo = 0);

/// <summary>Um mural na parede: a célula, para que lado ela olha, e os cartazes.</summary>
public sealed record StudyWall(int X, int Y, int TurnX, int TurnY);

/// <summary>Um objeto que é chave de portal, no chão dele.</summary>
public sealed record StudyKeyView(string Id, string Name, string Thing, int X, int Y, string To, string? Form);

/// <summary>#1371: tudo que no mundo mágico seria foto parada e se mexe: a do jornal, a do cartaz de procurado e a da moldura. Só leitura, e só o que esta pessoa acha: quem é de fora nada recebe.</summary>
public sealed record StudyPictures(
    string? Paper, IReadOnlyList<StudyPicture> Stories, IReadOnlyList<StudyPicture> Wanted, IReadOnlyList<StudyWall> Walls, IReadOnlyList<long> Portraits,
    IReadOnlyList<StudyKeyView> Keys, IReadOnlyList<int> KeyHours)
{
    private const int Front = 4, FromDoor = 2, ToDoor = 4;

    public static StudyPictures? Of(WorldState world, IReadOnlyList<StudyHidden> hidden)
    {
        if (world.PowerStudy is null || hidden.Count > 0 || StudyPeople.Rules(world) is not { Society: { } society } rules) return null;
        var keys = society.Portkeys is not { } ports ? [] : ports.Keys.SelectMany(k => new[] { Seen(k, k.From, k.ToName), Seen(k, k.To, k.FromName) }).ToList();
        StudyKeyView Seen(StudyPortkey key, CellCoord at, string to) => new(key.Id, society.Portkeys!.Name, key.Thing, at.X, at.Y, to, key.Form);
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        var stories = (world.PowerStudy.Commons?.News ?? []).AsEnumerable().Reverse().Take(Front)
            .Select(n => new StudyPicture("", n.Text, n.Who is { } id && world.FindNpc(new NpcId(id)) is not null ? id : null, DaysAgo: (int)(day - n.Tick / world.Calendar.HoursPerDay))).ToList();
        return new StudyPictures(society.Paper?.Name, society.Paper is null ? [] : stories,
            society.Gallery is { } gallery ? Sought(world, society, gallery) : [], society.Gallery is { } walls ? [.. Boards(world, walls)] : [],
            society.Gallery is { Portraits: > 0 and var most } ? Posed(world, rules, most) : [], keys, society.Portkeys?.Hours ?? []);
    }

    /// <summary>Quem o conselho procura: os acusados que ninguém prendeu ainda, e o que se esconde atrás de um nome.</summary>
    private static List<StudyPicture> Sought(WorldState world, StudySociety society, StudyGallery gallery)
    {
        var list = new List<StudyPicture>();
        if (StudyFigures.Of(world, Who.Lord) is { } lord && !world.IsHeld(lord.Id) && society.Figures?.Lord is { } figure)
            list.Add(new StudyPicture(gallery.Wanted, $"{(figure.Assumed.Length > 0 ? figure.Assumed : figure.Title)}. Ninguém sabe o rosto.", Masked: true));
        foreach (var charge in world.PowerStudy!.Commons?.Charges ?? [])
            if (world.FindNpc(new NpcId(charge.Accused)) is { IsAlive: true } npc && !world.IsHeld(npc.Id))
                list.Add(new StudyPicture(gallery.Wanted, $"{npc.Name}, por {PowerEffects.Find(world, charge.Power)?.Name ?? charge.Power}.", npc.Id.Value));
        return list;
    }

    /// <summary>Ao lado de cada porta que o dado diz, num pedaço de rua livre.</summary>
    private static IEnumerable<StudyWall> Boards(WorldState world, StudyGallery gallery)
    {
        foreach (var place in world.Workplaces.Where(w => !w.Closed && gallery.Walls.Contains(w.LocationType.Id)).OrderBy(w => w.Id.Value))
        {
            if (place.Building is not { } id || world.FindBuilding(id) is not { } building || PlayerGround.DoorOf(building) is not var (door, step)) continue;
            int outX = step.X - door.X, outY = step.Y - door.Y;
            for (int away = FromDoor; away <= ToDoor; away++)
            {
                if ((Free(away) ?? Free(-away)) is not { } at) continue;
                yield return new StudyWall(at.X, at.Y, outX, outY);
                break;
            }

            // a rua diante da fachada: livre, com a parede da própria loja atrás
            CellCoord? Free(int along)
            {
                var cell = new CellCoord(step.X + along * outY, step.Y + along * outX);
                return world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && PlayerGround.At(world, cell) is null
                    && PlayerGround.At(world, new CellCoord(cell.X - outX, cell.Y - outY)) is { } wall && wall.Building.Id == building.Id ? cell : null;
            }
        }
    }

    /// <summary>Quem está nas molduras: o grande mestre primeiro, e depois os mais velhos das escolas.</summary>
    private static IReadOnlyList<long> Posed(WorldState world, PowerStudyRules rules, int most) =>
        [.. StudyPeople.All(world, rules).Where(n => StudyPeople.Of(world, n.Id)?.School is not null && n.AgeYears(world.CurrentDate) >= 18)
            .OrderByDescending(n => StudyFigures.Is(world, n, Who.Head)).ThenByDescending(n => n.AgeYears(world.CurrentDate)).ThenBy(n => n.Id.Value).Take(most).Select(n => n.Id.Value)];

    public static StudyGarb? GarbOf(WorldState world, Npc npc) => StudyPeople.Rules(world) is { } rules ? StudyRobes.Portrait(world, rules, npc) : null;

    public static StudyGarb? Mask(WorldState world) => StudyPeople.Rules(world)?.Society is { } society ? StudyRobes.Masked(society) : null;
}
