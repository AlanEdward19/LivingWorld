using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que quem joga pede na roda «Sua vida»: ver o que sabe, comprar a peça, pôr uma poção no fogo, beber, apagar o que alguém viu.</summary>
internal static class StudyWheel
{
    private const string Grades = "study-grades", Brew = "study-brew", Drink = "study-drink", Erase = "study-erase",
        Paper = "study-paper", Back = "study-back", Travel = "study-go", Join = "study-join", Found = "study-found", Ride = "study-ride", Tale = "study-tale",
        Post = "study-work", Quit = "study-quit", Ware = "study-ware", Key = "study-key", Ask = "study-ask", Resign = "study-resign";
    internal const string Buy = "study-buy", Change = "study-change", Teach = "study-teach";
    private const int ShopCells = 8, TrustToAsk = 30;
    private const int NewsShown = 5;
    internal static readonly long[] Changes = [10, 50, 200];

    internal static bool Owns(string head) => head is Grades or Buy or Brew or Drink or Erase or Paper or Change or Back or Travel or Join or Found or Ride or Tale or Post or Quit or Ware or Key or Ask or Teach or Resign;

    internal static void ForSelf(WorldState world, Npc npc, List<OfferUse> uses)
    {
        if (world.PowerStudy is null || StudyPeople.Rules(world) is not { } rules || !StudyPeople.Folk(world, rules, npc)) return;
        void Add(string verb, string text) => uses.Add(new OfferUse(verb, text, 0, null, false));
        Add(Grades, "Ver o que você já sabe de magia");
        foreach (var kit in StudyKits.All(rules))
            if (StudyKits.Lacks(world, npc, kit) && AtShop(world, npc, kit)) Add($"{Buy}:{kit.Artifact}", kit.Price > 0 ? $"Comprar {kit.Artifact} ({StudyMoney.Price(world, kit.Price)})" : $"Pegar {kit.Artifact}");
        if (rules.Society is { } society)
        {
            if (society.Relics is not null || society.Figures is not null) Add(Tale, society.Relics is { } relics ? $"Ouvir a história: {relics.Name}" : "Perguntar quem é quem");
            if (society.Paper is { } paper && world.PowerStudy.Commons is { News.Count: > 0 }) Add(Paper, $"Ler {paper.Name}");
            if (society.Coin is { } coin && StudyMoney.AtBank(world, coin, npc))
            {
                foreach (long amount in Changes) if (npc.Wallet.Amount >= amount) Add($"{Change}:{amount}", $"Trocar {amount} moedas por {StudyMoney.Text(coin, amount * coin.PerCoin * (1000 - coin.FeePm) / 1000)}");
                if (StudyPeople.Of(world, npc.Id)?.Purse >= coin.PerCoin) Add(Back, "Trocar o dinheiro do povo por moedas comuns");
            }
            if (society.Line is { } line && StudyTrains.Stop(world, line, npc) is { } toSchool && !StudyTrains.Taken(world, line, npc, toSchool))
                Add(Ride, $"Embarcar: {line.Name}, até {(toSchool ? PlaceName(world, line.School) : line.Platform)} (sai em {StudyTrains.WaitS(line, world.CurrentDate.TotalMilliseconds, toSchool)} s{(line.Price > 0 ? $", {(society.Coin is { } pay ? StudyMoney.Text(pay, line.Price) : $"{line.Price} moedas")}" : "")})");
            if (society.Passages is { } passages)
                foreach (var (stop, _) in StudyChimneys.From(world, passages, npc))
                    Add($"{Travel}:{stop}", $"{Capital(passages.Name)}: {(stop == StudyChimneys.Home ? "para casa" : $"até {PlaceName(world, stop)}")}{(passages.Price > 0 ? $" ({(society.Coin is { } money ? StudyMoney.Text(money, passages.Price) : $"{passages.Price} moedas")})" : "")}");
        }
        Livelihood(world, rules, npc, Add);
        if (StudyFoundations.Refusal(world, rules, npc) is null) Add(Found, $"Fundar uma escola ({(rules.Society?.Founding ?? StudyFounding.Default).Cost} moedas)");
        if (StudyPeople.Of(world, npc.Id) is not { } page) return;
        foreach (var brew in rules.Brews)
        {
            if (page.Skill.ContainsKey(brew.Id) && page.Brewing is null) Add($"{Brew}:{brew.Id}", $"Preparar {brew.Name}");
            if (page.Vials?.Count(f => f.Brew == brew.Id) is > 0 and var left) Add($"{Drink}:{brew.Id}", $"Beber {brew.Name} ({left})");
        }
    }

