using LivingWorld.Domain.History;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Trades;

/// <summary>Ofícios que nascem da prática (#96). Uma vez por mês, com o bloco <c>EmergentTrades</c>: quem trabalha num lugar que paga e
/// domina outra habilidade soma um mês de prática dessa junção; quem viveu do trabalho sem ofício (<see cref="TradeWork"/>) soma o dele.
/// Quando gente bastante da mesma cidade a repete por tempo bastante, ela passa a ser um ofício: id e habilidade novos sorteados do RNG do
/// mundo, no catálogo, no lugar de trabalho e na tabela de salário; quem o praticava passa a exercê-lo, os outros o aprendem deles e os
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
        NameForEveryCulture(world, ctx, book);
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
            int from = BaseTradeOf(world, type);
            trade.LocationTypeId = type;
            trade.FromProfessionId = from;
            trade.Skills = parts;
            profile = skills.Vocation.Profiles.GetValueOrDefault(from);
            // o salário sobe tanto quanto quem junta as duas habilidades rende a mais que quem só tem a do ofício
            if (world.EconomyRules.WageByProfession.TryGetValue(from, out long paid) && skills.SkillByProfession.TryGetValue(from, out var own))
                trade.Wage = (long)Math.Round(paid * people.Average(p => (1 + JoinedLevel(rules, skills, p, own.Id, parts) / skills.Cap) / (1 + p.Skills.Get(own) / skills.Cap)),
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
    }

    /// <summary>Quem já pratica o que virou ofício passa a exercê-lo, se está no lugar dele (ou ainda vive dele, no trabalho sem lugar).</summary>
    private void Adopt(WorldState world, TickContext ctx, EmergentTradeRules rules, TradeBook book)
    {
        if (book.Trades.Count == 0) return;
        var skills = world.SkillsFor(skillsRules);
        foreach (var p in book.Practices)
        {
            if (p.Months < rules.MinMonths || book.FindKey(p.Key) is not { Forgotten: false } trade) continue;
            if (world.FindNpc(new NpcId(p.Npc)) is not { IsAlive: true } npc || npc.Profession.Id == trade.ProfessionId) continue;
            if (!world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))) continue;
            var skill = new SkillType(trade.SkillId);
            if (trade.LocationTypeId is { } type)
            {
                if (npc.Employer is not { } employer || world.FindWorkplace(employer)?.LocationType.Id != type) continue;
                if (!skills.SkillByProfession.TryGetValue(npc.Profession.Id, out var own)) continue;
                double level = JoinedLevel(rules, skills, npc, own.Id, trade.Skills);
                if (level > npc.Skills.Get(skill)) npc.GainSkill(skill, level - npc.Skills.Get(skill), skills.Cap);
            }
            else
            {
                // só quem ainda vive disto: quem largou há anos ou se aposentou (#760) guarda os meses, não o trabalho
                if (npc.Employer is not null || p.Idle > 0 || HouseholdCare.IsRetired(world, npc.Id)) continue;
                // quem vive de dois trabalhos sem lugar fica com o que já é o seu enquanto o pratica
                if (book.Find(npc.Profession.Id) is { Activity: { } mine } && book.FindPractice(p.Npc, EmergentTrade.ActivityKey(mine)) is { Idle: 0 }) continue;
                npc.ChangeTrade(TradeWork.PlacedTradeOf(world, npc), ctx.CurrentTick); // o ofício de antes que fica guardado é o que tem lugar
            }
            npc.ChangeTrade(new ProfessionType(trade.ProfessionId), ctx.CurrentTick);
        }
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

    /// <summary>Cada cultura que tem quem o exerça dá ao ofício o seu nome (o fato é canônico; o texto, da tela).</summary>
    private static void NameForEveryCulture(WorldState world, TickContext ctx, TradeBook book)
    {
        if (book.Trades.Count == 0) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (!npc.IsAlive || npc.Profession.Id < FirstId || book.Find(npc.Profession.Id) is not { } trade) continue;
            string entity = EntityOf(trade);
            if (world.Denominations?.Find(entity, npc.Culture.Id) is not null) continue;
            var names = world.DenominationsToWrite();
            var rng = ctx.OneShot($"denomination-{npc.Culture.Id}-{entity}");
            int token;
            do token = (int)(rng.NextDouble() * int.MaxValue); while (names.Items.Exists(d => d.Token == token));
            names.Items.Add(new Denomination(entity, npc.Culture.Id, token, ctx.CurrentTick, npc.Id.Value));
        }
    }

    public static string EntityOf(EmergentTrade trade) => $"trade:{trade.ProfessionId}";

    /// <summary>Alguém vivo desta cidade exerce o ofício: só aí um jovem dela pode escolhê-lo. Ofício que não nasceu no mundo: sempre.</summary>
    internal static bool KnownIn(WorldState world, CityId city, int professionId)
    {
        if (world.TradeBook?.Find(professionId) is null) return true;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.IsAlive && npc.City == city && npc.Profession.Id == professionId) return true;
        return false;
    }

    private static int NewId(TickContext ctx, string kind, string key, Func<int, bool> taken)
    {
        int id = FirstId + (int)(ctx.OneShot($"emergent-{kind}-{key}").NextDouble() * IdRange);
        while (taken(id)) id = id + 1 < FirstId + IdRange ? id + 1 : FirstId;
        return id;
    }

    /// <summary>O ofício de origem do lugar: o de menor id que trabalha nele.</summary>
    private static int BaseTradeOf(WorldState world, int type)
    {
        int found = int.MaxValue;
        foreach (var (profession, at) in world.EconomyCatalog.LocationTypeByProfession)
            if (at == type && profession < found) found = profession;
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
