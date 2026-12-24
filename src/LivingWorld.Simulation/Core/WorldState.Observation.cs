namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a escuta do observatório. Não é estado do mundo: fora do snapshot e do hash.
public sealed partial class WorldState
{
    /// <summary>#143: escuta dos motivos das decisões, só no observatório (nula no mundo normal).</summary>
    internal Observation.DecisionProbe? DecisionProbe { get; set; }
}