    /// <summary>O trabalho, as miudezas, as chaves andantes e a vaga de professor.</summary>
    private static void Livelihood(WorldState world, PowerStudyRules rules, Npc npc, Action<string, string> add)
    {
        if (rules.Society is not { } society) return;
        var at = PlayerGround.PoseOf(world, npc);
        if (society.Trades is { } trades)
            foreach (var place in world.Workplaces)
            {
                if (trades.Post(place.LocationType.Id) is null || !StudySecrets.Near(place.Location, at, ShopCells)) continue;
                string name = PlaceName(world, place.LocationType.Id);
                if (npc.Employer == place.Id) add($"{Quit}:{place.Id.Value}", $"Deixar o trabalho em {name}");
                else if (StudyTradesLife.CanTake(world, trades, npc, place)) add($"{Post}:{place.Id.Value}", $"Pedir trabalho em {name} ({StudyMoney.Price(world, trades.Wage)} por dia)");
                for (int i = 0; i < trades.Wares.Count; i++)
                    if (trades.Wares[i].Place == place.LocationType.Id && place.Employees.Count > 0) add($"{Ware}:{i}", $"Comprar {trades.Wares[i].Name} ({StudyMoney.Price(world, trades.Wares[i].Price)})");
            }
        if (society.Waykeys is { } keys)
            foreach (var (key, _, name) in StudyWaykeysLife.Near(world, keys, npc))
                add($"{Key}:{key.Id}", $"Encostar em {key.Thing}: {keys.Name} até {name}{(StudyWaykeysLife.Wait(world, keys) is > 0 and var wait ? $" (acorda em {wait} h)" : "")}");
        if (society.Journey is not { } journey) return;
        if (StudyPeople.Of(world, npc.Id)?.Teaches is { } post) add(Resign, $"Deixar a vaga de professor em {society.School(post)?.Name ?? "a escola"}");
        else if (StudyJourneys.TeachRefusal(world, rules, journey, npc) is null) add(Teach, $"Pedir vaga de professor em {society.School(StudyPeople.Of(world, npc.Id)?.School)!.Name}");
    }

