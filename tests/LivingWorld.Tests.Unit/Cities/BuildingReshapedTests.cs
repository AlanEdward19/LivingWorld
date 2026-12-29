using System.Reflection;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1339: a casa que ganha um andar é a mesma casa. O que ela guarda (camas dos filhos, dano, obra, mesa aberta, técnica) segue com ela.</summary>
public class BuildingReshapedTests
{
    /// <summary>Todo campo da casa ganha um valor que não é o de fábrica; campo novo que ninguém souber preencher aqui, ou que se perder na cópia, reprova.</summary>
    [Fact]
    public void Everything_but_the_shape_goes_with_the_house_that_grows_even_a_field_added_later()
    {
        var shape = new BuildingShape { Floors = 1 };
        var house = new Building(new BuildingId(7), new CityId(Guid.Parse("00000000-0000-0000-0000-000000000009")), 3, 11, new CellCoord(4, 5), 90, 13, 2, shape);
        var fields = typeof(Building).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.NotEmpty(fields);
        foreach (var field in fields)
        {
            if (field.FieldType == typeof(BuildingShape?)) continue;
            var plain = field.FieldType.IsValueType && Nullable.GetUnderlyingType(field.FieldType) is null ? Activator.CreateInstance(field.FieldType) : null;
            if (Equals(field.GetValue(house), plain)) field.SetValue(house, Filled(field.FieldType));
            Assert.False(Equals(field.GetValue(house), plain), $"{field.Name}: sem valor, a prova não o veria sumir");
        }

        var taller = house.Reshaped(shape with { Floors = 2 });
        Assert.Equal(2, taller.Shape!.Value.Floors);
        Assert.Equal(1, house.Shape!.Value.Floors);
        foreach (var field in fields)
            if (field.FieldType != typeof(BuildingShape?)) Assert.True(Equals(field.GetValue(house), field.GetValue(taller)), $"{field.Name} se perdeu quando a casa cresceu");
    }

    private static object Filled(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(int)) return 5;
        if (type == typeof(long)) return 5L;
        if (type == typeof(bool)) return true;
        if (type == typeof(string)) return "x";
        if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 1);
        return System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
    }
}
