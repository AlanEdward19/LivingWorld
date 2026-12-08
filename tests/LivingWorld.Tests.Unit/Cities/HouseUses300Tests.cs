using System.Text.Json.Nodes;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#300: usos da casa que o motor nunca escolhia em 14 dias sem ninguém conduzindo (beber na pia, estudar no computador, ler na estante; a banheira nem vinha na casa). Agora a sede tem linha de procura
/// realista (bebe um copo quando a sede aperta um pouco, não só a 40), ninguém come uma refeição por sede, e a tarde livre do dado tem ler, navegar, estudar (pela ambição) e o banho de banheira num dia ruim.</summary>
public class HouseUses300Tests
{
    /// <summary>Os usos vistos em 14 dias (amostra a cada passo do laço, só o uso em curso), quantos goles na pia (cada copo é uma tarefa do corpo com seu início) e quantas vezes o banho de banheira foi por vontade.
    /// Também diz que móveis de lazer as casas tiveram (o computador e a estante vêm das compras do plano).</summary>
    private static (HashSet<string> Uses, int Drinks, HashSet<string> Owned, int AutoBaths) Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var uses = new HashSet<string>();
        var drinks = new HashSet<(long, long)>();
        var autoBaths = new HashSet<(long, long)>();
        Live(run, 14, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.ExtraNeeds is null || n.BodyTask is not { Use: { } use, Doing: true } task) continue;
                uses.Add(use);
                if (use == "drink") drinks.Add((n.Id.Value, task.StartedAtMs));
                if (use == "bath" && task.Auto) autoBaths.Add((n.Id.Value, task.StartedAtMs));
            }
        });
        var owned = new HashSet<string>();
        foreach (var n in run.World.Npcs.Where(n => n.IsAlive))
            if (HomeLife.HomeOf(run.World, n) is { } home)
                foreach (var p in HomeFurniture.Of(home, run.World.ObjectCatalog!).Where(p => p.Spot is not null)) owned.Add(p.Id);
        return (uses, drinks.Count, owned, autoBaths.Count);
    }

    [Theory]
    [InlineData(275UL, true)]
    [InlineData(11UL, false)]
    public void In_fourteen_days_every_use_of_the_house_furniture_is_chosen_by_the_engine(ulong seed, bool shelfBought)
    {
        // #316: medido sem a roupa como estado (o sandbox de antes, byte a byte). Os minutos de trocar de roupa e lavar mudam a hora em que a pessoa revê os desejos, e a compra da estante é um
        // sorteio (chance 30, diversão abaixo de 80) que na semente 11 cai depois de outra meta de poupança (o fogão) com maxPending 1: acaso de horário, não efeito da roupa. O teste mede os usos da mobília.
        var (uses, drinks, owned, _) = Measure(seed, Wardrobe316Tests.NoClothes);

        foreach (var use in new[] { "watch", "relax", "meal", "cook", "shower", "dishes" }) Assert.Contains(use, uses);
        Assert.True(drinks >= 100, $"só {drinks} goles na pia em 14 dias"); // antes: 0 ou 1 (a sede só era atendida na refeição)
        if (owned.Contains("bookshelf")) Assert.Contains("read", uses); // a estante vem das compras do plano: quem a tem lê
        if (owned.Contains("computer")) { Assert.Contains("browse", uses); Assert.Contains("study", uses); } // antes: estudar nunca
        Assert.Contains("computer", owned); // nas duas sementes alguém compra o computador: o teste mede o uso dele
        // #298: a casa agora faz a compra do mercado e o dia muda de hora; na semente 11 o sorteio da estante (chance 30) não cai em 21 dias (o computador sim, em duas casas).
        // Dinheiro não falta (carteiras de 200 a 1000). Na 275 a estante vem e é lida: o uso dela segue medido.
        if (shelfBought) Assert.Contains("bookshelf", owned);
    }

    [Fact]
    public void Control_with_the_old_thirst_line_nobody_drinks_at_the_sink()
    {
        var (_, drinks, _, _) = Measure(275, root =>
        {
            var critical = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone();
            critical["seek"]!["thirst"] = 40;
            root["NeedCritical"] = critical;
        });

        Assert.True(drinks <= 5, $"{drinks} goles com a linha antiga"); // é a linha de procura do dado que leva à pia
    }

    [Fact]
    public void Someone_with_a_bathtub_takes_a_bath_on_a_bad_day_and_not_without_the_item_in_the_plan()
    {
        static void Tub(JsonObject root)
        {
            var furnished = root["Furnishings"]!["-1"]!.AsArray(); // o banheiro da casa de partida não comporta chuveiro e banheira: a casa desta medida troca um pelo outro
            int shower = furnished.Select(n => n!.ToString()).ToList().IndexOf("shower");
            furnished[shower] = "bathtub";
        }

        var with = Measure(275, Tub);
        var without = Measure(275, root =>
        {
            Tub(root);
            var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
            var items = plan["pastimes"]!["items"]!.AsArray();
            items.Remove(items.First(i => i!["id"]!.ToString() == "bath"));
            root["DayPlan"] = plan;
        });

        Assert.True(with.AutoBaths >= 2, $"{with.AutoBaths} banhos de banheira por vontade em 14 dias");
        Assert.Equal(0, without.AutoBaths); // o banho de vontade vem do passatempo do dado (humor baixo), não do cuidado da higiene
    }
}
