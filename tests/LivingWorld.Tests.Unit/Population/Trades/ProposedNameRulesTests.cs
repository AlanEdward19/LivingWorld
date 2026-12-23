using LivingWorld.Domain.Naming;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96: a LLM propõe o nome, o motor só o aceita curto, no alfabeto do período e único.</summary>
public class ProposedNameRulesTests
{
    private static readonly string[] Period = ["Lavrador", "Artesã"];

    [Theory]
    [InlineData("relhador", "Relhador")]
    [InlineData(" \"Mestre de relha\". ", "Mestre de relha")]
    [InlineData("Ferreiro-lavrador", "Ferreiro-lavrador")]
    public void A_good_name_is_accepted(string proposed, string expected)
    {
        Assert.Equal(expected, ProposedNameRules.Accept(proposed, Period, [], out var error));
        Assert.Equal("", error);
    }

    [Theory]
    [InlineData(null, "tamanho")]
    [InlineData("ab", "tamanho")]
    [InlineData("Aquele que lavra e forja a vida inteira na vila", "tamanho")]
    [InlineData("O que lavra ferro", "palavras")]
    [InlineData("Lavra  ferro", "palavras")]
    [InlineData("Кузнец", "idioma")]
    [InlineData("[fake:9A3F] nome", "caractere")]
    [InlineData("Ferreiro3", "caractere")]
    [InlineData("Ferro, terra", "caractere")]
    [InlineData("lavrador", "único")]
    [InlineData("RELHADOR", "único")]
    public void A_bad_name_is_refused_with_the_reason(string? proposed, string reason)
    {
        Assert.Null(ProposedNameRules.Accept(proposed, Period, ["Lavrador", "Relhador"], out var error));
        Assert.StartsWith(reason, error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_alphabet_is_the_one_the_period_writes_in()
    {
        Assert.Equal("Кузнец", ProposedNameRules.Accept("кузнец", ["Пахарь"], [], out _));
        Assert.Null(ProposedNameRules.Accept("Ferreiro", ["Пахарь"], [], out _));
    }
}
