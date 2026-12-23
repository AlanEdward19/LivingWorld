namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#46: o nome que o autor do mundo deu a um tipo de prédio próprio (<c>BuildingTypes</c> do cenário). É só rótulo: o motor decide pelo id.</summary>
public sealed record BuildingTypeLabel(int Id, string Name);
