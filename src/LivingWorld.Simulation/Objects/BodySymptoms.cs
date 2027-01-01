using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#320: um sintoma como a pessoa o sente agora (o cliente desenha o balão e a ficha).</summary>
public sealed record SymptomReading(string Id, string Name, int Intensity);

/// <summary>#320 (ADR-0056): sintomas do corpo como estado com intensidade e curva no tempo, tudo em dado (<c>Symptoms</c> do catálogo). Duas fontes: a causa do corpo de agora (sede,
/// fome, sono no fundo: a intensidade sai da necessidade preguiçosa, sem estado nem nada por tick) e o episódio que alguém começa (<see cref="Start(WorldState, Npc, string, long)"/>: o desmaio hoje;
/// a doença, a comida estragada e a gravidez depois), com subida, pico e queda. Os efeitos mudam a decisão pela mesma regra para jogador e NPC: recusar o uso que sobe uma necessidade (a
/// náusea tira a vontade de comer), deitar, faltar ao turno avisando, andar devagar, render menos no trabalho. Sem o bloco no catálogo, nada disto roda (o mundo segue byte a byte).</summary>
public static class BodySymptoms
{
    public static SymptomRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Symptoms;

    /// <summary>A intensidade (0–100) do sintoma <paramref name="symptom"/> em <paramref name="ms"/>: a soma das causas, limitada a 100. Sem catálogo ou sem necessidades do catálogo, 0.</summary>
    public static double Intensity(WorldState world, Npc npc, string symptom, long ms) =>
        npc.ExtraNeeds is null || RulesOf(world) is not { } rules ? 0 : Intensity(world, rules, npc, symptom, ms);

    internal static double Intensity(WorldState world, SymptomRules rules, Npc npc, string symptom, long ms)
    {
        double sum = 0;
        var needCauses = rules.NeedCauses;
        for (int i = 0; i < needCauses.Length; i++)
        {
            var cause = needCauses[i];
            double peak = PeakOf(cause.Peaks, symptom);
            if (peak <= 0) continue;
            double v = HomeLife.Value(world, npc, cause.Need!, ms) ?? 100;
            if (v < cause.Below) sum += peak * (cause.Below - v) / cause.Below;
        }

        if (npc.Symptoms is { Episodes: { Count: > 0 } episodes })
            for (int i = 0; i < episodes.Count; i++)
            {
                double peak = PeakOf(episodes[i].Peaks, symptom);
                if (peak != 0) sum += peak * episodes[i].ShareAt(ms); // #321: o pico negativo é o alívio do remédio (a soma fica entre 0 e 100)
            }

        if (npc.Reproduction?.Pregnancy is not null) sum += PregnancyBody.Peak(world, npc, symptom, ms); // #323: o enjoo da manhã e a dor nas costas da gravidez, pela semana
        return Math.Clamp(sum, 0, 100);
    }

    private static double PeakOf(IReadOnlyList<SymptomPeak> peaks, string symptom)
    {
        for (int i = 0; i < peaks.Count; i++)
            if (peaks[i].Symptom == symptom) return peaks[i].Peak;
        return 0;
    }

