using System.Reflection;
using LivingWorld.AI;
using LivingWorld.Api.Conversation;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Llm;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Players;
using LivingWorld.Workers;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#1458 (decisão do dono, ADR-0057): a IA só é chamada quando um jogador conversa com um morador e, só com a
/// opção que vem desligada, para recontar uma crônica da cidade (<see cref="ChronicleRetelling"/>). Estes testes leem o código
/// compilado: um caminho novo que chame o provedor (nomes, narrativa, pensamento, conversa entre moradores) quebra aqui, com o nome dele.</summary>
public class AiOnlyInConversationTests
{
    private static readonly Assembly[] Product =
        [typeof(ILlmProvider).Assembly, typeof(ConversationOrchestrator).Assembly, typeof(ClaudeAccount).Assembly, typeof(MindHub).Assembly, typeof(LlmBenchmarkCommand).Assembly];

    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>Os tipos de fora (sem as classes que o compilador gera) com um método cujo código cita um membro que serve.</summary>
    private static SortedSet<string> WhoCalls(Func<MethodBase, bool> wanted)
    {
        var callers = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in Product.SelectMany(a => a.GetTypes()))
            foreach (var method in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
                if (Cites(method, wanted))
                {
                    var outer = type;
                    while (outer.DeclaringType is { } parent) outer = parent;
                    callers.Add(outer.Name);
                }
        return callers;
    }

    private static bool Cites(MethodBase method, Func<MethodBase, bool> wanted)
    {
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) return false;
        for (int i = 0; i + 4 < il.Length; i++)
        {
            bool call = il[i] is 0x28 or 0x6F or 0x73 || (i > 0 && il[i - 1] == 0xFE && il[i] is 0x06 or 0x07); // call, callvirt, newobj, ldftn, ldvirtftn
            if (!call) continue;
            int token = BitConverter.ToInt32(il, i + 1);
            if (token >> 24 is not (0x06 or 0x0A or 0x2B)) continue;
            try
            {
                if (method.Module.ResolveMethod(token, method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : null,
                        method.IsGenericMethod ? method.GetGenericArguments() : null) is { } cited && wanted(cited)) return true;
            }
            catch (ArgumentException) { } // bytes que não eram um token
            catch (BadImageFormatException) { }
        }
        return false;
    }

    private static bool Asks(MethodBase m) => m.Name == nameof(ILlmProvider.GetResponseAsync) && typeof(ILlmProvider).IsAssignableFrom(m.DeclaringType);

    [Fact]
    public void Only_the_conversation_and_the_answer_of_the_possessed_mind_ask_a_model() =>
        Assert.Equal([nameof(ConversationOrchestrator), nameof(MindSpeech)], WhoCalls(Asks));

    [Fact]
    public void And_both_are_reached_only_by_what_a_player_says()
    {
        // o benchmark é um comando que o desenvolvedor roda à mão, com a conta dele, fora do jogo
        Assert.Equal([nameof(ConversationEndpoints), nameof(LlmBenchmarkCommand)],
            WhoCalls(m => m.DeclaringType == typeof(ConversationOrchestrator) && m.Name == nameof(ConversationOrchestrator.SendMessageAsync)));
        Assert.Equal([nameof(MindHub)], WhoCalls(m => m.DeclaringType == typeof(MindSpeech) && m.Name == nameof(MindSpeech.Ask)));
        Assert.Equal([nameof(PlayerCommandGateway)], WhoCalls(m => m.DeclaringType == typeof(MindHub) && m.Name == nameof(MindHub.Say)));
        Assert.Equal([nameof(PlayerChannelEndpoints)], WhoCalls(m => m.DeclaringType == typeof(PlayerCommandGateway) && m.Name == nameof(PlayerCommandGateway.SayToMind)));
    }

    [Fact]
    public void The_chronicle_of_the_city_is_the_only_other_use_and_only_through_its_own_option()
    {
        Assert.Equal([nameof(ChronicleRetelling)], WhoCalls(m => m.DeclaringType == typeof(AnthropicLlmProvider) && m.Name == nameof(AnthropicLlmProvider.RetellAsync)));
        Assert.Equal([nameof(ChronicleRetelling)], WhoCalls(m => m.DeclaringType == typeof(ClaudeAccount) && m.Name == "get_" + nameof(ClaudeAccount.Chronicler)));
    }

    [Fact]
    public void The_account_of_the_player_is_only_read_where_the_player_speaks_or_looks_at_it()
    {
        Assert.Equal([nameof(ClaudeAccount), nameof(ConversationEndpoints), nameof(LlmStatusEndpoints), nameof(PlayerChannelEndpoints)],
            WhoCalls(m => m.DeclaringType == typeof(ClaudeAccount) && m.Name == "get_" + nameof(ClaudeAccount.Voice)));
        Assert.Equal([nameof(ClaudeAccount), nameof(LlmBenchmarkCommand)], WhoCalls(m => m.IsConstructor && m.DeclaringType == typeof(AnthropicLlmProvider)));
        Assert.Equal([nameof(AnthropicLlmProvider)], WhoCalls(m => m.DeclaringType?.FullName == "Anthropic.AnthropicClient" && m.IsConstructor));
    }
}
