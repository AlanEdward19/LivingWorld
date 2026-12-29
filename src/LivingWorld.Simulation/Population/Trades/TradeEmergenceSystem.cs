using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Trades;

/// <summary>Ofícios que nascem da prática (#96). Uma vez por mês, com o bloco <c>EmergentTrades</c>: quem trabalha num lugar que paga e
/// domina outra habilidade soma um mês de prática dessa junção; quem viveu do trabalho sem ofício (<see cref="TradeWork"/>) soma o dele.
/// Quando gente bastante da mesma cidade a repete por tempo bastante, ela passa a ser um ofício: id e habilidade novos sorteados do RNG do
/// mundo, no catálogo, no lugar de trabalho e na tabela de salário; quem o praticava passa a exercê-lo (se não perde com isso), os outros o aprendem deles e os
/// jovens o escolhem. Sem ninguém que o exerça, é esquecido.</summary>
[LivingCapability("TRADES", Events = [WorldEventKind.TradeEmerged, WorldEventKind.TradeForgotten], Consumers = ["timeline.trades", "inspector.npc.skills"])]
[RunsAfter(typeof(SkillPracticeSystem))]
[RunsAfter(typeof(SkillTeachingSystem))]
public sealed class TradeEmergenceSystem(SkillsRules skillsRules) : ISimulationSystem
{
    public const string SystemName = "trade-emergence";

