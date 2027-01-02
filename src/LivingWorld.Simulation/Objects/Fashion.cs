using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1534: uma peça na arara de uma loja: a peça, a cor e a estampa desta semana, o preço dela ali e a conservação (100 nova; o brechó vende usada).</summary>
public sealed record RackItem(FashionPiece Piece, string Color, string? Print, long Price, double Condition);

/// <summary>#1534: a peça como o cliente a desenha.</summary>
public sealed record PartView(string Slot, string Shape, string Name, string Color,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Print);

/// <summary>#1534: a escolha da roupa. Cada conjunto do guarda-roupa (<see cref="Garment"/>) é feito de peças do catálogo (<see cref="FashionRules"/>), escolhidas pelo gosto da pessoa: idade, renda da casa,
/// tempo, ocasião e jeito de ser, com o sorteio semeado do mundo. A roupa do ofício vem do uniforme do dado. Só roda na compra, na entrega, no uniforme e na partida: nada por tick.
/// Sem o bloco <c>fashion</c>, a roupa é um tipo e uma cor, como antes.</summary>
public static class Fashion
{
    public const string Top = "top", Bottom = "bottom", Full = "full", Feet = "feet", Head = "head", Over = "over";
    public static readonly IReadOnlyList<string> Slots = [Full, Top, Bottom, Over, Feet, Head];

    public static FashionRules? Rules(WorldState world) => Wardrobe.Rules(world)?.Fashion;

    private static int Draw(WorldRng rng, int count) => Math.Min(count - 1, (int)(rng.NextDouble() * count));

    // ------------------------------------------------------------------------------------------------ a loja

    /// <summary>O preço desta loja sobre o do catálogo: o do tipo dela e o do bairro (#1367).</summary>
    internal static double FactorAt(WorldState world, FashionStore? kind, Workplace store) => (kind?.PriceFactor ?? 1) * (world.Neighborhoods?.At(store.Location)?.Prices ?? 1);

    /// <summary>O que está nas araras da loja nesta semana: as peças que ela vende, no máximo o estoque de roupa dela, cada uma em até duas cores.</summary>
    public static IReadOnlyList<RackItem> Racks(WorldState world, FashionRules rules, Workplace store, int resource, long nowMs, Workplace? shoes) => shoes is null ? Racks(world, rules, store, resource, nowMs)
        : [.. Racks(world, rules, store, resource, nowMs).Where(r => r.Piece.Slot != Feet), .. Racks(world, rules, shoes, resource, nowMs).Where(r => r.Piece.Slot == Feet)];

    /// <summary>O que está nas araras de uma loja só.</summary>
    public static IReadOnlyList<RackItem> Racks(WorldState world, FashionRules rules, Workplace store, int resource, long nowMs)
    {
        long stock = store.Stock.GetValueOrDefault(new ResourceType(resource));
        if (stock <= 0) return [];
        var kind = rules.StoreOf(store.LocationType.Id);
        double factor = FactorAt(world, kind, store);
        long week = nowMs / (world.Calendar.HoursPerDay * (long)WorldMillis.PerHour) / Math.Max(1, rules.RackDays);
        var hung = new List<(double Order, RackItem Item)>();
        for (int i = 0; i < rules.Pieces.Count; i++)
        {
            var piece = rules.Pieces[i];
            if (piece.Price <= 0 || kind?.Tags is { } tags && (piece.Tag is null || !tags.Contains(piece.Tag))) continue;
            var rng = world.Rng.OneShot($"rack-{store.Id.Value}-{week}-{piece.Id}");
            double order = rng.NextDouble();
            int first = Draw(rng, piece.Colors.Count);
            for (int n = 0; n < Math.Min(2, piece.Colors.Count); n++)
            {
                string? print = piece.Prints is { Count: > 0 } prints && rng.NextDouble() < 0.5 ? prints[Draw(rng, prints.Count)] : null;
                double condition = kind?.Used is { Count: 2 } used ? Math.Round(used[0] + (used[1] - used[0]) * rng.NextDouble()) : 100;
                hung.Add((order + n, new RackItem(piece, piece.Colors[(first + n) % piece.Colors.Count], print, Math.Max(1, (long)Math.Round(piece.Price * factor)), condition)));
            }
        }

        return [.. hung.OrderBy(h => h.Order).ThenBy(h => h.Item.Piece.Id, StringComparer.Ordinal).Take((int)Math.Min(stock, hung.Count)).Select(h => h.Item)];
    }

