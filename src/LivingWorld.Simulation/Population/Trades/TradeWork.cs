using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Simulation.Population.Trades;

/// <summary>O trabalho sem lugar próprio (obra, água, mata) visto pelos ofícios (#96): conta as horas de quem o faz e, depois que virou ofício,
/// ensina a habilidade dele e a faz render. Mundo sem o bloco <c>EmergentTrades</c>: nada, fator 1.</summary>
internal static class TradeWork
{
    /// <summary>Quanto a hora de <paramref name="npc"/> neste trabalho rende: 1 sem ofício nascido, mais com a habilidade dele.</summary>
    public static double Output(WorldState world, Npc npc, string activity)
    {
        if (world.EmergentTradeRules is not { } rules || TradeOf(world, activity) is not { } trade) return 1.0;
        double cap = world.SkillsFor(ScenarioRunner.DefaultSkillsRules).Cap;
        return 1.0 + rules.ActivityOutputPm / 1000.0 * Math.Min(1, npc.Skills.Get(new SkillType(trade.SkillId)) / cap);
    }

    /// <summary>A pessoa passou <paramref name="hours"/> horas neste trabalho e mais <paramref name="around"/> por causa dele (a ida à água): as duas contam
    /// na jornada, só as primeiras ensinam.</summary>
    public static void Note(WorldState world, Npc npc, string activity, long hours, long around = 0)
    {
        if (world.EmergentTradeRules is null || hours <= 0) return;
        world.TradesToWrite().Practice(npc.Id.Value, EmergentTrade.ActivityKey(activity)).Hours += (int)Math.Min(hours + around, 10_000);
        if (TradeOf(world, activity) is not { } trade) return;
        var skills = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
        var skill = new SkillType(trade.SkillId);
        double days = (double)hours / Math.Max(1, world.StreetRules.CrewHoursPerDay); // a prática do motor se conta por dia de trabalho
        npc.GainSkill(skill, SkillPracticeSystem.PracticeGain(world, skills, npc, skill) * days, skills.Cap);
    }

    /// <summary>A pessoa exerce o ofício <paramref name="profession"/>, ou um que nasceu dele (o ferreiro que juntou a lavoura à forja é ferreiro): a pergunta de
    /// quem quer saber do ofício dela (guilda, guarda, ensino, oficina, objeto, jornada). Sem ofício nascido, é o id e mais nada.</summary>
    public static bool Practises(WorldState world, Npc npc, int profession) =>
        Practises(world, npc.Profession.Id, profession);

    /// <summary>A mesma pergunta para quem ainda não é uma pessoa do mundo (o morador do agregado): <paramref name="held"/> é o ofício que ele tem.</summary>
    public static bool Practises(WorldState world, int held, int profession) =>
        held == profession || (world.TradeBook is { Trades.Count: > 0 } && RootOf(world, held) == profession);

    /// <summary>O ofício de que <paramref name="profession"/> nasceu, ou ele mesmo se não nasceu de nenhum.</summary>
    public static int RootOf(WorldState world, int profession) =>
        world.TradeBook is { Trades.Count: > 0 } book && book.Find(profession)?.FromProfessionId is { } from ? from : profession;

    /// <summary>O ofício pelo qual <paramref name="npc"/> procura emprego: o dele ou, no trabalho sem lugar próprio (onde não há vaga), o que
    /// tinha antes. Virar pedreiro não fecha a porta da fazenda.</summary>
    public static ProfessionType PlacedTradeOf(WorldState world, Npc npc) =>
        world.TradeBook?.Find(npc.Profession.Id) is { Activity: not null } && npc.PreviousProfession is { } before
            && world.EconomyCatalog.LocationTypeByProfession.ContainsKey(before.Id) ? before : npc.Profession;

    /// <summary>O salário que <paramref name="shop"/> paga a um ofício próprio do mundo (escrito no cenário ou nascido) que se exerce ali; nulo
    /// para os demais. A vaga é a mesma do ofício de origem do lugar: quem se muda por ela não larga o que sabe.</summary>
    public static long? PaidHere(WorldState world, ProfessionType trade, Workplace shop) =>
        world.Trades is { } own && own.Trades.Any(t => t.ProfessionId == trade.Id)
            && world.EconomyCatalog.LocationTypeByProfession.TryGetValue(trade.Id, out int type) && type == shop.LocationType.Id
            && world.EconomyRules.WageByProfession.TryGetValue(trade.Id, out long wage)
            ? (long)Math.Round(wage * (LivingWorld.Simulation.Economy.Labor.WageMarket.PmOf(world, shop) / 1000.0)) : null; // #170: o que ela paga hoje

    /// <summary>A pessoa vive da obra ou da água: fez dela as horas do mês no último mês contado ou neste.</summary>
    public static bool Sustains(WorldState world, Npc npc)
    {
        if (world.EmergentTradeRules is not { } rules || world.TradeBook is not { Practices.Count: > 0 } book) return false;
        foreach (string key in ActivityKeys)
            if (book.FindPractice(npc.Id.Value, key) is { } p && (p.Hours >= rules.MinActivityHours || (p.Months > 0 && p.Idle == 0))) return true;
        return false;
    }

    private static readonly string[] ActivityKeys = [EmergentTrade.ActivityKey(TradeActivity.SiteWork), EmergentTrade.ActivityKey(TradeActivity.Fishing), EmergentTrade.ActivityKey(TradeActivity.Hunting)];

    private static EmergentTrade? TradeOf(WorldState world, string activity)
    {
        if (world.TradeBook is not { Trades.Count: > 0 } book) return null;
        foreach (var trade in book.Trades)
            if (trade.Activity == activity) return trade.Forgotten ? null : trade;
        return null;
    }
}
