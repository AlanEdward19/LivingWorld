using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>Escopo de interior de um NPC: prédio, andar e célula
/// local. Sempre tudo-ou-nada (um único campo nulável em <see cref="Npc.Interior"/>, nunca 3
/// campos soltos) — exclusividade de escopo por construção: um NPC não pode estar "meio dentro"
/// de um prédio.</summary>
public sealed record InteriorOccupancy(BuildingId Building, FloorLevel Floor, CellCoord LocalCell)
{
    /// <summary>#615: a caminhada da entrada do lugar de trabalho até o posto, no passo fino; nulo para quem já nasceu nele ou o posto fica
    /// junto da entrada (omitido do mundo salvo). A célula é a do posto desde a chegada; só a posição do corpo anda até ela.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PostWalk? Walk { get; init; }
}

/// <summary>#615: a ida a pé da entrada ao posto, de <paramref name="StartMs"/> a <paramref name="EndMs"/> (ms de mundo).</summary>
public sealed record PostWalk(long StartMs, long EndMs);