    /// <summary>A loja que a pessoa escolhe, entre as da cidade dela com roupa à venda (e abertas, se <paramref name="open"/>): a de preço mais perto do bolso da casa, com um pouco do gosto de cada um.
    /// Nula sem nenhuma.</summary>
    public static Workplace? StoreFor(WorldState world, Npc npc, FashionRules rules, ClothesShop shop, long nowMs, bool open, string garment)
    {
        var resource = new ResourceType(shop.Resource);
        double fits = Math.Clamp(Means(world, npc) / rules.WeeklyMeans, 0.4, 2.5), best = double.MaxValue;
        Workplace? chosen = null;
        foreach (var w in world.Workplaces)
        {
            if (w.Closed || w.City != npc.City) continue;
            var kind = rules.StoreOf(w.LocationType.Id);
            if (kind is null && w.LocationType.Id != shop.LocationType || w.Stock.GetValueOrDefault(resource) < 1) continue;
            if (open && !PlacePantry.OpenAt(world, w, nowMs)) continue;
            if (!Dresses(rules, kind, garment)) continue;
            double factor = FactorAt(world, kind, w);
            double off = Math.Max(factor / fits, fits / factor) * (0.8 + 0.4 * world.Rng.DrawFor("fashion-store", npc.Id.Value * 1000 + w.Id.Value % 1000));
            if (kind is null) off *= 1.5; // o mercado do bairro vende o básico: com loja de roupa, é a segunda escolha
            if (off < best || off == best && w.Id.Value < chosen!.Id.Value) (best, chosen) = (off, w); // no empate, a mais antiga
        }

        return chosen;
    }

    /// <summary>A sapataria em que ela passa na mesma ida (aberta e atendida, se <paramref name="open"/>; a encomenda não depende disso): com estoque e com calçado para a ocasião, e que não veste o resto (a mais antiga da cidade). Nula sem nenhuma.</summary>
    internal static Workplace? ShoeStoreFor(WorldState world, Npc npc, FashionRules rules, ClothesShop shop, Workplace store, string garment, long nowMs, bool open)
    {
        foreach (var w in world.Workplaces)
        {
            if (w.Closed || w.Id == store.Id || w.City != npc.City || rules.StoreOf(w.LocationType.Id) is not { Tags: { } tags } kind || w.Stock.GetValueOrDefault(new ResourceType(shop.Resource)) < 1) continue;
            if (Dresses(rules, kind, garment) || open && !(PlacePantry.OpenAt(world, w, nowMs) && PlacePantry.Attended(world, w))) continue;
            foreach (var p in rules.Pieces) if (p.Slot == Feet && p.Tag is { } tag && tags.Contains(tag) && p.Kinds.Contains(garment)) return w;
        }

        return null;
    }

    /// <summary>A loja tem com que vestir este tipo de roupa (o de baixo e o de cima, o inteiro ou o agasalho)?</summary>
    private static bool Dresses(FashionRules rules, FashionStore? store, string garment)
    {
        bool top = false, bottom = false;
        foreach (var p in rules.Pieces)
        {
            if (!p.Kinds.Contains(garment) || store?.Tags is { } tags && (p.Tag is null || !tags.Contains(p.Tag))) continue;
            if (p.Slot is Full or Over) return true;
            top |= p.Slot == Top;
            bottom |= p.Slot == Bottom;
        }

        return top && bottom;
    }

