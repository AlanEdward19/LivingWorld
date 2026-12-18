using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities.Queries;

namespace LivingWorld.Tests.Unit.Visual;

/// <summary>#449 (AD-348): a linha da troca de ofício na ficha e na biografia, com a concordância de gênero do português.</summary>
public class TradeTextTests
{
    private static readonly NpcTradeHistoryDto Trade = new(PreviousProfessionId: 2, SinceTick: 1234, Year: 5, Month: 2, Day: 3);

    [Theory]
    [InlineData("Lavrador", Sex.Male, "lavrador")]
    [InlineData("Lavrador", Sex.Female, "lavradora")]
    [InlineData("Artesão", Sex.Female, "artesã")]
    [InlineData("Ferreiro", Sex.Female, "ferreira")]
    [InlineData("Camponês", Sex.Female, "camponesa")]
    [InlineData("Guarda", Sex.Female, "guarda")]
    [InlineData("Ladrão", Sex.Female, "ladra")]
    [InlineData("Mestre de obras", Sex.Female, "mestre de obras")]
    [InlineData("Padeiro da vila", Sex.Female, "padeira da vila")]
    public void Trade_name_agrees_with_the_person(string name, Sex sex, string expected) =>
        Assert.Equal(expected, TradeText.For(name, sex));

    // #557 (AD-396): o ano 5 do motor (anos já passados) é o 6º ano do calendário que o jogador lê, como o relógio do cliente
    [Fact]
    public void Summary_says_the_previous_trade_and_since_when()
    {
        Assert.Equal("ex-artesão, lavrador desde o dia 3 do mês 2 do ano 6", TradeText.Summary(Sex.Male, "Artesão", "Lavrador", 1, Trade));
        Assert.Equal("ex-artesã, lavradora desde o dia 3 do mês 2 do ano 6", TradeText.Summary(Sex.Female, "Artesão", "Lavrador", 1, Trade));
    }

    [Theory]
    [InlineData(0L, 1L)]
    [InlineData(5L, 6L)]
    [InlineData(99L, 100L)]
    public void The_shown_year_counts_from_one(long engineYear, long shown) => Assert.Equal(shown, CalendarText.ShownYear(engineYear));

    [Fact]
    public void Summary_without_period_names_falls_back_to_the_trade_number() =>
        Assert.Equal("ex-ofício nº 2, ofício nº 1 desde o dia 3 do mês 2 do ano 6", TradeText.Summary(Sex.Male, null, null, 1, Trade));
}
