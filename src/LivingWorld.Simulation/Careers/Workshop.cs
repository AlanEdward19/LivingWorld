using System.Globalization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Careers;

/// <summary>#498: a oficina do cargo no local (<see cref="CareerWorkshop"/>). As horas que o marceneiro passa no posto fazem as peças que a loja vende (as de <c>craft</c> do catálogo de comprar), com as
/// horas e o material do dado: primeiro as encomendas da freguesia de fora (a mais antiga), depois a prateleira (a peça abaixo de <c>keep</c>). A encomenda pronta sai do mapa e a economia de fora
/// (o tesouro da cidade, que recebe o que o fornecedor cobra) paga o preço do catálogo ao caixa da loja: a moeda só muda de mão, em troca da peça que sai.</summary>
public static class Workshop
{
    /// <summary>De hora em hora (no <see cref="CareerSystem"/>): na hora do dado, em cada dia que o empregador abre, chegam as encomendas de fora de cada oficina com o cargo empregado nela.</summary>
    public static void Hourly(WorldState world, CareerLedger ledger, CareerCatalog catalog, long nowMs)
    {
        long dayMs = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        int hod = (int)(nowMs % dayMs / WorldMillis.PerHour);
        long last = -1;
        foreach (var job in ledger.Jobs.OrderBy(j => j.Employer))
        {
            if (job.Employer == last || catalog.Find(job.Career) is not { Workshop.Orders: { } orders } || orders.Hour != hod) continue;
            last = job.Employer;
            if (world.FindWorkplace(new WorkplaceId(job.Employer)) is not { Closed: false } shop || !CareerWork.PlaceIsOpen(world, catalog, shop.LocationType.Id, nowMs)) continue;
            Arrive(world, ledger, shop, orders, nowMs / dayMs);
        }
    }

    /// <summary>As encomendas do dia: o número sai do sorteio semeado (binomial com a média do dado), cada uma de uma peça sorteada pelo peso. Entra se a oficina tem menos que o <c>backlog</c> aberto,
    /// a peça está à venda com o que fazê-la e a economia de fora tem com que pagar.</summary>
    private static void Arrive(WorldState world, CareerLedger ledger, Workplace shop, WorkshopOrders orders, long day)
    {
        if (world.ObjectCatalog?.Home is not { } home || orders.PerDay <= 0) return;
        var rng = world.Rng.OneShot($"workshop-orders-{shop.Id.Value}-{day}");
        int trials = Math.Max(1, (int)Math.Ceiling(orders.PerDay * 2));
        double p = Math.Min(1, orders.PerDay / trials);
        double total = 0;
        foreach (var (_, w) in orders.Items) total += w;
        for (int t = 0; t < trials; t++)
        {
            bool comes = rng.NextDouble() < p;
            double pick = rng.NextDouble() * total; // sorteia sempre: a sequência não depende de quantas vieram
            if (!comes) continue;
            string? obj = null;
            foreach (var (id, w) in orders.Items.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                pick -= w;
                obj = id;
                if (pick < 0) break;
            }

            if (obj is null || home.Item(obj) is not { Craft: { } craft } item || item.Price <= 0) continue;
            if (Open(ledger, shop.Id.Value) >= orders.Backlog || world.FindCity(shop.City) is not { } city || CareerWork.OutsideFunds(world, city) < item.Price) continue;
            Add(world, ledger, shop.Id.Value, obj, item.Resource, item.Price, craft.Hours, world.CurrentDate.TotalMilliseconds);
        }
    }

    private static int Open(CareerLedger ledger, long employer)
    {
        int n = 0;
        if (ledger.Crafts is { } list)
            foreach (var c in list)
                if (c.Employer == employer && c.Price > 0) n++;
        return n;
    }

    internal static CraftOrder Add(WorldState world, CareerLedger ledger, long employer, string obj, int resource, long price, int hours, long nowMs)
    {
        var order = new CraftOrder { Seq = ++ledger.NextCraft, Employer = employer, Object = obj, Resource = resource, Price = price, AtMs = nowMs, NeedMs = Math.Max(1, hours) * WorldMillis.PerHour };
        (ledger.Crafts ??= []).Add(order);
        world.CareersChanged();
        return order;
    }