    /// <summary>A renda por semana e por pessoa da casa: os salários de quem trabalha, divididos por todos.</summary>
    public static double Means(WorldState world, Npc npc)
    {
        if (world.Careers is not { } ledger || CareerWork.CatalogOf(world) is not { } catalog) return 0;
        double sum = 0;
        int people = 0;
        void Count(Npc n)
        {
            people++;
            if (ledger.JobOf(n.Id.Value) is { } job && catalog.Find(job.Career) is { } def && job.Level >= 0 && job.Level < def.Levels.Count)
                sum += def.Levels[job.Level].WagePerHour * def.Levels[job.Level].Hours * def.Levels[job.Level].Days.Count;
            else if (catalog.Pension is { } pension && n.AgeYears(world.CurrentDate) >= pension.MinAgeYears) sum += pension.Amount * 7.0 / pension.EveryDays;
        }

        if (npc.Household is { } hid && world.FindHousehold(hid) is { } home)
            foreach (var id in home.Members) { if (world.FindNpc(id) is { IsAlive: true } member) Count(member); }
        if (people == 0) Count(npc);
        return sum / people;
    }

    // ------------------------------------------------------------------------------------------------ a escolha

    /// <summary>A tarde típica desta época do ano no lugar (a média do dia mais 3 graus), <paramref name="ahead"/> anos adiante (0 a 1). Nula sem tempo no mundo.</summary>
    private static double? AfternoonC(WorldState world, double ahead)
    {
        if (world.ClimateRules.Weather is not { MeanTempC.Count: > 0 } weather) return null;
        var cal = world.Calendar;
        double year = cal.DaysPerMonth * (double)cal.MonthsPerYear;
        return weather.MeanTempAt((world.CurrentDate.TotalHours / cal.HoursPerDay + ahead * year) % year + 0.5, cal.DaysPerMonth, cal.MonthsPerYear) + 3;
    }

    /// <summary>O quanto a pessoa quer a peça para este tipo de roupa; 0: não serve para ela.</summary>
    private static double Liking(WorldState world, Npc npc, FashionRules rules, int index, FashionPiece piece, int age, double means, double? feelC)
    {
        if (piece.Ages is { Count: 2 } ages && (age < ages[0] || age > ages[1])) return 0;
        double w = piece.Weight * (piece.Sex?.GetValueOrDefault(npc.Sex.ToString(), 1) ?? 1);
        if (feelC is { } c && (piece.HotC is { } hot && c > hot || piece.ColdC is { } cold && c < cold)) w *= 0.08;
        if (piece.Traits is { } traits)
        {
            double pull = 1;
            foreach (var (trait, weight) in traits.OrderBy(t => t.Key, StringComparer.Ordinal)) pull += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0;
            w *= Math.Max(0.1, pull);
        }

        double dear = piece.Price / Math.Max(1, means * 0.08), wealth = Math.Clamp(means / rules.WeeklyMeans - 0.7, 0, 1.5); // quem ganha pouco foge da peça cara; quem ganha bem gosta dela
        return w / (1 + dear * dear * 0.3) * (1 + wealth * Math.Min(piece.Price, 60) / 30.0) * (0.3 + 1.7 * world.Rng.DrawFor("fashion-taste", npc.Id.Value * 1000 + index)); // o gosto de cada um por esta peça, sempre o mesmo
    }

