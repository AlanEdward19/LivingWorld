using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#570 (AD-393): a narração de crimes e a memória da volta concordam com o sexo de cada pessoa citada, pela forma escrita
/// (<c>Gendered.Pick</c>, o mecanismo da #534), não por troca de sufixo. Os rótulos genéricos, que não sabem quem é, ficam neutros.</summary>
public class GenderedNarrationTests
{
    private static Npc Person(WorldState world, string name, Sex sex)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), name, sex, WorldDate.Epoch(Calendar).AddYears(-30), new CultureId(1),
            Here, null, null, household: null, health: 100, personality: Average, profession: new ProfessionType(1), currentLocation: Here);
        world.AddNpc(npc);
        return npc;
    }

    private static string Tell(WorldState world, WorldEventKind kind, string payload) =>
        CrimeEventNarrator.Describe(world, new WorldEvent(0, kind, payload, 1, null, "crime"))!;

    [Fact]
    public void A_woman_killed_in_an_assault_was_morta_and_a_man_morto()
    {
        var world = New();
        var ana = Person(world, "Ana", Sex.Female);
        var rui = Person(world, "Rui", Sex.Male);

        Assert.Equal("Ana foi morta numa agressão", Tell(world, WorldEventKind.Homicide, $"{ana.Id.Value}|{rui.Id.Value}|3"));
        Assert.Equal("Rui foi morto numa agressão", Tell(world, WorldEventKind.Homicide, $"{rui.Id.Value}|{ana.Id.Value}|3"));
    }

    [Fact]
    public void Each_person_cited_in_a_crime_line_reads_in_her_own_gender()
    {
        var world = New();
        var ana = Person(world, "Ana", Sex.Female);
        var rui = Person(world, "Rui", Sex.Male);
        long a = ana.Id.Value, r = rui.Id.Value;

        Assert.Equal("Ana foi banida da vila por furto", Tell(world, WorldEventKind.Banished, $"{a}|3|furto|sentenca"));
        Assert.Equal("Rui foi banido da vila por furto", Tell(world, WorldEventKind.Banished, $"{r}|3|furto|sentenca"));
        Assert.Equal("Ana foi enforcada por sentença", Tell(world, WorldEventKind.Executed, $"{a}|3"));
        Assert.Equal("Ana soube que Rui a furtou", Tell(world, WorldEventKind.TheftDiscovered, $"{r}|{a}|3"));
        Assert.Equal("Rui soube que Ana o furtou", Tell(world, WorldEventKind.TheftDiscovered, $"{a}|{r}|3"));
        Assert.Equal("Rui denunciou Ana por furto (acusação falsa: não foi ela)", Tell(world, WorldEventKind.CrimeReported, $"{r}|{a}|3|furto|0"));
        Assert.Equal("Rui agrediu Ana (por vingança): ferida, perdeu 12 de saúde; 1 viu",
            Tell(world, WorldEventKind.Assault, $"{r}|{a}|vinganca|12|ferido|1|5"));
        // o motivo é de quem agiu; "pego em flagrante" é de quem apanhou (o ladrão pego no ato)
        Assert.Equal("Ana agrediu Rui (por ter sido denunciada): ferido, perdeu 5 de saúde; ninguém viu",
            Tell(world, WorldEventKind.Assault, $"{a}|{r}|denuncia|5|ferido|0|5"));
        Assert.Equal("Rui agrediu Ana (pega em flagrante): ferida, perdeu 5 de saúde; 2 viram",
            Tell(world, WorldEventKind.Assault, $"{r}|{a}|flagrante|5|ferido|2|5"));
        Assert.Equal("Rui agrediu em casa a filha Ana (por temperamento): ferida, perdeu 4 de saúde",
            Tell(world, WorldEventKind.DomesticViolence, $"{r}|{a}|filho|temperamento|4|ferido"));
        Assert.Equal("Ana agrediu em casa o pai Rui (por temperamento): ferido, perdeu 4 de saúde",
            Tell(world, WorldEventKind.DomesticViolence, $"{a}|{r}|pai|temperamento|4|ferido"));
        Assert.Equal("Ana foi julgada por furto e inocentada — mas tinha sido ela",
            Tell(world, WorldEventKind.Verdict, $"{a}|{r}|3|furto|inocentado||0|1"));
        Assert.Equal("Ana foi condenada por furto: forca", Tell(world, WorldEventKind.Verdict, $"{a}|{r}|3|furto|culpado|forca|0|1"));
        Assert.Equal("Ana foi achada pela família no cativeiro de Rui depois de 4 dias",
            Tell(world, WorldEventKind.KidnappingEnded, $"{a}|{r}|achada|4"));
    }

    [Fact]
    public void Generic_labels_do_not_agree_with_a_person_they_do_not_know()
    {
        foreach (var kind in LivingEventPresentationCatalog.MappedKinds)
        {
            string label = LivingEventPresentationCatalog.Describe(kind);
            foreach (var word in new[] { "foi morto", "enforcado", "sequestrado", "um desaparecido", "um morto", "Um casado", "está vivo" })
                Assert.DoesNotContain(word, label, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_return_memory_reads_in_the_gender_of_who_went_missing()
    {
        var world = New();
        var ana = Person(world, "Ana", Sex.Female);
        var rui = Person(world, "Rui", Sex.Male);
        Home(world, Here, ana, rui); // a casa: o laço que dá pela volta
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new Sink());

        ReturnNews.Begin(world, ctx, ana, 60); // Rui está ao lado, acordado: vê a Ana voltar
        var memory = world.CanonicalMemories.Concat(world.VolatileMemories).Single(m => m.OwnerId == rui.Id);
        Assert.Equal("Rui reencontrou Ana, sumida havia 60 dias", memory.Content);

        Assert.Equal("Ana reencontrou Rui, sumido havia 9 dias", ReturnNews.MemoryText(ana, rui, ReturnNews.Saw, 9));
        Assert.Equal("Rui soube que Ana está viva, sumida havia 9 dias", ReturnNews.MemoryText(rui, ana, ReturnNews.Heard, 9));
        Assert.Equal("Ana soube que Rui está vivo, sumido havia 9 dias", ReturnNews.MemoryText(ana, rui, ReturnNews.Heard, 9));
    }
}
