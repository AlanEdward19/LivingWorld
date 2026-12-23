using System.Text.Json;
using LivingWorld.Simulation.Careers;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#147: o livro de saídas guardado por pessoa grava e percorre como a lista ordenada de antes.</summary>
public class OutingBookTests
{
    private static OutingSeen Seen(long npc, int x, int y) => new() { Npc = npc, X = x, Y = y, AloneSinceMs = npc * 100 + x * 10 + y };

    [Fact]
    public void It_walks_by_person_and_place_whatever_the_order_things_came_and_went()
    {
        var book = new OutingBook();
        foreach (var seen in new[] { Seen(7, 2, 1), Seen(3, 9, 9), Seen(7, 1, 5), Seen(3, 1, 1), Seen(7, 1, 2), Seen(5, 0, 0) }) book.Add(seen);
        Assert.True(book.Remove(book.Of(7)!.Seen[0])); // a última toma o lugar dela
        Assert.Equal([(3L, 1, 1), (3L, 9, 9), (5L, 0, 0), (7L, 1, 2), (7L, 1, 5)], book.Select(s => (s.Npc, s.X, s.Y)));
        Assert.Equal(5, book.Count);
    }

    [Fact]
    public void It_is_saved_as_the_same_list_and_comes_back_the_same()
    {
        var book = new OutingBook { Seen(7, 2, 1), Seen(3, 9, 9), Seen(3, 1, 1) };
        string json = JsonSerializer.Serialize(book);
        Assert.Equal(JsonSerializer.Serialize(new List<OutingSeen> { Seen(3, 1, 1), Seen(3, 9, 9), Seen(7, 2, 1) }), json);
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<OutingBook>(json)));
    }

    [Fact]
    public void Whoever_touches_a_memory_makes_it_be_looked_at_again()
    {
        var book = new OutingBook { Seen(7, 2, 1) };
        book.Of(7)!.QuietUntilMs = 1_000;
        book.Add(Seen(7, 3, 1));
        Assert.Equal(0, book.Of(7)!.QuietUntilMs);
    }

    /// <summary>#156: quem sai do mundo leva as lembranças dele, e só as dele.</summary>
    [Fact]
    public void Whoever_leaves_the_world_is_forgotten_whole()
    {
        var book = new OutingBook { Seen(7, 2, 1), Seen(7, 3, 1), Seen(3, 9, 9) };
        Assert.True(book.Forget(7));
        Assert.False(book.Forget(7));
        Assert.Equal(3, Assert.Single(book).Npc);
    }
}