    /// <summary>Monta uma roupa do tipo <paramref name="garment"/> para a pessoa, com o que está em <paramref name="racks"/> (nulo: qualquer peça do catálogo, a roupa de partida), gastando até
    /// <paramref name="budget"/>. Nulo se não dá para se vestir com isso. O calçado que já serve para a ocasião não se compra de novo.</summary>
    public static (IReadOnlyList<GarmentPart> Parts, long Price, double Condition)? Choose(WorldState world, Npc npc, FashionRules rules, string garment, IReadOnlyList<RackItem>? racks, long budget, string key)
    {
        int age = npc.AgeYears(world.CurrentDate);
        double means = Means(world, npc);
        string size = SizeOf(rules, npc, age);
        var rng = world.Rng.OneShot(key);
        double? feel = AfternoonC(world, racks is null ? rng.NextDouble() : 0); // a roupa que já se tem é de todas as estações; a que se compra é para agora
        var offers = new List<(RackItem Item, double Like)>();
        if (racks is not null) foreach (var item in racks) Add(item);
        else
            foreach (var piece in rules.Pieces)
                if (piece.Kinds.Contains(garment))
                    Add(new RackItem(piece, piece.Colors[Draw(rng, piece.Colors.Count)], piece.Prints is { Count: > 0 } prints && rng.NextDouble() < 0.5 ? prints[Draw(rng, prints.Count)] : null, 0, 100));

        void Add(RackItem item)
        {
            if (!item.Piece.Kinds.Contains(garment)) return;
            int index = 0;
            while (!ReferenceEquals(rules.Pieces[index], item.Piece)) index++;
            double like = Liking(world, npc, rules, index, item.Piece, age, means, feel);
            if (like > 0) offers.Add((item, like));
        }

        var parts = new List<GarmentPart>();
        long spent = 0;
        double condition = 100;
        long Cheapest(string slot) => offers.Where(o => o.Item.Piece.Slot == slot).Select(o => o.Item.Price).DefaultIfEmpty(long.MaxValue / 4).Min();
        bool Take(string slot, long keep = 0)
        {
            double sum = 0;
            foreach (var (item, like) in offers) if (item.Piece.Slot == slot && item.Price + spent + keep <= budget) sum += like;
            if (sum <= 0) return false;
            double at = rng.NextDouble() * sum;
            RackItem? picked = null;
            foreach (var (item, like) in offers)
            {
                if (item.Piece.Slot != slot || item.Price + spent + keep > budget) continue;
                picked = item;
                if ((at -= like) < 0) break;
            }

            spent += picked!.Price;
            condition = Math.Min(condition, picked.Condition);
            parts.Add(new GarmentPart(picked.Piece.Id, picked.Color, size, picked.Print, picked.Price));
            return true;
        }

        if (Cheapest(Over) < long.MaxValue / 4) return Take(Over) ? (parts, spent, condition) : null; // o agasalho é uma peça só
        double full = offers.Where(o => o.Item.Piece.Slot == Full).Sum(o => o.Like), split = offers.Where(o => o.Item.Piece.Slot == Top).Sum(o => o.Like);
        if (!(full > 0 && rng.NextDouble() * (full + split) < full && Take(Full)))
        {
            if (!Take(Top, keep: Cheapest(Bottom)) || !Take(Bottom)) return null;
        }

        if (!(racks is not null && rules.NewShoes > 0 && rng.NextDouble() < rules.NewShoes && Take(Feet))) // #1534: aproveita a ida e leva um par novo
        {
            if (OwnShoes(npc, rules, garment) is { } shoes) parts.Add(shoes with { Paid = 0 });
            else Take(Feet);
        }

        if (rng.NextDouble() < 0.15) Take(Head);
        return (parts, spent, condition);
    }

    /// <summary>O calçado de outra roupa da pessoa que serve para esta ocasião.</summary>
    private static GarmentPart? OwnShoes(Npc npc, FashionRules rules, string garment)
    {
        foreach (var g in npc.Wardrobe?.Items ?? [])
            foreach (var part in g.Parts ?? [])
                if (rules.Find(part.Piece) is { Slot: Feet } piece && piece.Kinds.Contains(garment)) return part;
        return null;
    }

    /// <summary>O tamanho da pessoa: o de criança pela idade; o de adulto pelo porte do corpo.</summary>
    public static string SizeOf(FashionRules rules, Npc npc, int age)
    {
        foreach (var child in rules.ChildSizes ?? [])
            if (age <= child.UpTo) return child.Name;
        int build = Math.Clamp(npc.Appearance?.Build ?? 50, 0, 99);
        return rules.AdultSizes[build * rules.AdultSizes.Count / 100];
    }

    // ------------------------------------------------------------------------------------------------ o uniforme e a partida