    /// <summary>O trecho de <paramref name="workedMs"/> que o cargo com oficina passou no posto vai para a bancada do empregador: a peça em curso; sem ela, a próxima encomenda de fora que tem material,
    /// depois a peça da prateleira abaixo do <c>keep</c>. O material sai do estoque ao começar a peça. Sem nada a fazer, o trecho passa sem peça.</summary>
    public static void Work(WorldState world, TickContext? ctx, CareerJob job, CareerWorkshop workshop, long workedMs, long nowMs)
    {
        if (workedMs <= 0 || world.ObjectCatalog?.Home is not { } home || world.FindWorkplace(new WorkplaceId(job.Employer)) is not { } shop || world.Careers is not { } ledger) return;
        while (workedMs > 0 && Next(world, ledger, home, shop, workshop, job.Npc, nowMs) is { } piece)
        {
            long use = Math.Min(workedMs, piece.NeedMs - piece.DoneMs);
            piece.DoneMs += use;
            workedMs -= use;
            if (piece.DoneMs >= piece.NeedMs) Finish(world, ctx, ledger, shop, piece, nowMs);
        }

        world.CareersChanged();
    }

    /// <summary>A peça da bancada: a começada; senão a encomenda de fora mais antiga com material (o material sai agora); senão a da prateleira (a peça com menos estoque abaixo do <c>keep</c>, na
    /// ordem do catálogo). Nula: nada a fazer agora.</summary>
    private static CraftOrder? Next(WorldState world, CareerLedger ledger, HomeCatalog home, Workplace shop, CareerWorkshop workshop, long worker, long nowMs)
    {
        if (ledger.Crafts is { } list)
        {
            foreach (var c in list)
                if (c.Employer == shop.Id.Value && c.Started && (c.Maker is null || c.Maker == worker || LivingWorld.Simulation.Objects.Making.TakeOver(world, ledger, c, worker))) return c; // #304: o protótipo é de quem o imaginou
            foreach (var c in list)
                if (c.Employer == shop.Id.Value && !c.Started && home.Item(c.Object)?.Craft is { } craft && Take(shop, craft))
                {
                    c.Started = true;
                    return c;
                }
        }

        HomeItem? best = null;
        long bestStock = long.MaxValue;
        foreach (var item in home.Items)
        {
            if (item.Craft is not { } craft || item.Price <= 0) continue;
            long stock = shop.Stock.GetValueOrDefault(new ResourceType(item.Resource));
            if (stock >= workshop.Keep || stock >= bestStock || !Has(shop, craft)) continue;
            best = item;
            bestStock = stock;
        }

        if (best is null || !Take(shop, best.Craft!)) return null;
        var piece = Add(world, ledger, shop.Id.Value, best.Object, best.Resource, 0, best.Craft!.Hours, nowMs);
        piece.Started = true;
        LivingWorld.Simulation.Objects.Making.FirstCopy(world, piece, worker); // #304: quem não a sabe fazer demora mais na primeira e aprende
        return piece;
    }

    internal static bool Has(Workplace shop, HomeCraft craft)
    {
        foreach (var (key, need) in craft.Materials)
            if (shop.Stock.GetValueOrDefault(new ResourceType(int.Parse(key, CultureInfo.InvariantCulture))) < need) return false;
        return true;
    }

    private static bool Take(Workplace shop, HomeCraft craft)
    {
        if (!Has(shop, craft)) return false;
        foreach (var (key, need) in craft.Materials) shop.Withdraw(new ResourceType(int.Parse(key, CultureInfo.InvariantCulture)), need);
        return true;
    }

    /// <summary>A peça ficou pronta: a da prateleira vai ao estoque; a encomenda de fora sai do mapa e a economia de fora paga o preço ao caixa (o que ela tiver, nunca moeda nova).</summary>
    private static void Finish(WorldState world, TickContext? ctx, CareerLedger ledger, Workplace shop, CraftOrder piece, long nowMs)
    {
        ledger.Crafts!.Remove(piece);
        if (ledger.Crafts.Count == 0) ledger.Crafts = null; // o livro vazio não grava a lista
        if (piece.Maker is not null && LivingWorld.Simulation.Objects.Making.Finished(world, ctx, piece, nowMs)) return; // #304: o protótipo não vai à prateleira
        var resource = new ResourceType(piece.Resource);
        if (piece.Price <= 0)
        {
            shop.Deposit(resource, 1, world.EconomyRules);
            return;
        }

        long paid = 0;
        if (world.FindCity(shop.City) is { } city && (paid = Math.Min(piece.Price, CareerWork.OutsideFunds(world, city))) > 0 && city.TryDebitTreasury(new Money(paid)).IsSuccess)
        {
            shop.CreditTreasury(new Money(paid));
            world.RecordTreasury(city.Id, ctx?.CurrentTick ?? 0, revenue: 0, spending: paid);
        }

        world.RecordTrade(shop.Id, resource, nowMs / ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour), 1, paid);
    }

    /// <summary>As encomendas de fora abertas na oficina de <paramref name="employer"/> (para a medida e a tela).</summary>
    public static int OpenOrders(WorldState world, long employer) => world.Careers is { } ledger ? Open(ledger, employer) : 0;
}
