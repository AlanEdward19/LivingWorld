using System.Text.RegularExpressions;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.World;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Population.Trades;

namespace LivingWorld.Api.Naming;

/// <summary>#96, #61: pergunta à LLM como cada povo chama o que nasceu entre ele (ofício, invenção, técnica). Fora do tick: escolhe um nome por vez
/// sob a trava, espera a resposta sem ela e só então, se o mundo ainda é o mesmo e <see cref="ProposedNameRules"/> aceita, guarda o texto como
/// rótulo de tela (<see cref="WorldState.NameLabels"/>, fora do hash canônico). Recusado ou sem resposta, vale o composto (<see cref="EmergentNames"/>).</summary>
public sealed partial class EmergentNamingService(
    WorldHost host, SavedWorldLibrary library, PresentationNameResolver names, ILlmProvider provider, string source, TimeSpan budget, ILogger logger)
{
    private const int MaxTries = 3;
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(30), Unavailable = TimeSpan.FromMinutes(5);
    private readonly Dictionary<(ulong Seed, string Key), int> _tries = [];

    /// <summary>Só uma LLM de verdade propõe nomes: as regras e o eco dos testes responderiam uma fala qualquer.</summary>
    public static bool Proposes(string providerName) => providerName is "claude" or "ollama";

    public async Task RunAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var wait = Pace;
            try { await NameOneAsync(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (LlmUnavailableException e) { wait = e.RetryAfter is { } after && after > Unavailable ? after : Unavailable; }
            catch (Exception e)
            {
                logger.LogWarning("nome de coisa nova: {Kind}", e.GetType().Name); // sem a mensagem: pode trazer o corpo da resposta remota
                wait = Unavailable;
            }
            try { await Task.Delay(wait, stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Um nome: verdadeiro se a proposta foi aceita e guardada. Sem nome a pedir, não chama o provedor.</summary>
    public async Task<bool> NameOneAsync(CancellationToken cancellationToken = default)
    {
        WorldState world;
        Denomination asked;
        LlmContext question;
        lock (library.Gate)
        {
            world = host.Current;
            if (Next(world) is not { } next) return false;
            (asked, question) = next;
            _tries[(world.Seed, asked.LabelKey)] = _tries.GetValueOrDefault((world.Seed, asked.LabelKey)) + 1;
        }

        LlmResponse answer;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            limit.CancelAfter(budget);
            try { answer = await provider.GetResponseAsync(question, limit.Token).WaitAsync(limit.Token); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; } // tempo esgotado conta como tentativa
        }

        lock (library.Gate)
        {
            if (!ReferenceEquals(host.Current, world)) return false; // trocaram de mundo enquanto a LLM pensava
            var shown = names.For(world);
            string? text = ProposedNameRules.Accept(NameIn(answer.Dialogue), names.For(world.PeriodId).Professions.Values,
                [.. shown.Professions.Values, .. shown.ProfessionsFemale?.Values ?? [], .. EmergentNames.All(world, shown).Select(n => n.Text)], out string error);
            if (text is null)
            {
                logger.LogInformation("nome de coisa nova recusado ({Error})", error);
                return false;
            }
            world.LabelName(asked.LabelKey, new NameLabel(text, source));
            return true;
        }
    }

    private (Denomination, LlmContext)? Next(WorldState world)
    {
        if (world.Denominations is not { } book) return null;
        PresentationNames? shown = null;
        foreach (var name in book.Items)
        {
            if (world.NameLabels?.ContainsKey(name.LabelKey) == true || _tries.GetValueOrDefault((world.Seed, name.LabelKey)) >= MaxTries) continue;
            if (Question(world, shown ??= names.For(world), name) is { } question) return (name, question);
        }
        return null;
    }

    /// <summary>A pergunta a quem deu o nome (ou a outro da mesma cultura, se morreu): só o que ele sabe da coisa. Nula se ela se perdeu.</summary>
    private static LlmContext? Question(WorldState world, PresentationNames shown, Denomination name)
    {
        var trade = world.TradeBook?.Trades.Find(t => TradeEmergenceSystem.EntityOf(t) == name.Entity);
        if (trade is { Forgotten: true }) return null;
        var speaker = name.By is { } by && world.FindNpc(new NpcId(by)) is { IsAlive: true } first ? first
            : world.AliveNpcIndex.Alive.FirstOrDefault(n => n.IsAlive && n.Culture.Id == name.Culture && (trade is null || n.Profession.Id == trade.ProfessionId));
        if (trade is not null)
            return LlmContextAssembler.AssembleForNaming(speaker?.Name, shown.Skill(trade.SkillId) ?? "um trabalho novo",
                shown.Profession(trade.ProfessionId, speaker?.Sex ?? Sex.Male) ?? "sem nome", ProposedNameRules.MaxWords);
        if (EmergentNames.Describe(world, shown, name.Entity) is not { } what) return null;
        string call = EmergentNames.All(world, shown).First(n => n.Given == name).Text;
        return LlmContextAssembler.AssembleForThingNaming(speaker?.Name, what, call, ProposedNameRules.MaxWords);
    }

    /// <summary>O nome dentro da fala: o que está entre aspas, ou a fala inteira.</summary>
    private static string NameIn(string dialogue) => Quoted().Match(dialogue) is { Success: true } m ? m.Groups[1].Value : dialogue;

    [GeneratedRegex("[\"“«]([^\"“”«»]+)[\"”»]")]
    private static partial Regex Quoted();
}