    /// <summary>Os ids nascidos ficam longe dos escritos à mão nos cenários.</summary>
    private const int FirstId = 1_000_000, IdRange = 1_000_000;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.EmergentTradeRules is not { } rules) return;
        CountPractice(world, rules);
        if (world.TradeBook is not { } book) return;
        Recognize(world, ctx, rules, book);
        Adopt(world, ctx, rules, book);
        Remember(world, ctx, rules, book);
        NameAndCount(world, ctx, book);
    }

    /// <summary>Um mês a mais para quem praticou, um a menos para quem parou; quem morreu sai do livro.</summary>
    private void CountPractice(WorldState world, EmergentTradeRules rules)
    {
        var skills = world.SkillsFor(skillsRules);
        int most = rules.MinMonths * 2;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive && JoinedSkills(world, rules, skills, npc) is { } key)
                world.TradesToWrite().Practice(npc.Id.Value, key).Hours += rules.MinActivityHours;

        if (world.TradeBook is not { Practices.Count: > 0 }) return;
        var practices = world.TradesToWrite().Practices;
        for (int i = practices.Count - 1; i >= 0; i--)
        {
            var p = practices[i];
            bool enough = p.Hours >= rules.MinActivityHours;
            p.Months = Math.Clamp(p.Months + (enough ? 1 : -1), 0, most);
            p.Idle = enough ? 0 : p.Idle + 1;
            p.Hours = 0;
            if (p.Months == 0 || world.FindNpc(new NpcId(p.Npc)) is not { IsAlive: true }) practices.RemoveAt(i);
        }
    }

    /// <summary>A junção que a pessoa pratica: o lugar onde trabalha (e que paga) e as duas habilidades, a do ofício e a melhor das outras,
    /// as duas acima do mínimo. Nula para quem só domina a própria.</summary>
    private static string? JoinedSkills(WorldState world, EmergentTradeRules rules, SkillsRules skills, Npc npc)
    {
        if (npc.Employer is not { } employer || world.FindWorkplace(employer) is not { } place || place.PayrollFailed) return null;
        if (world.IsHeld(npc.Id)) return null; // #165: preso ou sequestrado guarda o emprego, mas não o pratica
        if (!world.EconomyCatalog.LocationTypeByProfession.TryGetValue(npc.Profession.Id, out int type) || type != place.LocationType.Id) return null;
        if (!skills.SkillByProfession.TryGetValue(npc.Profession.Id, out var own)) return null;
        double floor = rules.MinSkillPercent / 100.0 * skills.Cap;
        if (npc.Skills.Get(own) < floor) return null;
        if (skills.PartsBySkill?.TryGetValue(own.Id, out var parts) == true) return EmergentTrade.PlaceKey(type, parts); // já exerce a junção

        int best = -1;
        double bestLevel = floor;
        foreach (var (id, level) in npc.Skills.Values)
        {
            if (id == own.Id || id == skills.TeachingSkill.Id || skills.PartsBySkill?.ContainsKey(id) == true || level < floor) continue;
            if (IsActivitySkill(world, id)) continue; // a obra e a água têm a chave delas
            if (best < 0 || level > bestLevel || (level == bestLevel && id < best)) (best, bestLevel) = (id, level);
        }
        return best < 0 ? null : EmergentTrade.PlaceKey(type, [Math.Min(own.Id, best), Math.Max(own.Id, best)]);
    }

    private static bool IsActivitySkill(WorldState world, int skillId) =>
        world.TradeBook?.Trades.Exists(t => t.SkillId == skillId) == true;

    private void Recognize(WorldState world, TickContext ctx, EmergentTradeRules rules, TradeBook book)
    {
        var groups = new SortedDictionary<(CityId City, string Key), List<Npc>>(Comparer<(CityId City, string Key)>.Create(static (a, b) =>
        {
            int city = a.City.Value.CompareTo(b.City.Value);
            return city != 0 ? city : string.CompareOrdinal(a.Key, b.Key);
        }));
        foreach (var p in book.Practices)
        {
            if (p.Months < rules.MinMonths || book.FindKey(p.Key) is { Forgotten: false }) continue;
            if (world.FindNpc(new NpcId(p.Npc)) is not { IsAlive: true } npc) continue;
            if (!groups.TryGetValue((npc.City, p.Key), out var people)) groups[(npc.City, p.Key)] = people = [];
            people.Add(npc);
        }
        foreach (var ((city, key), people) in groups)
        {
            if (people.Count < rules.MinPractitioners) continue;
            var known = book.FindKey(key);
            if (known is { Forgotten: false }) continue; // outra cidade o reconheceu neste mesmo mês
            if (book.Living >= rules.MaxTrades) continue;
            if (ctx.OneShot($"trade-recognized-{city.Value}-{key}-{ctx.CurrentTick}").NextDouble() * 1000 >= rules.RecognitionChancePm) continue;
            if (known is not null)
            {
                known.Forgotten = false;
                known.IdleMonths = 0;
                world.OfferTrade(known, offered: true);
                Log(ctx, WorldEventKind.TradeEmerged, known, city, people[0]);
                continue;
            }
            Found(world, ctx, rules, city, key, people);
        }
    }

    private void Found(WorldState world, TickContext ctx, EmergentTradeRules rules, CityId city, string key, List<Npc> people)
    {
        var skills = world.SkillsFor(skillsRules);
        var trade = new EmergentTrade { Key = key, City = city, FoundedTick = ctx.CurrentTick };
        var book = world.TradesToWrite();
        trade.ProfessionId = NewId(ctx, "profession", key, id => world.PopulationCatalog.ProfessionIds.Contains(id) || book.Find(id) is not null
            || skills.SkillByProfession.ContainsKey(id));
        trade.SkillId = NewId(ctx, "skill", key, id => book.Trades.Exists(t => t.SkillId == id) || world.Trades?.Skills.Any(s => s.SkillId == id) == true);

        ProfessionProfile? profile = null;
        if (key.StartsWith("place:", StringComparison.Ordinal))
        {
            var (type, parts) = ParsePlace(key);
            int from = OriginOf(world, skills, people, type, parts);
            var ofTheTrade = people.FindAll(p => p.Profession.Id == from);
            if (ofTheTrade.Count == 0) ofTheTrade = people;
            trade.LocationTypeId = type;
            trade.FromProfessionId = from;
            trade.Skills = parts;
            profile = skills.Vocation.Profiles.GetValueOrDefault(from);
            // o salário sobe tanto quanto quem junta as duas habilidades rende a mais que quem só tem a do ofício
            if (world.EconomyRules.WageByProfession.TryGetValue(from, out long paid) && skills.SkillByProfession.TryGetValue(from, out var own))
                trade.Wage = (long)Math.Round(paid * ofTheTrade.Average(p => (1 + JoinedLevel(rules, skills, p, own.Id, parts) / skills.Cap) / (1 + p.Skills.Get(own) / skills.Cap)),
                    MidpointRounding.AwayFromZero);
        }
        else trade.Activity = key["activity:".Length..];

        var founder = people[0];
        double best = -1;
        foreach (var person in people)
        {
            double level = trade.Skills.Count > 0 ? trade.Skills.Sum(s => person.Skills.Get(new SkillType(s))) : person.AgeYears(world.CurrentDate);
            if (level > best) (founder, best) = (person, level);
        }
        trade.Founder = founder.Id.Value;
        trade.Culture = founder.Culture.Id;
        book.Trades.Add(trade);
        world.AddTrade(trade, new TradeLink(trade.ProfessionId, trade.SkillId, profile),
            new TradeSkill(trade.SkillId, LearnRate: rules.LearnRatePm / 1000.0, Parts: trade.Skills.Count > 0 ? trade.Skills : null));
        Log(ctx, WorldEventKind.TradeEmerged, trade, city, founder);
        Denominating.Give(world, ctx, EntityOf(trade), founder.Culture.Id, founder.Id.Value); // nasce com o nome que o povo do fundador lhe deu
    }

    /// <summary>Quem já pratica o que virou ofício passa a exercê-lo, se está no lugar dele (ou ainda vive dele, no trabalho sem lugar). A quem um jogador conduz,
    /// a vida propõe (#955).</summary>
    private void Adopt(WorldState world, TickContext ctx, EmergentTradeRules rules, TradeBook book)
    {
        if (book.Trades.Count == 0) return;
        var skills = world.SkillsFor(skillsRules);
        foreach (var p in book.Practices)
        {
            if (book.FindKey(p.Key) is not { } trade || world.FindNpc(new NpcId(p.Npc)) is not { } npc || !CanTakeUp(world, rules, skills, book, p, trade, npc)) continue;
            if (npc.ControllerId is not null) LivingWorld.Simulation.Players.LifeOfferActs.AskTrade(world, npc, trade);
            else if (!LivingWorld.Simulation.Players.LifeOffers.Declined(world, npc, LivingWorld.Simulation.Players.LifeOfferActs.NewTrade, subject: trade.ProfessionId))
                TakeUp(world, ctx, rules, skills, trade, npc); // o corpo que o jogador largou respeita a recusa dele pelos dias de sempre
        }
    }

    /// <summary>A pessoa pode, e quer, passar a viver deste ofício agora.</summary>
    private static bool CanTakeUp(WorldState world, EmergentTradeRules rules, SkillsRules skills, TradeBook book, TradePractice p, EmergentTrade trade, Npc npc)
    {
        if (p.Months < rules.MinMonths || trade.Forgotten || !npc.IsAlive || npc.Profession.Id == trade.ProfessionId) return false;
        if (world.IsHeld(npc.Id)) return false; // #165: na cela ninguém troca de ofício; solto, se ainda o pratica, sim
        if (!world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))) return false;
        if (trade.LocationTypeId is { } type)
            return npc.Employer is { } employer && world.FindWorkplace(employer)?.LocationType.Id == type
                && skills.SkillByProfession.ContainsKey(npc.Profession.Id) && WorthIt(world, skills, npc, trade);
        // só quem ainda vive disto: quem largou há anos ou se aposentou (#760) guarda os meses, não o trabalho
        if (world.HasWork(npc) || p.Idle > 0 || HouseholdCare.IsRetired(world, npc.Id)) return false;
        // quem vive de dois trabalhos sem lugar fica com o que já é o seu enquanto o pratica
        return book.Find(npc.Profession.Id) is not { Activity: { } mine } || book.FindPractice(p.Npc, EmergentTrade.ActivityKey(mine)) is not { Idle: 0 };
    }

    /// <summary>Ninguém troca o ofício por um que paga menos, a não ser que combine tanto mais com ele que valha a pena: a mesma conta com que se escolhe
    /// um emprego (salário × o quanto combina).</summary>
    private static bool WorthIt(WorldState world, SkillsRules skills, Npc npc, EmergentTrade trade)
    {
        var wages = world.EconomyRules.WageByProfession;
        long now = wages.GetValueOrDefault(npc.Profession.Id), then = wages.TryGetValue(trade.ProfessionId, out long paid) ? paid : trade.Wage ?? 0;
        return then >= now || then * VocationMechanic.JobValueFit(skills, npc, new ProfessionType(trade.ProfessionId)) > now * VocationMechanic.JobValueFit(skills, npc, npc.Profession);
    }

    private static void TakeUp(WorldState world, TickContext ctx, EmergentTradeRules rules, SkillsRules skills, EmergentTrade trade, Npc npc)
    {
        if (trade.LocationTypeId is not null)
        {
            var skill = new SkillType(trade.SkillId);
            double level = JoinedLevel(rules, skills, npc, skills.SkillByProfession[npc.Profession.Id].Id, trade.Skills);
            if (level > npc.Skills.Get(skill)) npc.GainSkill(skill, level - npc.Skills.Get(skill), skills.Cap);
        }
        else npc.ChangeTrade(TradeWork.PlacedTradeOf(world, npc), ctx.CurrentTick); // o ofício de antes que fica guardado é o que tem lugar
        npc.ChangeTrade(new ProfessionType(trade.ProfessionId), ctx.CurrentTick);
    }

    /// <summary>O sim de quem um jogador conduz: a mesma regra e a mesma troca do morador; o motivo, se já não vale.</summary>
    internal static string? TakeUpAsked(WorldState world, TickContext ctx, Npc npc, long profession)
    {
        if (world.EmergentTradeRules is not { } rules || world.TradeBook is not { } book || book.Trades.Find(t => t.ProfessionId == profession) is not { Forgotten: false } trade)
            return "esse ofício já não existe";
        if (npc.Profession.Id == trade.ProfessionId) return "esse já é o seu ofício";
        var skills = world.SkillsFor(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules);
        if (book.FindPractice(npc.Id.Value, trade.Key) is not { } practice || !CanTakeUp(world, rules, skills, book, practice, trade, npc))
            return "você já não vive desse trabalho";
        TakeUp(world, ctx, rules, skills, trade, npc);
        return null;
    }

    /// <summary>O que sabe quem junta as habilidades: a do ofício e uma parte das outras, sem passar do teto.</summary>
    internal static double JoinedLevel(EmergentTradeRules rules, SkillsRules skills, Npc npc, int own, IReadOnlyList<int> parts)
    {
        double level = npc.Skills.Get(new SkillType(own));
        foreach (int part in parts)
            if (part != own) level += rules.SynergyPm / 1000.0 * npc.Skills.Get(new SkillType(part)) * (1 - level / skills.Cap);
        return Math.Clamp(level, 0, skills.Cap);
    }

    /// <summary>Ofício sem ninguém vivo que o exerça ou o saiba, por tempo bastante, sai do que se pode escolher.</summary>
    private void Remember(WorldState world, TickContext ctx, EmergentTradeRules rules, TradeBook book)
    {
        if (book.Trades.TrueForAll(t => t.Forgotten)) return;
        var skills = world.SkillsFor(skillsRules);
        double floor = rules.MinSkillPercent / 100.0 * skills.Cap;
        var alive = new HashSet<int>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            foreach (var trade in book.Trades)
                if (npc.IsAlive && (npc.Profession.Id == trade.ProfessionId || npc.Skills.Get(new SkillType(trade.SkillId)) >= floor)) alive.Add(trade.ProfessionId);
        world.TradesToWrite();
        foreach (var trade in book.Trades)
        {
            if (trade.Forgotten) continue;
            trade.IdleMonths = alive.Contains(trade.ProfessionId) ? 0 : trade.IdleMonths + 1;
            if (trade.IdleMonths < rules.ForgetAfterMonths) continue;
            trade.Forgotten = true;
            world.OfferTrade(trade, offered: false);
            Log(ctx, WorldEventKind.TradeForgotten, trade, trade.City, null);
        }
    }

    /// <summary>Cada cultura que tem quem o exerça dá ao ofício o seu nome (o fato é canônico; o texto, da tela), e conta-se quem o exerce em cada cidade.</summary>
    internal static void NameAndCount(WorldState world, TickContext ctx, TradeBook book)
    {
        if (book.Trades.Count == 0) return;
        var holders = world.TradesToWrite().Holders;
        holders.Clear();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (!npc.IsAlive || npc.Profession.Id < FirstId || book.Find(npc.Profession.Id) is not { } trade) continue;
            Denominating.Give(world, ctx, EntityOf(trade), npc.Culture.Id, npc.Id.Value);
            if (HoldersOf(book, npc.City, trade.ProfessionId) is { } known) known.Count++;
            else holders.Add(new TradeHolders { City = npc.City, ProfessionId = trade.ProfessionId, Count = 1 });
        }
        holders.Sort(static (a, b) => a.City != b.City ? a.City.Value.CompareTo(b.City.Value) : a.ProfessionId.CompareTo(b.ProfessionId));
    }

    private static TradeHolders? HoldersOf(TradeBook book, CityId city, int professionId)
    {
        foreach (var h in book.Holders)
            if (h.ProfessionId == professionId && h.City == city) return h;
        return null;
    }

    public static string EntityOf(EmergentTrade trade) => $"trade:{trade.ProfessionId}";

    /// <summary>Alguém desta cidade exercia o ofício na virada do mês: só aí um jovem dela pode escolhê-lo. Ofício que não nasceu no mundo: sempre.</summary>
    internal static bool KnownIn(WorldState world, CityId city, int professionId) =>
        world.TradeBook is not { } book || book.Find(professionId) is null || HoldersOf(book, city, professionId) is not null;

    private static int NewId(TickContext ctx, string kind, string key, Func<int, bool> taken)
    {
        int id = FirstId + (int)(ctx.OneShot($"emergent-{kind}-{key}").NextDouble() * IdRange);
        while (taken(id)) id = id + 1 < FirstId + IdRange ? id + 1 : FirstId;
        return id;
    }

    /// <summary>O ofício de origem: o da maioria de quem o praticou, entre os que trabalham no lugar com uma das habilidades juntadas (no empate, o de menor id).
    /// Se todos já mudaram de ofício, o de menor id que cabe ali.</summary>
    private static int OriginOf(WorldState world, SkillsRules skills, List<Npc> people, int type, List<int> parts)
    {
        int found = int.MaxValue, most = -1;
        foreach (var (profession, at) in world.EconomyCatalog.LocationTypeByProfession)
        {
            if (at != type || !skills.SkillByProfession.TryGetValue(profession, out var skill) || !parts.Contains(skill.Id)) continue;
            int count = 0;
            foreach (var npc in people) if (npc.Profession.Id == profession) count++;
            if (count > most || (count == most && profession < found)) (found, most) = (profession, count);
        }
        return found;
    }

    private static (int Type, List<int> Parts) ParsePlace(string key)
    {
        int bar = key.IndexOf('|');
        return (int.Parse(key["place:".Length..bar]), [.. key[(bar + 1 + "skills:".Length)..].Split('+').Select(int.Parse)]);
    }

    private static void Log(TickContext ctx, WorldEventKind kind, EmergentTrade trade, CityId city, Npc? founder) =>
        ctx.LogEvent(kind, $"{trade.ProfessionId}|{trade.SkillId}|{city.Value}|{founder?.Id.Value ?? -1}|{trade.Key.Replace('|', ';')}", sourceSystem: SystemName);
}
