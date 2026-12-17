using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#300: usos da casa que o motor nunca escolhia em 14 dias sem ninguém conduzindo (beber na pia, estudar no computador, ler na estante; a banheira nem vinha na casa). Agora a sede tem linha de procura
/// realista (bebe um copo quando a sede aperta um pouco, não só a 40), ninguém come uma refeição por sede, e a tarde livre do dado tem ler, navegar, estudar (pela ambição) e o banho de banheira num dia ruim.</summary>
public class HouseUses300Tests
{
    /// <summary>Os usos vistos em 14 dias (amostra a cada passo do laço, só o uso em curso), quantos goles na pia (cada copo é uma tarefa do corpo com seu início) e quantas vezes o banho de banheira foi por vontade.
    /// Também diz que móveis de lazer as casas tiveram (o computador e a estante vêm das compras do plano).
    /// <paramref name="heldDays"/> (#503): a peça de lazer do plano (o computador, a estante) que chegou tarde ganha <paramref name="heldDays"/> dias em casa antes do fim da medida: o uso se mede pela posse, não pelo
    /// relógio das compras. A regra do mundo segue ligada (a entrega realista da peça pesada é que atrasa as compras seguintes).
    /// <paramref name="badDays"/>: o casal briga (três vezes) nas três primeiras noites em que os dois estão em casa depois do turno dele: o dia ruim vem por construção, não do acaso do humor do mundo.</summary>
    private static (HashSet<string> Uses, int Drinks, HashSet<string> Owned, int AutoBaths) Measure(ulong seed, Action<JsonObject>? edit = null, bool badDays = false, int heldDays = 0)
    {
        var run = Couple(body: false, 7, seed, edit);
        var uses = new HashSet<string>();
        var drinks = new HashSet<(long, long)>();
        var autoBaths = new HashSet<(long, long)>();
        var argue = run.World.ObjectCatalog!.Social!.Find("argue")!;
        long start = run.World.CurrentDate.TotalMilliseconds;
        var fought = new HashSet<long>();
        bool worked = false;
        var arrived = new Dictionary<string, long>();
        long lastLook = -1;
        void Each(WorldState w)
        {
            if (heldDays > 0 && w.CurrentDate.TotalHours != lastLook)
            {
                lastLook = w.CurrentDate.TotalHours;
                foreach (var n in w.Npcs.Where(n => n.IsAlive))
                    if (HomeLife.HomeOf(w, n) is { } at)
                        foreach (var p in HomeFurniture.Of(at, w.ObjectCatalog!).Where(p => p.Spot is not null && p.Id is "computer" or "bookshelf"))
                            arrived.TryAdd(p.Id, w.CurrentDate.TotalMilliseconds);
            }

            if (badDays)
            {
                long now = w.CurrentDate.TotalMilliseconds;
                if (run.Rafael.CurrentAction == ActionType.Work) worked = true;
                else if (worked && fought.Count < 3 && CriticalNeeds.AtHomeNow(w, run.Rafael) && CriticalNeeds.AtHomeNow(w, run.Marina) && fought.Add((now - start) / (24 * WorldMillis.PerHour)))
                {
                    worked = false;
                    for (int i = 0; i < 3; i++) MoodMechanic.OnSocial(w, argue, run.Marina, run.Rafael, accepted: true, now);
                }
            }

            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.ExtraNeeds is null || n.BodyTask is not { Use: { } use, Doing: true } task) continue;
                uses.Add(use);
                if (use == "drink") drinks.Add((n.Id.Value, task.StartedAtMs));
                if (use == "bath" && task.Auto) autoBaths.Add((n.Id.Value, task.StartedAtMs));
            }
        }

        Live(run, 14, Each);
        if (arrived.Count > 0 && arrived.Values.Max() + heldDays * 24 * WorldMillis.PerHour - run.World.CurrentDate.TotalMilliseconds is var more and > 0)
            Live(run, (int)Math.Ceiling(more / (24.0 * WorldMillis.PerHour)), Each);
        var owned = new HashSet<string>();
        foreach (var n in run.World.Npcs.Where(n => n.IsAlive))
            if (HomeLife.HomeOf(run.World, n) is { } home)
                foreach (var p in HomeFurniture.Of(home, run.World.ObjectCatalog!).Where(p => p.Spot is not null)) owned.Add(p.Id);
        return (uses, drinks.Count, owned, autoBaths.Count);
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    public void In_fourteen_days_every_use_of_the_house_furniture_is_chosen_by_the_engine(ulong seed)
    {
        // #316: medido sem a roupa como estado (o sandbox de antes, byte a byte). Os minutos de trocar de roupa e lavar mudam a hora em que a pessoa revê os desejos, e a compra da estante é um
        // sorteio (chance 30, diversão abaixo de 80) que na semente 11 cai depois de outra meta de poupança (o fogão) com maxPending 1: acaso de horário, não efeito da roupa. O teste mede os usos da mobília.
        // #289 (AD-321): e com o ritmo de compras de antes (o computador sem falta sentida espera 7 dias depois da última compra, chega mais tarde e a semente 11 não navega nele nos 14 dias)
        // #503 (AD-362): com o limite do que uma pessoa ergue, na semente 11 a estante de Joaquim e Paulo (40 kg; os turnos não se cruzam) vai pela entrega, as metas seguintes da casa saem em outra
        // ordem e o computador só chega no dia 13 (antes no 4º). A regra fica ligada; o teste mede o uso pela posse: cada peça de lazer do plano tem ao menos 4 dias em casa (heldDays)
        var (uses, drinks, owned, _) = Measure(seed, root => { Wardrobe316Tests.NoClothes(root); SmallRealisms289Tests.NoWishGap(root); }, heldDays: 4);

        foreach (var use in new[] { "watch", "relax", "meal", "cook", "shower", "dishes" }) Assert.Contains(use, uses);
        Assert.True(drinks >= 100, $"só {drinks} goles na pia em 14 dias"); // antes: 0 ou 1 (a sede só era atendida na refeição)
        if (owned.Contains("bookshelf")) Assert.Contains("read", uses); // a estante vem das compras do plano: quem a tem lê
        if (owned.Contains("computer")) { Assert.Contains("browse", uses); Assert.Contains("study", uses); } // antes: estudar nunca
        Assert.Contains("computer", owned); // nas duas sementes alguém compra o computador e a estante: o teste mede o uso deles
        Assert.Contains("bookshelf", owned);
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

        // Por construção: o casal tem três noites ruins (briga ao chegar do turno). Com a conversa da mesma casa (#336) e a cidade viva (#347), o humor de quem tem a banheira quase não cai abaixo de 65
        // sozinho na semente 275 (Dona Lúcia: 4560 → 2030 min em 14 dias), e o banho de vontade passou a depender do acaso; o teste mede o passatempo do dia ruim, não o acaso do humor.
        var with = Measure(275, Tub, badDays: true);
        var without = Measure(275, badDays: true, edit: root =>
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