    /// <summary>O uniforme do ofício da pessoa, ou nulo se ela não tem ofício com uniforme.</summary>
    public static IReadOnlyList<GarmentPart>? Uniform(WorldState world, Npc npc, FashionRules rules)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is not { } job || rules.UniformOf(job.Career)?.Pieces is not { } worn) return null;
        string size = SizeOf(rules, npc, npc.AgeYears(world.CurrentDate));
        return [.. worn.Select(u => new GarmentPart(u.Piece, u.Color, size))];
    }

    /// <summary>O uniforme guardado é de outro ofício (mudou de emprego)?</summary>
    public static bool OldUniform(WorldState world, Npc npc, FashionRules rules, Garment g) =>
        Uniform(world, npc, rules) is { } now && (g.Parts is not { } was || was.Count != now.Count || now.Where((p, i) => was[i].Piece != p.Piece || was[i].Color != p.Color).Any());

    /// <summary>As peças de uma roupa dada à pessoa (a de partida, a do trabalho), sem preço.</summary>
    public static IReadOnlyList<GarmentPart>? Given(WorldState world, Npc npc, FashionRules? rules, ClothesKind kind, int id) =>
        rules is null ? null : kind.Issued ? Uniform(world, npc, rules) : Choose(world, npc, rules, kind.Id, null, long.MaxValue / 4, $"fashion-{npc.Id.Value}-{id}-{world.CurrentDate.TotalMilliseconds}")?.Parts;

    /// <summary>A partida do mundo: com os empregos já dados, cada um ganha as peças da roupa que tem, pela renda da casa.</summary>
    public static void DressAll(WorldState world)
    {
        if (Wardrobe.Rules(world) is not { Fashion: { } rules } clothes) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Wardrobe is not { } closet) continue;
            double care = 0.7 + 0.3 * Math.Min(1, Means(world, npc) / rules.WeeklyMeans); // quem ganha pouco usa a roupa por mais tempo
            npc.SetWardrobe(closet with { Items = [.. closet.Items.Select(g => g with { Parts = null, Condition = Math.Max(clothes.WornOutBelow, Math.Round(g.Condition * care, 1)) })] });
            foreach (var g in closet.Items)
                if (clothes.Find(g.Kind) is { } kind && Given(world, npc, rules, kind, g.Id) is { } parts)
                    npc.SetWardrobe(npc.Wardrobe with { Items = [.. npc.Wardrobe.Items.Select(x => x.Id == g.Id ? x with { Parts = parts } : x)] });
        }
    }

    // ------------------------------------------------------------------------------------------------ o que a roupa faz

    /// <summary>O calor que as peças somam ao do tipo de roupa.</summary>
    public static double WarmthC(FashionRules? rules, Garment g)
    {
        double sum = 0;
        if (rules is null || g.Parts is not { Count: > 0 } parts) return sum;
        var pieces = ById.GetValue(rules, static r => // perguntado a cada conta do humor: procura-se pelo nome, não peça por peça
        {
            var by = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var piece in r.Pieces) by.TryAdd(piece.Id, piece.WarmthC);
            return by;
        });
        for (int i = 0; i < parts.Count; i++) sum += pieces.GetValueOrDefault(parts[i].Piece);
        return sum;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FashionRules, Dictionary<string, double>> ById = new();

    /// <summary>A formalidade da roupa: a média das peças, de 0 (praia) a 1 (terno); nula sem peças.</summary>
    public static double? Formality(FashionRules? rules, Garment g)
    {
        if (rules is null || g.Parts is not { Count: > 0 } parts) return null;
        double sum = 0;
        for (int i = 0; i < parts.Count; i++) sum += rules.Find(parts[i].Piece)?.Formal ?? 0.4;
        return sum / parts.Count;
    }

    /// <summary>As peças para o cliente desenhar; nulo sem elas.</summary>
    public static IReadOnlyList<PartView>? View(FashionRules? rules, Garment g)
    {
        if (rules is null || g.Parts is not { Count: > 0 } parts) return null;
        var seen = new List<PartView>(parts.Count);
        foreach (var part in parts)
            if (rules.Find(part.Piece) is { } piece) seen.Add(new PartView(piece.Slot, piece.Shape, piece.Name, part.Color, part.Print));
        return seen;
    }

    /// <summary>A roupa em palavras para o aviso: a peça que mais aparece ("vestido", "camiseta e calça jeans").</summary>
    public static string Words(FashionRules rules, IReadOnlyList<GarmentPart> parts) =>
        string.Join(" e ", parts.Where(p => p.Paid > 0).Select(p => rules.Find(p.Piece)?.Name.ToLowerInvariant()).OfType<string>().Take(2));
}
