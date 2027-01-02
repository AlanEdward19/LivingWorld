using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Unit.Snapshot;

/// <summary>O valor que o save omite tem de ser o valor que a leitura põe quando ele falta. Com <c>WhenWritingDefault</c> num campo de padrão -1, o 0 saía
/// do arquivo e voltava -1: o mundo reaberto não era o gravado, e o jogo o recusava.</summary>
public class OmittedDefaultsTests
{
    [Fact]
    public void What_the_save_leaves_out_is_what_the_reading_puts_back()
    {
        var wrong = new List<string>();
        var nullability = new NullabilityInfoContext();
        foreach (var type in new[] { typeof(WardrobeState).Assembly, typeof(WorldState).Assembly }.SelectMany(a => a.GetTypes()).Where(t => t is { IsGenericTypeDefinition: false, IsAbstract: false, IsInterface: false }))
        {
            var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var reader = constructors.FirstOrDefault(c => c.GetCustomAttribute<JsonConstructorAttribute>() is not null)
                ?? constructors.FirstOrDefault(c => c.IsPublic && c.GetParameters().Length == 0) ?? constructors.Where(c => c.IsPublic).MaxBy(c => c.GetParameters().Length);
            object? fresh = null;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition is not (JsonIgnoreCondition.WhenWritingDefault or JsonIgnoreCondition.WhenWritingNull)) continue;
                if (!property.PropertyType.IsValueType && nullability.Create(property).ReadState == NullabilityState.NotNull) continue; // nunca é nulo: nunca é omitido
                object? omitted = property.PropertyType.IsValueType ? Activator.CreateInstance(property.PropertyType) : null;
                var parameter = reader?.GetParameters().FirstOrDefault(p => string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase));
                object? read;
                if (parameter is not null) read = parameter.HasDefaultValue ? parameter.DefaultValue ?? omitted : omitted;
                else if (reader?.GetParameters().Length == 0 && property.GetMethod is not null && property.SetMethod is not null) read = property.GetValue(fresh ??= reader.Invoke(null));
                else continue;
                if (parameter?.ParameterType.IsEnum == true && read is not null) read = Enum.ToObject(parameter.ParameterType, read);
                if (!Equals(read, omitted)) wrong.Add($"{type.Name}.{property.Name} (omite {omitted ?? "nulo"}, lê {read})");
            }
        }

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(3)]
    public void The_day_of_the_last_trip_to_the_clothes_shop_survives_the_save(long day)
    {
        var wardrobe = new WardrobeState([], -1, -1, 1, Fresh: false, LastBuyDay: day);
        string saved = JsonSerializer.Serialize(wardrobe, WorldSnapshot.PersistedJson);
        Assert.Equal(day, JsonSerializer.Deserialize<WardrobeState>(saved, WorldSnapshot.PersistedJson)!.LastBuyDay);
    }
}
