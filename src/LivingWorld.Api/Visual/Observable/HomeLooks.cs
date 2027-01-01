using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#1365: uma parede de fora com a janela aberta ou fechada pelo morador (aresta local da planta, como em <c>groundWalls</c>).</summary>
public sealed record WindowLook(int Floor, CellCoord A, CellCoord B, bool Open);

/// <summary>#1365: o que o morador mudou na cara da casa: a forma e a cor do telhado (nulas = as de sempre) e as janelas.</summary>
public sealed record BuildingLookVisual(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Form,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Color,
    ValueList<WindowLook> Windows);

/// <summary>#1365: a obra do morador vista da rua: a planta com o que ele ampliou e os andares que levantou, o telhado e as janelas. A casa sem obra não passa por aqui.</summary>
public static class HomeLooks
{
    private static readonly ConcurrentDictionary<(long, int, int, BuildingShape?, string), BuildingPlan> Plans = new();

    public static BuildingPlan Plan(Building building, int orientation, HomeEdit edit)
    {
        if (Plans.Count > 5_000) Plans.Clear();
        var works = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{edit.Storeys}|{edit.Stair?.X},{edit.Stair?.Y}");
        foreach (var cell in edit.Cells) works.Append(CultureInfo.InvariantCulture, $"|{cell.X},{cell.Y}");
        return Plans.GetOrAdd((building.Id.Value, building.BuildingTypeId, orientation, building.Shape, works.ToString()), _ =>
        {
            var layout = HomeEditor.ApplyLayout(BuildingLayoutGenerator.Generate(building.Id, building.BuildingTypeId, orientation, building.Shape), edit,
                BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId));
            var ground = layout.FloorLayouts[0];
            return new BuildingPlan(layout.Floors, new ValueList<FootprintCell>(ground.Cells.ToArray()), new ValueList<WallSegment>((ground.Walls ?? []).ToArray()), new ValueList<WallSegment>((ground.Doors ?? []).ToArray()));
        });
    }

    /// <summary>O telhado e as janelas mudadas; o anterior quando nada mudou, nulo sem mudança nenhuma.</summary>
    public static BuildingLookVisual? Of(WorldState world, Building building, BuildingLookVisual? previous)
    {
        if (building.Edit is not { } edit || (edit.Roof is null && edit.Windows is not { Count: > 0 })) return null;
        var roof = world.ObjectCatalog?.Home?.Build.Roof(edit.Roof);
        var look = new BuildingLookVisual(roof?.Form, roof?.Color, WindowsOf(edit.Windows ?? []));
        return look == previous ? previous : look;
    }

    public static ValueList<WindowLook> WindowsOf(IEnumerable<WindowEdit> windows) =>
        new(windows.Select(w => new WindowLook(w.Floor, new CellCoord(w.AX, w.AY), new CellCoord(w.BX, w.BY), w.Open)).ToArray());
}
