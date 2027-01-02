using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Ontogeny;

namespace LivingWorld.Simulation.Players;

/// <summary>#220 (AD-369): o que o corpo de uma criança pequena (menos de <see cref="CharacterRoles.PlayableAge"/> anos) já faz, pelos marcos
/// do desenvolvimento dela, e até quando o tempo pode correr por ela. <see cref="Nursling"/>: ainda mama. <see cref="CanGrow"/>: dá para
/// crescer acelerado agora (só quem joga sozinho, sem outro pulo em curso); <see cref="NextBirthdayMs"/> e <see cref="PlayableAtMs"/> são
/// os dois alvos de <see cref="PlayerService.Grow"/>.</summary>
public sealed record PlayerGrowthView(int AgeYears, bool Walks, bool Talks, bool Hands, bool Nursling, bool CanGrow,
    long NextBirthdayMs, long PlayableAtMs, int PlayableAge = CharacterRoles.PlayableAge);

/// <summary>#220 (AD-369): o corpo conduzido obedece ao mesmo desenvolvimento de qualquer criança. O NPC só escolhe o que os marcos dele
/// já permitem (<c>OntogenyRules.IsEligible</c>, o filtro da decisão de todo NPC); o jogador que conduz o corpo também: o bebê não anda
/// (é levado), não conversa nem trabalha, e chama quem cuida chorando (<see cref="ActionType.Cry"/>, a ação de todo bebê). A recusa diz
/// o que falta, sem mudar o mundo.</summary>
public static class PlayerBody
{
    public const string GrowToBirthday = "birthday", GrowToPlayable = "playable";

    /// <summary>A recusa quando o desenvolvimento do corpo ainda não alcança <paramref name="action"/>; nulo quando pode.</summary>
    public static string? Refusal(WorldState world, Npc npc, ActionType action)
    {
        var rules = world.OntogenyRules;
        if (!rules.Enabled || rules.IsEligible(OntogenyMechanic.StateFor(world, npc), action)) return null;
        return $"{PlayerCommands.Conflict} {npc.Name} ainda {Missing(action, npc.Sex)}";
    }

    private static string Missing(ActionType action, Sex sex) => action switch
    {
        ActionType.Travel => LivingWorld.Domain.Objects.Gendered.Pick("não anda sozinho: vai no colo de quem cuida", "não anda sozinha: vai no colo de quem cuida", sex), // #593
        ActionType.Socialize => "não conversa: chama chorando",
        ActionType.Work => "não usa ferramentas para trabalhar",
        ActionType.Buy => "não entende de compra e troca",
        ActionType.UsePower => "não domina o próprio poder",
        ActionType.Steal => "não sabe o que é tirar do outro",
        _ => "não consegue fazer isso",
    };

    /// <summary>A ação que a interação pede ao corpo (nula: nada a checar). Falar pede conversar; comprar, vender e pedir emprestado pedem
    /// entender de troca; trabalhar, consertar e carregar, ferramentas; deitar, dormir; o resto (porta, escada, despensa, objeto, mata,
    /// água, golpe) pede ir até lá com as próprias pernas.</summary>
    public static ActionType? ForInteraction(string kind, string verb) => (kind, verb) switch
    {
        (PlayerInteractions.WillKind or "queue" or PlayerCustody.Kind, _) or (PlayerRite.Kind, PlayerRite.RefuseVerb) => null,
        ("person", "strike") => ActionType.Travel,
        ("person" or "visit" or Phones.PhoneWork.Kind or DialogueOffers.Kind or PlayerRite.Kind or PlayerInteractions.GuildKind, _) => ActionType.Socialize,
        ("stall" or "home" or PlayerInteractions.LoanKind or PlayerInteractions.ErrandsKind, _) => ActionType.Buy,
        ("workshop" or "field" or PlayerInteractions.JobKind or PlayerInteractions.BillsKind or PlayerInteractions.RepairKind
            or PlayerInteractions.FreightKind, _) => ActionType.Work,
        ("bed", _) => ActionType.Sleep,
        (PlayerInteractions.EateryKind, _) => ActionType.Eat,
        _ => ActionType.Travel,
    };

    /// <summary>Criança abaixo da idade em que o jogador conduz o dia: o tempo pode correr por ela e o choro é a voz dela.</summary>
    public static bool IsSmallChild(WorldState world, Npc npc) => npc.IsAlive && npc.AgeYears(world.CurrentDate) < CharacterRoles.PlayableAge;

    /// <summary>O instante (ms) em que a pessoa faz <see cref="CharacterRoles.PlayableAge"/> anos.</summary>
    public static long PlayableAtMs(Npc npc) => npc.BirthDate.AddYears(CharacterRoles.PlayableAge).TotalMilliseconds;

    /// <summary>O próximo aniversário (ms), depois de agora.</summary>
    public static long NextBirthdayMs(WorldState world, Npc npc) =>
        npc.BirthDate.AddYears(npc.AgeYears(world.CurrentDate) + 1).TotalMilliseconds;

    /// <summary>O alvo do crescimento acelerado pelo nome (<see cref="GrowToBirthday"/> ou <see cref="GrowToPlayable"/>); nulo se outro.</summary>
    public static long? TargetMs(WorldState world, Npc npc, string? target) => target switch
    {
        GrowToBirthday => Math.Min(NextBirthdayMs(world, npc), PlayableAtMs(npc)),
        GrowToPlayable => PlayableAtMs(npc),
        _ => null,
    };

    /// <summary>O corpo da criança pequena visto pelo jogador; nulo para quem já passou da idade jogável.</summary>
    public static PlayerGrowthView? GrowthOf(WorldState world, Npc npc, bool canSkip, bool skipping)
    {
        if (!IsSmallChild(world, npc)) return null;
        long now = world.CurrentDate.TotalHours;
        return new PlayerGrowthView(npc.AgeYears(world.CurrentDate), Refusal(world, npc, ActionType.Travel) is null,
            Refusal(world, npc, ActionType.Socialize) is null, Refusal(world, npc, ActionType.Work) is null,
            Lactation.Enabled(world) && Lactation.IsNursling(world, npc, now), canSkip && !skipping,
            NextBirthdayMs(world, npc), PlayableAtMs(npc));
    }
}
