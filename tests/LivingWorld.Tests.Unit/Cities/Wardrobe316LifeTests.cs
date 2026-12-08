using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#316: a roupa fora de casa e no corpo. A compra pela ida à loja a pé (o corpo sai de casa) e pela encomenda de casa (chega depois); a roupa de sair na visita; o agasalho no frio do corpo;
/// a criança que cresceu ganha roupa nova; toda casa lava (sem a máquina, à mão no chuveiro) e quem lava à mão guarda dinheiro para a máquina, que a loja de móveis vende.</summary>
public class Wardrobe316LifeTests
{
    private sealed record Outside(int Trips, int TripsAway, int Orders, int Delivered, int Visits, int VisitsOut, int DressedOut, Run Run);

    private static Outside Watch(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        var trips = new HashSet<(long, long)>();
        var away = new HashSet<(long, long)>();
        var orders = new HashSet<(long, long, string)>();
        var visits = new HashSet<(long, long)>();
        var visitsOut = new HashSet<(long, long)>();
        int delivered = 0, dressedOut = 0;
        Live(run, days, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wardrobe) continue;
                if (wardrobe.Trip is { } trip && trips.Add((n.Id.Value, trip.AtMs)) && CareerWork.IsAway(w, n) && !CriticalNeeds.AtHomeNow(w, n)) away.Add((n.Id.Value, trip.AtMs));
                foreach (var o in wardrobe.Orders ?? []) orders.Add((n.Id.Value, o.ArriveMs, o.Kind));
                if (Visits.Of(w, n.Id.Value) is { } visit && visits.Add((n.Id.Value, visit.StartedMs)))
                {
                    long now = w.CurrentDate.TotalMilliseconds;
                    string want = Wardrobe.Wanted(w, n, rules, now);
                    if (wardrobe.WornGarment?.Kind is "out" or "cold") dressedOut++;
                    if (wardrobe.WornGarment?.Kind == want || !wardrobe.Items.Any(g => g.Kind == want && g.Place == GarmentPlace.Closet && Wardrobe.Dirt(rules, wardrobe, g, now) < 1))
                        visitsOut.Add((n.Id.Value, visit.StartedMs)); // vestida para o motivo de agora (a roupa de sair; no frio o agasalho; com o turno perto, a do turno) ou sem a peça limpa: sai como está
                }
            }
        });

        foreach (var n in run.World.Npcs)
            if (n.Wardrobe is { } w) delivered += w.Items.Count(g => g.BoughtMs > 0 && orders.Any(o => o.Item3 == g.Kind && o.Item2 <= g.BoughtMs + 6 * 3_600_000L && o.Item2 >= g.BoughtMs - 6 * 3_600_000L));
        return new Outside(trips.Count, away.Count, orders.Count, delivered, visits.Count, visitsOut.Count, dressedOut, run);
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    public void Clothes_are_bought_both_at_the_store_on_foot_and_online_and_the_order_arrives_later(ulong seed)
    {
        var o = Watch(seed, 21); // três semanas: a encomenda feita no fim da segunda chega na terceira

        Assert.True(o.Trips >= 1, $"ninguém foi à loja a pé ({o.Trips})");
        Assert.Equal(o.Trips, o.TripsAway); // quem vai à loja sai de casa (fora do mapa, como a ida ao remédio)
        Assert.True(o.Orders >= 1, $"ninguém encomendou pela internet ({o.Orders}; idas à loja {o.Trips})");
        Assert.True(o.Delivered >= 1, "a encomenda não chegou ao guarda-roupa");
        Assert.All(o.Run.World.Npcs, n => Assert.Null(n.Wardrobe?.Trip is { Out: true } t && t.BackMs < o.Run.World.CurrentDate.TotalMilliseconds ? t : null)); // ninguém ficou preso na loja
    }

    [Fact]
    public void Who_goes_to_see_the_neighbour_dresses_to_go_out()
    {
        var o = Watch(275, 14);

        Assert.True(o.Visits >= 2, $"só {o.Visits} visitas");
        Assert.Equal(o.Visits, o.VisitsOut); // toda visita sai vestida para o motivo de agora (ou, sem a peça limpa, como está)
        Assert.True(o.DressedOut >= o.Visits / 3, $"só {o.DressedOut} de {o.Visits} visitas com a roupa de sair ou o agasalho");
    }

    [Fact]
    public void The_coat_warms_the_body_the_chill_without_it_is_greater_and_the_night_outside_counts_it()
    {
        var run = Couple(body: false, 7, 275);
        var rules = Wardrobe.Rules(run.World)!;
        int compared = 0, warmer = 0, atHand = 0;
        Live(run, 14, w =>
        {
            // #355: a noite ao relento soma o agasalho que a pessoa tem à mão (vestido ou no armário), conferido a cada passo; no fim dos 14 dias o único agasalho pode estar no cesto ou no varal (#359)
            if (run.Marina.Wardrobe is { } own && own.Items.Any(g => g.Kind == "cold" && g.Place is GarmentPlace.Worn or GarmentPlace.Closet))
            {
                Assert.Equal(rules.Find("cold")!.WarmthC, Wardrobe.BestWarmthC(w, run.Marina));
                atHand++;
            }

            foreach (var n in w.Npcs)
            {
                if (n.Wardrobe is not { } state || state.Items.FirstOrDefault(g => g.Kind == "home") is not { } home) continue;
                if (state.WornGarment?.Kind != "cold" && state.OverGarment?.Kind != "cold") continue; // #361: com camadas o agasalho vai por cima (sem ele, o de baixo fica)
                long now = w.CurrentDate.TotalMilliseconds;
                double withCoat = Wardrobe.Measure(w, n, "chill", now) ?? 0;
                n.SetWardrobe(state.OverGarment is not null ? state with { Over = null } : state with { Worn = home.Id });
                double without = Wardrobe.Measure(w, n, "chill", now) ?? 0;
                n.SetWardrobe(state);
                Assert.True(without >= withCoat, $"o agasalho esfriou ({withCoat} > {without})");
                compared++;
                if (without > withCoat) warmer++;
            }
        });

        Assert.True(compared > 0 && warmer > 0, $"o agasalho nunca esquentou ({warmer} de {compared})");
        Assert.True(atHand > 0, "Marina nunca teve o agasalho à mão"); // a noite ao relento soma o agasalho que a pessoa tem (conferido no laço)
    }

    [Fact]
    public void A_child_who_outgrew_the_clothes_gets_new_ones_bought_by_an_adult_of_the_house()
    {
        var run = Couple(body: false, 7, 275, root =>
        {
            var members = root["AuthoredHouseholds"]![0]!["Members"]!.AsArray();
            var kid = members[0]!.DeepClone().AsObject();
            kid["Name"] = "Lia";
            kid["AgeYears"] = 8;
            kid.Remove("Spouse");
            kid.Remove("Skills");
            members.Add(kid);
        });
        var lia = run.World.Npcs.Single(n => n.GivenName == "Lia");
        var rules = Wardrobe.Rules(run.World)!;
        Assert.NotNull(lia.Wardrobe);
        int age = lia.AgeYears(run.World.CurrentDate);
        var grown = lia.Wardrobe!;
        lia.SetWardrobe(grown with { Items = [.. grown.Items.Select(g => g with { BoughtAgeYears = age - rules.OutgrowYears })] }); // as peças são de quando ela era menor

        Live(run, 6);

        var now = lia.Wardrobe!;
        Assert.True(now.Items.Count(g => g.BoughtMs > 0) >= 2, $"só {now.Items.Count(g => g.BoughtMs > 0)} peças novas para a criança");
        Assert.DoesNotContain(now.Items, g => g.Place != GarmentPlace.Worn && g.BoughtMs == 0); // o que não servia saiu na troca
    }

    [Fact]
    public void Without_the_washing_machine_every_house_still_washes_by_hand_and_the_furniture_shop_sells_it()
    {
        var run = Couple(body: false, 7, 275, root =>
        {
            var furnished = root["Furnishings"]!["-1"]!.AsArray();
            foreach (var node in furnished.Where(n => n!.ToString() == "washer").ToList()) furnished.Remove(node);
        });
        var washed = new HashSet<long>();
        Live(run, 7, w =>
        {
            foreach (var n in w.Npcs)
                if (n.BodyTask is { Use: "handwash", Doing: true } && n.Household is { } h) washed.Add(h.Value);
        });

        var houses = run.World.Households.Where(h => h.Members.Any(m => run.World.FindNpc(m) is { IsAlive: true, Wardrobe: not null })).Select(h => h.Id.Value).ToList();
        Assert.All(houses, h => Assert.Contains(h, washed)); // toda casa lava (a pia ou o chuveiro), também a que não tem pia
        var catalog = run.World.ObjectCatalog!;
        Assert.NotNull(catalog.Home?.Item("washer"));
        Assert.NotNull(catalog.Home?.Item("wardrobe"));
        Assert.Contains(HomePlan.Of(run.World)!.Goals!.Items, g => g.Buy == "washer"); // a meta de comprar a máquina (o pedaço de plano do catálogo da roupa)
    }
}