    internal static void WithPerson(WorldState world, Npc npc, Npc other, List<OfferUse> uses)
    {
        if (world.PowerStudy is not null && StudyPeople.Rules(world) is { Society.Journey: not null } ways && StudyPeople.Folk(world, ways, other) && other.AgeYears(world.CurrentDate) >= 18 && StudyJourneys.Aware(world, ways, npc) && StudyJourneys.Suspects(world, npc, other))
            uses.Add(new OfferUse(Ask, $"Pedir a {other.Name} para aprender magia", 0, null, false));
        if (world.PowerStudy is { Secrets.Count: > 0 } && StudyPeople.Rules(world) is { } rules && StudySecrets.CanErase(world, rules, npc) && StudySecrets.Remembers(world, other.Id))
            uses.Add(new OfferUse(Erase, "Apagar o que viu de magia", 0, null, false));
        if (world.PowerStudy is not null && StudySocietyLife.Rules(world) is { Circle: { } circle, Council: not null } && StudyPeople.Of(world, other.Id) is { Circle: true } && StudyPeople.Of(world, npc.Id) is { Circle: false }
            && npc.AgeYears(world.CurrentDate) >= circle.FromAgeYears && world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(other.Id, npc.Id), out var bond) && bond.Trust >= TrustToAsk
            && world.Npcs.Count(n => n.IsAlive && StudyPeople.Of(world, n.Id)?.Circle == true) < circle.Most)
            uses.Add(new OfferUse(Join, $"Aceitar o convite de {circle.Name}", 0, null, false));
    }

    /// <summary>Perto da loja que vende a peça; se o mundo não tem nenhuma, a encomenda sai de qualquer lugar.</summary>
    internal static bool AtShop(WorldState world, Npc npc, StudyKit kit)
    {
        var at = PlayerGround.PoseOf(world, npc);
        bool any = false;
        foreach (var shop in world.Workplaces)
        {
            if (shop.Closed || shop.LocationType.Id != kit.Shop) continue;
            any = true;
            if (Math.Abs(shop.Location.X - at.X) <= ShopCells && Math.Abs(shop.Location.Y - at.Y) <= ShopCells) return true;
        }
        return !any;
    }

    internal static Result<string> Do(WorldState world, TickContext ctx, Npc npc, Npc? other, string head, string arg)
    {
        if (StudyPeople.Rules(world) is not { } rules) return Result<string>.Fail($"{PlayerCommands.Conflict} isto não cabe agora");
        switch (head)
        {
            case Grades: return Result<string>.Ok($"done|{Report(world, rules, npc)}");
            case Buy: return Said(StudyKits.Buy(world, ctx, npc, StudyKits.All(rules).First(k => k.Artifact == arg)), $"Você agora tem {arg}.");
            case Brew:
                var brew = rules.Brew(arg)!;
                return Said(StudyBrews.Start(world, ctx, npc, brew), $"O caldeirão está no fogo: {brew.Name}.");
            case Drink: return Said(StudyBrews.Drink(world, ctx, npc, arg), $"Você bebeu {rules.Brew(arg)!.Name}.");
            case Paper: return Result<string>.Ok($"done|{string.Join(" ", world.PowerStudy!.Commons!.News.AsEnumerable().Reverse().Take(NewsShown).Select(n => n.Text))}");
            case Change:
                var coin = rules.Society!.Coin!;
                return Said(StudyMoney.Buy(world, coin, npc, long.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)), $"Você leva agora {StudyMoney.Text(coin, StudyPeople.Of(world, npc.Id)?.Purse ?? 0)}.");
            case Back: return Said(StudyMoney.Sell(world, rules.Society!.Coin!, npc), "Você trocou tudo por moedas comuns.");
            case Travel: return Said(StudyChimneys.Go(world, ctx, rules, npc, int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)), $"Um punhado de {rules.Society!.Passages!.Name}, e você já chegou.");
            case Ride: return Said(StudyTrains.Board(world, ctx, rules, npc), $"Espere na beira: {rules.Society!.Line!.Name} já vem.");
            case Tale: return Result<string>.Ok($"done|{StudyLegends.Tale(world, rules.Society!)}");
            case Found: return Said(StudyFoundations.Refusal(world, rules, npc) ?? StudyFoundations.Found(world, ctx, rules, npc, []), "A obra da sua escola começou.");
            case Post:
                var place = world.FindWorkplace(new WorkplaceId(int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)))!;
                StudyTradesLife.Take(ctx, npc, place);
                return Said(null, $"O posto em {PlaceName(world, place.LocationType.Id)} é seu. Fique por lá durante o dia: o pagamento sai às nove.");
            case Quit:
                var left = world.FindWorkplace(new WorkplaceId(int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)))!;
                StudyTradesLife.Leave(world, ctx, npc, left);
                return Said(null, $"Você deixou {PlaceName(world, left.LocationType.Id)}.");
            case Ware:
                var ware = rules.Society!.Trades!.Wares[int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)];
                var shop = world.Workplaces.Where(w => w.LocationType.Id == ware.Place).OrderByDescending(w => StudySecrets.Near(w.Location, PlayerGround.PoseOf(world, npc), ShopCells)).First();
                return Said(StudyTradesLife.Buy(world, ctx, npc, ware, shop, rules.Society.Coin), $"Você levou {ware.Name}.");
            case Key: return Said(StudyWaykeysLife.Touch(world, ctx, rules.Society!.Waykeys!, npc, arg), "O chão some por um instante, e você já está do outro lado.");
            case Teach: return Said(null, $"A vaga é sua em {StudyJourneys.Engage(world, ctx, rules, npc)}. Esteja lá na hora da aula.");
            case Resign:
                StudyPeople.Edit(world, npc.Id).Teaches = null;
                return Said(null, "Você deixou a vaga de professor.");
            case Ask:
                if (StudyJourneys.Refusal(world, rules, rules.Society!.Journey!, npc, other!) is { } early) return Said(early, "");
                var (mark, passed) = StudyJourneys.Ask(world, ctx, rules, rules.Society!.Journey!, npc, other!);
                return Said(null, passed ? $"Você passou na prova de entrada ({mark / 10}%). {(StudyPeople.Of(world, npc.Id)?.Master is > 0 ? $"Já passou da idade da escola: {other!.Name} vai ensinar você em casa, às {rules.Society.Journey!.MasterHour} h, dia sim, dia não." : "A carta da escola já chegou.")}"
                    : $"Você não passou na prova de entrada ({mark / 10}%). Dá para tentar de novo em {rules.Society.Journey!.RetryDays} dias.");
            case Join:
                StudyCircles.Join(world, ctx, rules.Society!.Council!, npc, other);
                return Said(null, $"Agora você é de {rules.Society.Circle!.Name}, e sabe lançar o que {rules.Society.Council!.Name} proíbe. Se virem, você vai preso.");
            default:
                StudySecrets.Erase(world, ctx, npc, other!);
                return Said(null, $"{other!.Name} não se lembra mais do que viu.");
        }
    }

    private static Result<string> Said(string? why, string text) => why is null ? Result<string>.Ok($"done|{text}") : Result<string>.Fail($"{PlayerCommands.Conflict} {why}");

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string PlaceName(WorldState world, int type) => world.DeclaredNames?.LocationTypes?.GetValueOrDefault(type) ?? $"o lugar {type}";

    /// <summary>De que família, escola e casa é, a última nota, a peça e o dinheiro; vazio num mundo sem essa sociedade.</summary>
    private static string Belongs(StudySociety? society, StudyPerson page)
    {
        if (society is null) return "";
        var lines = new List<string>();
        if (society.Kin is { } kin && page.Kin > 0) lines.Add($"Família: {StudyFamilies.NameOf(kin, page.Kin)}");
        if (society.School(page.School) is { } school) lines.Add($"{school.Name}{(StudySchools.HouseOf(society, page) is { } house ? $", casa {house.Name}" : "")}");
        if (page.Grade is { } grade) lines.Add($"Última prova: {grade} ({page.Passed} vencidas)");
        if (page.Wand is { } wand) lines.Add($"{Capital(society.Wands?.Artifact ?? "peça")}: {wand.Wood}, miolo de {wand.Core}, {(wand.Fit >= 600 ? "combina com você" : wand.Fit >= 400 ? "aceita você" : "é teimosa com você")}{(wand.Trust < 700 ? ", e anda desconfiada" : "")}");
        if (society.Coin is { } coin) lines.Add($"Você leva {StudyMoney.Text(coin, page.Purse)}");
        if (society.Curse(page.Curse) is { } curse) lines.Add($"Você tem {curse.Name}");
        return lines.Count == 0 ? "" : string.Join(". ", lines) + ". ";
    }

    private static string Report(WorldState world, PowerStudyRules rules, Npc npc)
    {
        string belongs = StudyPeople.Of(world, npc.Id) is { } mine ? Belongs(rules.Society, mine) : "";
        if (string.Join(", ", StudyLegends.NamesOf(world, npc)) is { Length: > 0 } relics) belongs += $"Com você está {relics}. ";
        if (StudyPeople.Of(world, npc.Id) is not { Skill.Count: > 0 } page) return $"{belongs}Você ainda não aprendeu nada.{Next(world, rules, npc)}";
        var lines = page.Skill.Select(s => $"{(rules.Spell(s.Key) is { Word.Length: > 0 } spell ? $"{Realtime.PowerEffects.Find(world, s.Key)?.Name ?? s.Key} («{spell.Word}»{(spell.Gesture.Length > 0 ? $", {spell.Gesture}" : "")})" : rules.Brew(s.Key)?.Name ?? s.Key)}: {s.Value / 10}%");
        return $"{belongs}Aulas: {page.LessonHours} h. {string.Join("; ", lines)}.{Next(world, rules, npc)}";
    }

    /// <summary>A próxima aula em que a pessoa cabe: qual e quando.</summary>
    private static string Next(WorldState world, PowerStudyRules rules, Npc npc)
    {
        if (StudyLessons.Next(world, rules, npc) is not { } next) return "";
        long days = (world.CurrentDate.TotalHours + Math.Max(0, next.HoursAhead)) / world.Calendar.HoursPerDay - world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        return $" Próxima aula: {next.Lesson.Name}, {(next.HoursAhead <= 0 ? "agora, desde" : days == 0 ? "hoje" : days == 1 ? "amanhã" : $"em {days} dias")} {(next.HoursAhead <= 0 ? "as" : "às")} {next.Lesson.Hour} h.";
    }
}
