using System.Text.Json.Serialization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — ofícios e habilidades próprios do mundo (#96): os declarados e os que nascem.
public sealed partial class WorldState
{
    private SkillsRules? _skillsBasis, _skillsRuled;
    private Dictionary<string, NameLabel>? _nameLabels;

    /// <summary>Ofícios e habilidades próprios do mundo. Nulo sem nenhum: omitido do snapshot e do hash (idênticos aos de antes).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TradeCatalog? Trades { get; private set; }

    /// <summary>O bloco <c>EmergentTrades</c>. Nulo = nenhum ofício nasce neste mundo.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EmergentTradeRules? EmergentTradeRules { get; private set; }

    /// <summary>Quem pratica o quê e os ofícios que já nasceram. Nulo até a primeira prática.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TradeBook? TradeBook { get; private set; }

    /// <summary>Como cada cultura chama o que nasceu no mundo. Nulo sem nada com nome.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DenominationBook? Denominations { get; private set; }

    /// <summary>O texto dos nomes que a LLM propôs e o motor aceitou, por <see cref="Denomination.LabelKey"/>. Só apresentação: fora do hash
    /// canônico e sem leitor no motor. Nulo sem nenhum.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, NameLabel>? NameLabels => _nameLabels;

    /// <summary>As regras de habilidade deste mundo: a própria base quando ele não tem ofício próprio (sem custo).</summary>
    internal SkillsRules SkillsFor(SkillsRules basis)
    {
        if (Trades is null) return basis;
        if (ReferenceEquals(_skillsBasis, basis)) return _skillsRuled!;
        _skillsRuled = Trades.Over(basis);
        _skillsBasis = basis;
        return _skillsRuled;
    }

    /// <summary>Declara os ofícios próprios e a regra de nascimento (cenário).</summary>
    public void UseTrades(TradeCatalog? trades, EmergentTradeRules? rules)
    {
        Trades = trades is { Trades.Count: > 0 } or { Skills.Count: > 0 } ? trades : null;
        EmergentTradeRules = rules is { Enabled: true } ? rules : null;
        _skillsBasis = _skillsRuled = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Trades));
        CanonicalHashCache.MarkPropertyDirty(nameof(EmergentTradeRules));
    }

    internal void RestoreTrades(TradeCatalog? trades, EmergentTradeRules? rules, TradeBook? book, DenominationBook? names, Dictionary<string, NameLabel>? labels)
    {
        UseTrades(trades, rules);
        TradeBook = book;
        Denominations = names;
        _nameLabels = labels;
        CanonicalHashCache.MarkPropertyDirty(nameof(TradeBook));
        CanonicalHashCache.MarkPropertyDirty(nameof(Denominations));
    }

    /// <summary>O livro dos ofícios, para mudar: criado na primeira prática, marca o hash como sujo.</summary>
    internal TradeBook TradesToWrite()
    {
        CanonicalHashCache.MarkPropertyDirty(nameof(TradeBook));
        return TradeBook ??= new TradeBook();
    }

    internal DenominationBook DenominationsToWrite()
    {
        CanonicalHashCache.MarkPropertyDirty(nameof(Denominations));
        return Denominations ??= new DenominationBook();
    }

    /// <summary>Guarda o texto de um nome já validado; não toca em nada canônico. Troca o dicionário: quem lê fora da trava vê o de antes
    /// inteiro, e a tela sabe pela referência que mudou.</summary>
    internal void LabelName(string key, NameLabel label) =>
        _nameLabels = new(_nameLabels ?? [], StringComparer.Ordinal) { [key] = label };

    /// <summary>O mesmo, para quem está fora do motor (a sonda da #61 escreve rótulos como a LLM escreveria).</summary>
    public void WriteLabel(string key, NameLabel label) => LabelName(key, label);

    /// <summary>O ofício entra no mundo: no catálogo, no lugar onde se trabalha e na tabela de salários.</summary>
    internal void AddTrade(TradeLink trade, TradeSkill skill, int? locationType, long? wage)
    {
        Trades = (Trades ?? new TradeCatalog([], [])).With(trade, skill);
        _skillsBasis = _skillsRuled = null;
        OfferTrade(trade.ProfessionId, offered: true);
        if (locationType is { } type)
            EconomyCatalog = EconomyCatalog with { LocationTypeByProfession = new Dictionary<int, int>(EconomyCatalog.LocationTypeByProfession) { [trade.ProfessionId] = type } };
        if (wage is { } pay)
            EconomyRules = EconomyRules with { WageByProfession = new Dictionary<int, long>(EconomyRules.WageByProfession) { [trade.ProfessionId] = pay } };
        CanonicalHashCache.MarkPropertyDirty(nameof(Trades));
        CanonicalHashCache.MarkPropertyDirty(nameof(EconomyCatalog));
        CanonicalHashCache.MarkPropertyDirty(nameof(EconomyRules));
    }

    /// <summary>Tira (esquecido) ou devolve (a prática voltou) um ofício do que se pode escolher.</summary>
    /// <remarks>O conjunto é trocado, nunca mudado no lugar: o catálogo do cenário padrão é um só para todos os mundos do processo.</remarks>
    internal void OfferTrade(int professionId, bool offered)
    {
        var ids = new HashSet<int>(PopulationCatalog.ProfessionIds);
        if (offered) ids.Add(professionId);
        else ids.Remove(professionId);
        PopulationCatalog = PopulationCatalog with { ProfessionIds = ids };
        CanonicalHashCache.MarkPropertyDirty(nameof(PopulationCatalog));
    }
}