    /// <summary>Os sintomas que a pessoa sente agora (intensidade arredondada acima de 0), na ordem do dado; nulo se nenhum.</summary>
    public static IReadOnlyList<SymptomReading>? Readings(WorldState world, Npc npc, long ms)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return null;
        List<SymptomReading>? list = null;
        foreach (var def in rules.Defs)
            if ((int)Math.Round(Intensity(world, rules, npc, def.Id, ms), MidpointRounding.AwayFromZero) is > 0 and var value) (list ??= []).Add(new SymptomReading(def.Id, def.Name, value));
        return list;
    }

    /// <summary>O sintoma que faz a pessoa recusar um uso que sobe a necessidade <paramref name="need"/> agora (a náusea e a comida), ou nulo.</summary>
    public static SymptomDef? Refusing(WorldState world, Npc npc, string need, long ms)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return null;
        foreach (var def in rules.Defs)
            if (def.Refuse is { } refuse && refuse.TryGetValue(need, out var above) && Intensity(world, rules, npc, def.Id, ms) is var felt && felt >= above)
            {
                if (def.Floor is { } floor && floor.TryGetValue(need, out double least) && HomeLife.Value(world, npc, need, ms) < least) continue; // #837, #971
                return !world.FineTime && felt < 2 * above && CriticalNeeds.RulesOf(world) is { } critical && (def.Yields is { } yields && yields.TryGetValue(need, out double line) || critical.Below.TryGetValue(need, out line)) && HomeLife.Value(world, npc, need, ms) < line
                    ? null : def; // #1147: de hora em hora, a necessidade abaixo da linha do dado (yields; sem ele, a crítica) vence o enjoo moderado: entre uma onda e outra desce um pouco, e a hora cheia não vê esse intervalo. O forte, o dobro da linha do dado, ainda recusa tudo
            }
        return null;
    }

    /// <summary>Por que a pessoa recusa o uso <paramref name="use"/> agora (o sintoma e o que o dado diz), ou nulo: o uso sobe uma necessidade que um sintoma recusa.</summary>
    public static string? Refusal(WorldState world, Npc npc, ObjectUseDef use, long ms)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return null;
        foreach (var effect in use.Effects)
            if (effect.PerHour > 0 && Refusing(world, npc, effect.Need, ms) is { } def)
                return rules.Texts is { } texts && texts.TryGetValue("refuse", out var text) ? text.Replace("{symptom}", def.Name) : $"{def.Name}: sem vontade agora";
        return null;
    }

    /// <summary>Algum sintoma pede deitar agora (<c>restAbove</c>)?</summary>
    public static bool WantsRest(WorldState world, Npc npc, long ms) => Over(world, npc, ms, static d => d.RestAbove);

    /// <summary>Algum sintoma faz a pessoa faltar ao turno de hoje, avisando (<c>skipShiftAbove</c>)?</summary>
    public static bool SkipsShift(WorldState world, Npc npc, long ms) => Over(world, npc, ms, static d => d.SkipShiftAbove);

    private static bool Over(WorldState world, Npc npc, long ms, Func<SymptomDef, double?> line)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return false;
        foreach (var def in rules.Defs)
            if (line(def) is { } above && Intensity(world, rules, npc, def.Id, ms) >= above) return true;
        return false;
    }

    /// <summary>O fator do passo (1 = normal): cada sintoma tira <c>walkLoss</c> × intensidade/100 (a tontura); no mínimo 0,3.</summary>
    public static double WalkFactor(WorldState world, Npc npc, long ms) =>
        npc.Reproduction?.Pregnancy is null ? Factor(world, npc, ms, static d => d.WalkLoss, 0.3)
            : Math.Max(0.3, Factor(world, npc, ms, static d => d.WalkLoss, 0.3) * PregnancyBody.Factor(world, npc, "walk", ms)); // #323: no fim da gravidez o passo fica mais lento

    /// <summary>O fator do desempenho no trabalho (1 = normal): cada sintoma tira <c>workLoss</c> × intensidade/100 (a fraqueza, a dor); no mínimo 0,1.</summary>
    public static double WorkFactor(WorldState world, Npc npc, long ms) => Factor(world, npc, ms, static d => d.WorkLoss, 0.1);

    private static double Factor(WorldState world, Npc npc, long ms, Func<SymptomDef, double> loss, double floor)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return 1;
        double factor = 1;
        foreach (var def in rules.Defs)
            if (loss(def) is > 0 and var l) factor -= l * Intensity(world, rules, npc, def.Id, ms) / 100.0;
        return Math.Max(floor, factor);
    }

    /// <summary>A escolha da hora passa pelo corpo (como passa pela doença do motor, AD-137): com o sintoma que recusa a comida, comer vira ficar à toa; com o que pede deitar, tudo que não é
    /// comer ou dormir vira deitar. Sem catálogo, a mesma ação.</summary>
    public static ActionType Constrain(WorldState world, Npc npc, ActionType candidate, long ms)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is null) return candidate;
        if (candidate == ActionType.Eat) return Refusing(world, npc, "hunger", ms) is null ? candidate : WantsRest(world, npc, ms) ? ActionType.Sleep : ActionType.Idle; // #397: quem recusa a comida e o corpo pede cama deita (ficava de pé à toa a noite inteira, com a fome urgente pedindo a refeição que a náusea recusa)
        return candidate != ActionType.Sleep && !BuysToLive(world, npc, candidate) && WantsRest(world, npc, ms) ? ActionType.Sleep : candidate;
    }

    /// <summary>#1141: a fome ou a sede urgente de quem só tem a banca (a família sem teto) vence a cama, como na doença do motor (SickBehavior, AD-137): a fraqueza da fome pedia cama, a cama
    /// trocava a compra, e a pessoa dormia até morrer ao lado do mercado. A casa com porta segue pela lista (Groceries), que já olha a fome de quem está de cama.</summary>
    private static bool BuysToLive(WorldState world, Npc npc, ActionType candidate)
    {
        if (candidate != ActionType.Buy || Groceries.Handles(world, npc)) return false;
        long now = world.CurrentDate.TotalHours;
        return 100 - Math.Min(npc.HungerAt(now), npc.ThirstAt(now)) > world.NeedsRules.UrgencyThreshold;
    }

    /// <summary>Começa (ou recomeça) o episódio da causa <paramref name="causeId"/> do dado; falso se a causa não existe ou é do corpo de agora (tem <c>need</c>).</summary>
    public static bool Start(WorldState world, Npc npc, string causeId, long ms) =>
        RulesOf(world)?.Cause(causeId) is { Need: null } cause && Start(world, npc, cause, ms);

    /// <summary>Começa o episódio de <paramref name="cause"/> (a curva é copiada: o episódio em curso não muda com o dado). O mesmo episódio que já corre recomeça. O gancho da doença, da comida e da gravidez.</summary>
    public static bool Start(WorldState world, Npc npc, SymptomCause cause, long ms)
    {
        if (cause.Need is not null || npc.ExtraNeeds is null || RulesOf(world) is null) return false;
        var state = npc.Symptoms ?? SymptomState.Empty;
        var episodes = new List<SymptomEpisode>(state.Episodes.Count + 1);
        long keep = Math.Min(ms, world.CurrentDate.TotalMilliseconds); // #321: o episódio que começa no futuro (a incubação) não tira os que ainda correm até lá
        foreach (var e in state.Episodes)
            if (e.Cause != cause.Id && e.EndMs > keep) episodes.Add(e);
        episodes.Add(new SymptomEpisode(cause.Id, ms, cause.RiseMin, cause.HoldMin, cause.FallMin, cause.Peaks));
        episodes.Sort(static (a, b) => a.StartMs != b.StartMs ? a.StartMs.CompareTo(b.StartMs) : string.CompareOrdinal(a.Cause, b.Cause));
        npc.SetSymptoms(state with { Episodes = episodes });
        HomeLife.Kidney(world, npc, world.CurrentDate.TotalMilliseconds); // #368: o dreno que já começa entra na taxa da bexiga agora
        return true;
    }

    /// <summary>#321: muda o episódio em curso da causa <paramref name="causeId"/> (o tratamento encurta a doença); falso se não há.</summary>
    public static bool Reshape(Npc npc, string causeId, Func<SymptomEpisode, SymptomEpisode> change)
    {
        if (npc.Symptoms is not { } state) return false;
        var episodes = new List<SymptomEpisode>(state.Episodes);
        int at = episodes.FindIndex(e => e.Cause == causeId);
        if (at < 0) return false;
        episodes[at] = change(episodes[at]);
        npc.SetSymptoms(state with { Episodes = episodes });
        return true;
    }

    /// <summary>De hora em hora (no <c>NeedsDecaySystem</c>, só para quem tem necessidades do catálogo): tira o episódio que acabou e o desmaio que saiu do prazo e sorteia o desmaio de quem passou
    /// da linha (<see cref="Fainting.Hourly"/>). Ninguém abaixo da linha sorteia nada.</summary>
    public static void Hourly(WorldState world, TickContext ctx, Npc npc, long ms)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return;
        if (npc.Symptoms is { } state)
        {
            long window = (rules.Faint?.RepeatHours ?? 24) * (long)WorldMillis.PerHour;
            long helpWindow = (rules.Help?.EveryH ?? 0) * (long)WorldMillis.PerHour;
            bool stale = state.HelpedMs > 0 && ms - state.HelpedMs >= helpWindow;
            bool followed = Illness.UnderCare(world, npc, state, ms);
            stale |= state.SeenMs is not null && !followed;
            foreach (var e in state.Episodes) stale |= e.EndMs <= ms;
            foreach (var f in state.Faints) stale |= ms - f >= window;
            if (stale)
                npc.SetSymptoms(state with
                {
                    Episodes = state.Episodes.Where(e => e.EndMs > ms).ToList(),
                    Faints = state.Faints.Where(f => ms - f < window).ToList(),
                    HelpedMs = ms - state.HelpedMs < helpWindow ? state.HelpedMs : 0,
                    SeenMs = followed ? state.SeenMs : null,
                });
        }

        Drain(world, rules, npc, ms); // #322: a diarreia esvazia a bexiga e tira a água do corpo
        SymptomCauses.Hourly(world, ctx, npc, rules, ms); // #320: o calor e o esforço
        Fainting.Hourly(world, ctx, npc, rules, ms);
        Vomiting.Hourly(world, ctx, npc, rules, ms); // #322: a náusea forte leva ao vaso
        Illness.Hourly(world, ctx, npc, ms); // #321: a doença do ambiente, o contágio da casa, o remédio e o médico
        CallingHelp.Hourly(world, ctx, npc, rules, ms); // #320: quem está muito mal recebe quem está perto; grave, a ligação ao posto
        PregnancyBody.Hourly(world, ctx, npc, ms); // #323: o ritmo da fome e do sono da gestante e a consulta de pré-natal
    }

    /// <summary>#322: o sintoma que drena (<c>drain</c>, a diarreia) tira da necessidade, na hora que passou, os pontos do dado vezes a intensidade de agora: a bexiga aperta (o banheiro) e a água do corpo
    /// vai embora (a sede). Sem sintoma que drene, nada. #368: a necessidade que enche pela água do corpo (a bexiga, <c>water</c>) não perde o bloco da hora de uma vez: o dreno entra na taxa dela
    /// (<see cref="DrainPerHour"/>, em <see cref="HomeLife.Kidney"/>) e ela cai aos poucos, cruzando as linhas de procura e de interromper a tempo (antes, de 23 a 5 na virada da hora).</summary>
    private static void Drain(WorldState world, SymptomRules rules, Npc npc, long ms)
    {
        if (npc.Symptoms is not { Episodes.Count: > 0 } || !npc.IsAlive) return;
        var needs = HomeLife.Catalog(world);
        bool rate = false;
        foreach (var def in rules.Defs)
        {
            if (def.Drain is not { } drain) continue;
            double level = Intensity(world, rules, npc, def.Id, ms);
            if (level <= 0) continue;
            foreach (var (need, perHour) in drain)
                if (needs?.Find(need)?.Water is null) HomeLife.Add(world, npc, need, -perHour * level / 100.0, ms);
                else rate = true;
        }

        if (!rate) return;
        HomeLife.Kidney(world, npc, ms); // #368: a taxa da hora que começa segue a intensidade de agora
        // a taxa subiu: o despertar marcado com a taxa de antes (o crítico de quem dorme, a linha de interromper) chegaria tarde; vem para o novo cruzamento
        if (world.FineTime && HomeLife.NextWakeMs(world, npc, ms) is var at && at > ms && at != long.MaxValue && (world.PendingWakeMsOf(npc.Id.Value) is not { } pending || at < pending))
            world.ReplaceNpcWakeAtMs(npc.Id.Value, at);
    }

    /// <summary>#368: o quanto os sintomas que drenam tiram por hora, agora, da necessidade <paramref name="needId"/> (o dado vezes a intensidade); 0 sem episódio.</summary>
    internal static double DrainPerHour(WorldState world, Npc npc, string needId, long ms)
    {
        if (npc.Symptoms is not { Episodes.Count: > 0 } || !npc.IsAlive || RulesOf(world) is not { } rules) return 0;
        double sum = 0;
        foreach (var def in rules.Defs)
            if (def.Drain is { } drain && drain.TryGetValue(needId, out var perHour) && Intensity(world, rules, npc, def.Id, ms) is > 0 and var level) sum += perHour * level / 100.0;
        return sum;
    }
}
