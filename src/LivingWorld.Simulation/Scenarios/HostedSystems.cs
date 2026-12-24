using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Os sistemas do relógio que também são lidos de fora dele: as conversas abertas e as crônicas publicadas. Quem hospeda o mundo passa
/// os seus; com instâncias próprias, o mundo criado pelo jogador publicaria crônicas que ninguém lê.</summary>
public sealed record HostedSystems(ConversationSessionStore Conversations, ChronicleGenerationSystem Chronicles);
