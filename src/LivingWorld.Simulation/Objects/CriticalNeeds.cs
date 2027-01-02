using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#268: a necessidade crítica do corpo conduzido, tudo pelo dado <c>NeedCritical</c> (limiar por necessidade, de sempre ou do catálogo). Duas coisas: o aviso <c>need-critical</c> (um
/// tipo de aviso que o cenário põe em <c>stopKinds</c>, e então o tempo desce a 1×) e o livre-arbítrio, como no Sims: o corpo sem ordem do jogador, com a necessidade crítica, se cuida sozinho
/// (usa o móvel da casa que a atende) em vez de passar a noite com a bexiga a 4. O jogador liga e desliga no HUD; uma ordem dele (andar, usar, fila) sempre vence.</summary>
public static class CriticalNeeds
{
    public const string NoticeKind = "need-critical";
    public const string AutoKind = "need-auto";

    public static NeedCritical? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Critical;

    /// <summary>O livre-arbítrio age agora: o botão ligado e o corpo não está numa luta nem com uma forma ativa (#958, <see cref="PlayerStance.Holds"/>). É o que pergunta quem vai mover o corpo.</summary>
    public static bool FreeWill(WorldState world, Npc npc) => FreeWillOn(world, npc) && !PlayerStance.Holds(world, npc) && !BodyCare.InHand(world, npc);

    /// <summary>O botão do livre-arbítrio do corpo está ligado? O padrão é do dado; o livro guarda só quem inverteu o padrão. Só para mostrar o botão e para a reação ao golpe.</summary>
    public static bool FreeWillOn(WorldState world, Npc npc) =>
        RulesOf(world) is { } rules && (npc.ControllerId is null || (BodyCare.IsOwn(npc) ? BodyCare.OwnCareOn(world, npc) : rules.FreeWillDefault != (world.Careers?.FreeWillSet.Contains(npc.Id.Value) == true))); // #275: quem ninguém conduz decide e se cuida pelo mesmo caminho do corpo livre, sempre (o botão é do jogador)

    /// <summary>#280: o corpo que o jogador conduz mas deixou ao livre-arbítrio, sem ordem em curso: decide e se cuida como quem ninguém conduz (come com o cônjuge, espera por ele). O corpo com ordem do jogador ou
    /// com o livre-arbítrio desligado NÃO é este (uma ordem vence: o playtest 7 quebrava quando o plano puxava o corpo conduzido).</summary>
    public static bool FreeBody(WorldState world, Npc npc) =>
        npc.ControllerId is not null && FreeWill(world, npc) && npc.ControlledAction is null or ActionType.Idle;

    public static void SetFreeWill(WorldState world, Npc npc, bool on)
    {
        if (BodyCare.IsOwn(npc)) { npc.ChooseCare(on); return; } // #1187
        if (RulesOf(world) is not { } rules) return;
        var ledger = world.CareersLedger();
        bool flipped = rules.FreeWillDefault != on;
        ledger.FreeWillSet.Remove(npc.Id.Value);
        if (flipped)
        {
            int at = ledger.FreeWillSet.FindIndex(id => id > npc.Id.Value);
            if (at < 0) ledger.FreeWillSet.Add(npc.Id.Value); else ledger.FreeWillSet.Insert(at, npc.Id.Value);
        }

        world.CareersChanged();
    }

    internal static LazyNeed? LazyOf(Npc npc, string id) => id switch
    {
        "hunger" => npc.HungerNeed,
        "thirst" => npc.ThirstNeed,
        "sleep" => npc.SleepNeed,
        "social" => npc.SocialNeed,
        _ => npc.ExtraNeeds is { } extra && extra.TryGetValue(id, out var need) ? need : null,
    };

    /// <summary>As necessidades críticas de agora, a mais abaixo do limiar primeiro (empate: id).</summary>
    public static IReadOnlyList<(string Id, double Value, double Line)> Now(WorldState world, Npc npc, long ms)
    {
        var list = new List<(string Id, double Value, double Line)>();
        if (RulesOf(world) is not { } rules) return list;
        foreach (var (id, line) in rules.Below)
            if (HomeLife.Value(world, npc, id, ms) is { } value && value < line) list.Add((id, value, line));
        list.Sort((a, b) =>
        {
            int by = (b.Line - b.Value).CompareTo(a.Line - a.Value);
            return by != 0 ? by : string.CompareOrdinal(a.Id, b.Id);
        });
        return list;
    }

    /// <summary>#281: a pessoa quer a cama agora? O sono abaixo da linha de agora (<see cref="Rhythm.BedLine"/>: escuro, cronotipo, cônjuge dormindo, hábito, costume, compromisso), sem hora do relógio. Quem ninguém conduz não troca a cama por conversa ou passeio.</summary>
    public static bool ShouldBeInBed(WorldState world, Npc npc, long ms) => Rhythm.WantsBed(world, npc, ms);

    /// <summary>Quando olhar de novo: o instante em que a necessidade que ainda cai cruza o limiar; já cruzou, de hora em hora (a autonomia tenta de novo se não achou como); a hora de deitar (#270) também
    /// acorda. <c>long.MaxValue</c>: nada.</summary>
    public static long NextCheckMs(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { } rules || npc.ExtraNeeds is null) return long.MaxValue;
        long next = long.MaxValue;
        if (HomePlan.Of(world) is not null) next = Math.Min(next, Math.Min(HomePlan.NextWakeMs(world, npc, nowMs), HomePlan.NextGoalsMs(world, npc, nowMs))); // #277: a hora do hábito, a janela de antes do turno (projetada) e a hora das compras
        if (npc.Wardrobe is not null) next = Math.Min(next, Wardrobe.NextWakeMs(world, npc, nowMs)); // #316: a roupa do turno antes de sair e a troca que esperava o guarda-roupa
        next = Math.Min(next, Groceries.NextWakeMs(world, npc, nowMs)); // #298: a ida ao mercado devida que esperava a hora
        foreach (var (id, crit) in rules.Below)
        {
            double line = rules.Seek is { } sk && sk.TryGetValue(id, out var seekLine) ? seekLine : npc.ControllerId is not null && rules.Leisure is { } lz && lz.TryGetValue(id, out var leisureLine) ? Math.Max(crit, leisureLine) : crit; // playtest 7: acorda quando cruza a faixa de procura (antes do crítico)
            if (npc.CurrentAction == ActionType.Sleep) line = crit; // #301: dormindo, só a crítica acorda (WakeForCritical); a faixa de procura (a sede a 88) acordava quem dorme de hora em hora para nada
            if (LazyOf(npc, id) is not { DecayRatePerHour: > 0 } need) continue;
            double v = need.ValueAtMs(nowMs);
            long at = v < line ? nowMs + (npc.CurrentAction != ActionType.Sleep && (line - v) / need.DecayRatePerHour < 1.0 ? RetryMs(rules) : WorldMillis.PerHour) : nowMs + Math.Max(1L, (long)Math.Ceiling((v - line) / need.DecayRatePerHour * WorldMillis.PerHour));
            if (at < next) next = at;
        }

        if (Rhythm.NextBedCheckMs(world, npc, nowMs, (int)(RetryMs(rules) / 60_000L)) is var bedAt && bedAt < next) next = bedAt; // #281: a cama acorda quando o sono cruza a linha possível, não numa hora do relógio
        return Math.Min(next, DueMs(world, npc, nowMs));
    }

    /// <summary>#958: os instantes marcados do corpo conduzido, sempre depois de agora: o fim da luta, a reserva cheia e, em quem não se cuida (o botão desligado, a forma), a hora em que a necessidade cruza a linha
    /// crítica e, com o botão desligado, a da saúde. A luta e a reserva valem também no mundo sem o catálogo (#908). O agendador os respeita mesmo com outro despertar vencido. <c>long.MaxValue</c>: nada.</summary>
    internal static long DueMs(WorldState world, Npc npc, long nowMs)
    {
        if (npc.ControllerId is null) return long.MaxValue;
        long due = npc.Combat is { } fight && fight.FightUntilMs > nowMs ? fight.FightUntilMs : long.MaxValue;
        if (PowerCommands.FullAtMs(world, npc) is { } full && full > nowMs) due = Math.Min(due, full); // já cheia com o corpo ocupado (um uso, uma visita): a carga acaba no próximo OnWake, sem despertar a cada tique até lá
        if (BodyCare.FreeAtMs(world, npc) is { } free) due = Math.Min(due, free); // #1442: o jogador soltou o corpo: é aqui que ele olha para si
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return due;
        bool off = !FreeWillOn(world, npc);
        if (!off && !PlayerStance.HeldByPower(world, npc)) return due;
        foreach (var (id, crit) in rules.Below)
        {
            if (LazyOf(npc, id) is not { DecayRatePerHour: > 0 } need) continue;
            double v = need.ValueAtMs(nowMs);
            if (v >= crit) due = Math.Min(due, Falls(crit));
            if (off && HomeLife.HealthLine(world, id) is { } harm && v >= harm) due = Math.Min(due, Falls(harm));
            long Falls(double line) => nowMs + Math.Max(1L, (long)Math.Ceiling((v - line) / need.DecayRatePerHour * WorldMillis.PerHour));
        }

        return due;
    }

    /// <summary>#277: de quanto em quanto tempo quem já cruzou uma linha e não achou como se atender tenta de novo (o dado do plano; sem plano, uma hora). Quem acorda com fome não espera o relógio dar a hora.</summary>
    /// <summary>#277: alguma linha (a de procura, ou a crítica) foi cruzada há menos de uma hora? Só nessa primeira hora quem não se atendeu tenta de novo no passo do dado; depois, de hora em hora (uma necessidade que nada na casa atende não acorda a pessoa a cada 6 minutos).</summary>
    internal static bool RetryOpen(WorldState world, Npc npc, NeedCritical rules, long nowMs)
    {
        foreach (var (id, crit) in rules.Below)
        {
            double line = rules.Seek is { } sk && sk.TryGetValue(id, out var seekLine) ? seekLine : npc.ControllerId is not null && rules.Leisure is { } lz && lz.TryGetValue(id, out var leisureLine) ? Math.Max(crit, leisureLine) : crit;
            if (LazyOf(npc, id) is not { DecayRatePerHour: > 0 } need) continue;
            double v = need.ValueAtMs(nowMs);
            if (v < line && (line - v) / need.DecayRatePerHour < 1.0) return true;
        }

        return false;
    }

    /// <summary>O passo de uma hora com a rotina encadeada (<c>bedtime.chain</c>): a pessoa só decide na hora cheia, e o que cabe nos minutos da hora é encadeado. O jogo em tempo real não passa por aqui.</summary>
    internal static bool HourChain(WorldState world) => !world.FineTime && RulesOf(world) is { Bedtime.Chain: true };

    internal static long RetryMs(NeedCritical rules) => rules is { RetryMin: > 0 } ? rules.RetryMin * 60_000L : WorldMillis.PerHour;

    public static bool AtHomeNow(WorldState world, Npc npc) => AtHome(world, npc);

    /// <summary>#410 (<c>eatByUse</c>): quem vive com os usos de objeto come em casa só por um uso do catálogo (a refeição, o lanche), nunca por uma retirada abstrata da despensa.</summary>
    internal static bool EatsByUse(WorldState world, Npc npc) => npc.ExtraNeeds is not null && RulesOf(world) is { EatByUse: true };

    /// <summary>#410: a ação <c>Eat</c> que o motor escolheu em casa (a hora da refeição, a ceia, a fome) vira o uso de comer do catálogo, com a mesma vontade que a refeição abstrata pedia (a fome além do
    /// apetite, AD-157b); na hora de deitar, o uso curto que enche vem antes da refeição inteira (<c>bedtime.topUp</c>, a ceia não é segunda janta). Devolve o nome do uso, ou nulo se nenhum começou.</summary>
    internal static string? EatByUse(WorldState world, TickContext ctx, Npc npc, long now, long nowMs)
    {
        if (100 - npc.HungerAt(now) < LivingWorld.Simulation.Invention.PersonalCarry.AppetiteDeficit) return null;
        bool topUp = RulesOf(world)?.Bedtime?.TopUp == true && Rhythm.WantsBed(world, npc, nowMs);
        return ObjectUsage.TryCritical(world, ctx, npc, "hunger", topUp: topUp);
    }

    private static bool AtHome(WorldState world, Npc npc) =>
        HomeLife.HomeOf(world, npc) is { } home && world.FindHousehold(npc.Household!.Value) is { } household
        && (Behavior.Decision.BehaviorDecisionSystem.RoadPoseOf(world, npc) is { } road // #872: quem já vai pela rua não está mais em casa
            ? road == household.Location || PlayerGround.BuildingIdAt(world, road) == home.Id.Value
            : npc.CurrentLocation == household.Location || PlayerGround.InsideBuilding(world, npc) == home.Id.Value);

    /// <summary>#273: a necessidade de <paramref name="it"/>.Below mais abaixo do nível de interromper agora (a de maior folga; empate: id).</summary>
    private static string? InterruptNeed(WorldState world, Npc npc, NeedInterrupt it, long ms)
    {
        string? worst = null;
        double gap = 0;
        foreach (var (id, line) in it.Below)
            if (HomeLife.Value(world, npc, id, ms) is { } v && line - v is > 0 and var g && (g > gap || g == gap && worst is not null && string.CompareOrdinal(id, worst) < 0)) { worst = id; gap = g; }
        return worst;
    }

    /// <summary>#368: as necessidades de <paramref name="it"/>.Below abaixo do nível de interromper agora, a de maior folga primeiro (empate: id).</summary>
    private static List<string> InterruptNeeds(WorldState world, Npc npc, NeedInterrupt it, long ms)
    {
        var list = new List<(string Id, double Gap)>();
        foreach (var (id, line) in it.Below)
            if (HomeLife.Value(world, npc, id, ms) is { } v && line - v is > 0 and var g) list.Add((id, g));
        list.Sort((a, b) => b.Gap != a.Gap ? b.Gap.CompareTo(a.Gap) : string.CompareOrdinal(a.Id, b.Id));
        return list.ConvertAll(x => x.Id);
    }

    /// <summary>#273: quando acordar para interromper: o instante em que a necessidade de <c>interrupt.below</c> que ainda cai cruza o nível (já cruzou: de hora em hora), só se há ação longa em curso.</summary>
    public static long InterruptWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { Interrupt: { } it } rules || npc.ExtraNeeds is null) return long.MaxValue;
        bool running = npc.BodyTask is { Action: ObjectUsage.Action or SocialInteractions.Action or PlayerGo.Action }
            || npc.CurrentAction is { } act && it.Actions?.Contains(act.ToString()) == true;
        bool away = it.Away is { Count: > 0 } && Elsewhere(world, npc) is not null; // #368: fora de casa, só o que o lugar atende acorda (e quem não conseguiu, porque o vaso da casa visitada estava ocupado, tenta de novo no passo do dado)
        if (!running && !away) return long.MaxValue;
        long next = long.MaxValue;
        foreach (var (id, line) in it.Below)
        {
            if (away && !it.Away!.ContainsKey(id) || LazyOf(npc, id) is not { DecayRatePerHour: > 0 } need) continue;
            double v = need.ValueAtMs(nowMs);
            long at = v < line ? nowMs + (away ? RetryMs(rules) : WorldMillis.PerHour) : nowMs + Math.Max(1L, (long)Math.Ceiling((v - line) / need.DecayRatePerHour * WorldMillis.PerHour));
            if (at < next) next = at;
        }

        return next;
    }

    /// <summary>#273 (rodada 9): a necessidade crítica interrompe a ação longa. Cozinhar, andar, conversar e usar um objeto, ou a refeição e a viagem do motor, cedem quando uma necessidade cai abaixo de
    /// <c>interrupt.below</c> (dado) e a ação não a atende: para o parceiro que o motor conduz e para o corpo livre (livre-arbítrio, sem ordem do jogador). O corpo cuida (o uso que atende), o uso interrompido volta
    /// à fila (<c>resume</c>) e, de madrugada, volta a dormir (<c>backToSleep</c>). Verdadeiro se começou um cuidado (quem chama passa ao próximo).</summary>
    public static bool InterruptLong(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        // #363: o livro de carreiras só dá o texto do aviso; sem ele (o mundo da casa sem o bloco Careers) a bexiga a zero também interrompe a refeição e a caminhada
        if (npc.ExtraNeeds is null || RulesOf(world) is not { Interrupt: { } it } rules) return false;
        var catalog = CareerWork.CatalogOf(world);
        if (npc.ControllerId is not null && (!FreeWill(world, npc) || npc.ControlledAction is { } order && order != ActionType.Idle)) return false; // uma ordem do jogador vence
        if (it.Away is { Count: > 0 } && Elsewhere(world, npc) is { } place) return CareElsewhere(world, ctx, npc, it, place, catalog, nowMs); // #368: fora de casa, o banheiro do lugar onde está
        if (CareerWork.IsAway(world, npc)) return false;
        if (InterruptNeed(world, npc, it, nowMs) is null) return false;
        // #368: todas as que cruzaram a linha, a de maior folga primeiro: a sede que a pia não atende (a náusea, a pia ocupada) não prende a bexiga a 4 na louça; cuida da primeira que algo atende
        var needs = InterruptNeeds(world, npc, it, nowMs);
        if (rules.SleepFirst is { } first && Spent(world, npc, rules, nowMs) && needs.RemoveAll(n => !first.Contains(n)) >= 0 && needs.Count == 0) return false; // #396: exausto, só o crítico da lista interrompe a ida à cama
        bool Serves(string key, string need) => it.Serves is not null && it.Serves.TryGetValue(key, out var list) && list.Contains(need);

        string label;
        BodyTask? stopped = null;
        (ActionType Action, long StartedMs, ActionType? Purpose, CellCoord? LegTo, long LegEndMs, CellCoord? From, CellCoord? Stand)? interrupted = null;
        List<QueuedUse>? queue = npc.UseQueue?.ToList();
        bool atHome = AtHome(world, npc);
        if (npc.BodyTask is { } task && PlayerTasks.Of(world, npc) is not null)
        {
            if (task.Action == ObjectUsage.Action && it.Tasks?.Contains("use") == true && task.Use is { } useId && ObjectUsage.Resolve(world, task.Building, task.Piece, useId) is { IsSuccess: true } resolved)
            {
                var use = resolved.Value!.Use;
                needs.RemoveAll(n => Serves("use:" + useId, n) || use.Effects.Any(e => e.Need == n && e.PerHour > 0));
                if (!atHome || use.Action == (int)ActionType.Sleep || needs.Count == 0) return false;
                label = use.Name;
                stopped = ObjectUsage.Stop(world, ctx, npc);
            }
            else if (task.Action == SocialInteractions.Action && it.Tasks?.Contains("social") == true)
            {
                needs.Remove("social");
                if (!atHome || needs.Count == 0) return false;
                label = it.Labels?.GetValueOrDefault("Socialize") ?? "a conversa";
                SocialInteractions.Stop(world, ctx, npc);
            }
            else if (task.Action == PlayerGo.Action && it.Tasks?.Contains("go") == true)
            {
                if (HomeLife.HomeOf(world, npc) is not { } home || task.ThenEnter == home.Id.Value + 1) return false; // já vai para casa
                label = it.Labels?.GetValueOrDefault("Travel") ?? "a caminhada";
                PlayerGo.Stop(world, npc);
                if (!atHome)
                {
                    if (npc.ControllerId is null || !GoHome(world, ctx, npc)) return false;
                    Say(world, npc, catalog, nowMs, $"{npc.GivenName} interrompeu {label}: precisa cuidar de si.");
                    return true;
                }
            }
            else return false;
        }
        else if (npc.BodyTask is null && npc.CurrentAction is { } action && it.Actions?.Contains(action.ToString()) == true)
        {
            // #279: a viagem serve à necessidade que a levou (ir à cama serve o sono, ir comer serve a fome): o dado diz em "Travel:<motivo>". Sem isto o sono em 0 interrompia a ida à cama para "cuidar de si" e nada
            // a atendia (o vizinho passou 10 dias sem dormir a uma célula da cama)
            needs.RemoveAll(n => Serves(action.ToString(), n) || action == ActionType.Travel && npc.TravelPurpose is { } purpose && Serves("Travel:" + purpose, n));
            if (!atHome || needs.Count == 0) return false;
            label = it.Labels?.GetValueOrDefault(action.ToString()) ?? action.ToString();
            interrupted = (action, npc.ActionStartedAtMs, npc.TravelPurpose, npc.TravelLegTo, npc.TravelLegEndMs, npc.TravelFrom, npc.TravelStand);
            if (action == ActionType.Work) CareerWork.ClosePlain(world, npc, nowMs); // #279 (15c): quem larga o turno comum para se cuidar recebe o pedaço que trabalhou (o que já foi pago não se repete: se a ação voltar, o estado "pago até" cobre)
            npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        }
        else return false;

        string? care = null, need = null;
        foreach (var candidate in needs)
        {
            if ((care = ObjectUsage.TryCritical(world, ctx, npc, candidate)) is null) continue;
            // #368: a ação do motor não cede para a cama do parceiro: o uso que delega à ação do motor (dormir) não põe nada no corpo, e a decisão da hora voltava à mesma ação (comer, hora após hora,
            // largado antes de acabar: a fome e o sono iam a 0 com a despensa cheia). Ela segue; a decisão é quem a leva para a cama
            if (interrupted is not null && npc.ControllerId is null && npc.BodyTask is null && npc.UseQueue is not { Count: > 0 } && npc.CurrentAction != ActionType.Sleep) { care = null; continue; }
            need = candidate;
            break;
        }
        if (care is null)
        {
            if (stopped is { Use: { } back }) // sem como cuidar: segue o que fazia (#407: o prato servido é o mesmo, com o que sobrou; não sai outro da despensa)
            {
                var rest = ObjectUsage.Leftover(world, stopped, nowMs);
                ObjectUsage.Begin(world, ctx, npc, stopped.Building, stopped.Piece, back, rest?.LeftMs ?? 0, leftover: rest is not null);
            }
            if (interrupted is { } before) { npc.SetCurrentActionAtMs(before.Action, before.StartedMs); npc.SetTravelPurpose(before.Purpose); if (before.LegTo is { } legTo) npc.SetTravelLeg(legTo, before.LegEndMs); npc.SetTravelFrom(before.From); npc.SetTravelStand(before.Stand); } // a perna da viagem (para onde e até quando) volta junto: sem ela o viajante ficava sem pose no caminho // #279: a ação que cedeu sem que nada a atendesse volta (antes ficava à toa)
            if (queue is not null && stopped is not null) npc.SetUseQueue(queue);
            return false;
        }

        if (it.Resume && stopped is { Use: { } resume })
        {
            var next = new List<QueuedUse> { ObjectUsage.Leftover(world, stopped, nowMs) ?? new(stopped.Building, stopped.Piece, resume) }; // #407: o prato servido volta com o que sobrou
            if (queue is not null) next.AddRange(queue);
            npc.SetUseQueue(next.Take(Npc.MaxUseQueue).ToList());
        }
        else if (queue is { Count: > 0 }) npc.SetUseQueue(queue);

        Say(world, npc, catalog, nowMs, $"{npc.GivenName} interrompeu {label} para cuidar de si: {care}.");
        if (it.BackToSleep && (Rhythm.WantsBed(world, npc, nowMs) || RestedWake.StaysInBed(world, npc, nowMs))
            && need != "sleep" && npc.CurrentAction != ActionType.Sleep)
            ObjectUsage.TryCritical(world, ctx, npc, "sleep", queue: true);
        return true;
    }

    /// <summary>#368: onde a pessoa está fora de casa, para o cuidado de <c>interrupt.away</c>: o prédio da casa visitada (a visita já lá dentro), 0 para o lugar sem peça da casa (fora do mapa: o turno,
    /// a loja, o médico; ou o posto do turno comum); nulo em casa, na rua ou a caminho.</summary>
    private static long? Elsewhere(WorldState world, Npc npc)
    {
        if (world.Careers?.Visits is { Count: > 0 } && Visits.Of(world, npc.Id.Value) is { } visit)
            return visit.Stage == "inside" && PlayerGround.InsideBuilding(world, npc) == visit.Building ? visit.Building : null;
        if (CareerWork.IsAway(world, npc)) return 0;
        return npc.CurrentAction == ActionType.Work && !AtHome(world, npc) ? 0 : null;
    }

    /// <summary>#368: a necessidade de <c>interrupt.away</c> mais abaixo da linha de interromper, fora de casa: a pessoa pede licença e usa o banheiro do lugar. Na casa visitada larga a conversa e usa a peça
    /// da casa (a mesma validação do uso: ocupada ou trancada, espera e tenta de novo); fora do mapa, o efeito do mesmo uso. A mesma regra para o jogador com livre-arbítrio e para o NPC. Verdadeiro só quando
    /// começou um uso no corpo (a visita); o cuidado de fora não toma a vez da decisão.</summary>
    private static bool CareElsewhere(WorldState world, TickContext ctx, Npc npc, NeedInterrupt it, long place, CareerCatalog? catalog, long nowMs)
    {
        string? need = null;
        double gap = 0;
        foreach (var (id, line) in it.Below)
            if (it.Away!.ContainsKey(id) && HomeLife.Value(world, npc, id, nowMs) is { } v && line - v is > 0 and var g && (g > gap || g == gap && need is not null && string.CompareOrdinal(id, need) < 0)) { need = id; gap = g; }
        if (need is null) return false;
        string useId = it.Away![need], label;
        string? care;
        if (place > 0)
        {
            bool chatting = SocialInteractions.Active(npc);
            if (npc.BodyTask is not null && !chatting) return false; // já está num uso (o próprio vaso) ou noutra tarefa
            if (chatting) SocialInteractions.Stop(world, ctx, npc);
            care = ObjectUsage.TryUseAt(world, ctx, npc, place, useId);
            label = it.Labels?.GetValueOrDefault("Visit") ?? "a visita";
        }
        else
        {
            care = ObjectUsage.UseElsewhere(world, npc, useId, nowMs);
            label = it.Labels?.GetValueOrDefault("Away") ?? "o que fazia fora";
        }

        if (care is null) return false;
        Say(world, npc, catalog, nowMs, $"{npc.GivenName} pediu licença ({label}) para cuidar de si: {care}.");
        return place > 0; // o vaso da casa visitada ocupa o corpo; o banheiro de lá fora não muda a ação (o turno segue e a decisão da hora corre)
    }

    /// <summary>#1150: no passo de uma hora a pessoa faz uma coisa por hora, e os 5 minutos do vaso perdiam a vez para a conversa, a água e a refeição: a bexiga ia a zero a dez metros do banheiro. O que o dado manda
    /// atender onde a pessoa estiver (<c>interrupt.away</c>) cabe no meio da hora: quem está acordado em casa, abaixo da linha de interromper, com a peça que o atende, foi e voltou, sem gastar a vez. No passo fino ele
    /// anda até lá; quem dorme segue a regra do crítico; quem joga com o livre-arbítrio desligado decide sozinho.</summary>
    internal static void MidHour(WorldState world, Npc npc, long nowMs)
    {
        if (world.FineTime || RulesOf(world)?.Interrupt is not { MidHour: true, Away: { } away } it || npc.CurrentAction == ActionType.Sleep || CareerWork.IsAway(world, npc)) return;
        foreach (var (need, useId) in away)
        {
            if (!it.Below.TryGetValue(need, out var line) || HomeLife.Value(world, npc, need, nowMs) is not { } level || level >= line) continue;
            if (npc.ControllerId is not null && !FreeWillOn(world, npc) || !AtHome(world, npc) || !HomeLife.HomeServes(world, npc, need)) return;
            ObjectUsage.UseElsewhere(world, npc, useId, nowMs);
        }
    }

    /// <summary>#278: uma linha de procura do corpo livre: a faixa <c>seek</c> do dado ou a urgência do plano, a maior por necessidade (<c>Planned</c>: veio do plano; <c>Habit</c>: do hábito que a pede); <c>Gap</c> é o quanto falta até a linha (a ordem de atender).</summary>
    private struct SeekLine
    {
        public string Id;
        public double Line;
        public bool Planned;
        public PlanHabit? Habit;
        public double Gap;
        public bool Vital; // #443: da lista vitalFirst do dado e abaixo da linha: vem antes do cuidado que pode esperar
    }

    [ThreadStatic] private static List<SeekLine>? seekBuffer;

    /// <summary>As linhas de procura do despertar, a mais baixa primeiro (empate: id), no buffer reaproveitado da thread (sem lista, fechamento nem OrderBy a cada despertar).</summary>
    private static List<SeekLine> SeekLines(WorldState world, Npc npc, long nowMs, NeedCritical rules, IReadOnlyList<HomePlan.Pressure> pressures)
    {
        var lines = seekBuffer ??= [];
        lines.Clear();
        var seek = rules.SeekOrdered;
        for (int i = 0; i < seek.Length; i++) lines.Add(new SeekLine { Id = seek[i].Key, Line = seek[i].Value });
        for (int i = 0; i < pressures.Count; i++)
        {
            var p = pressures[i];
            int at = -1;
            for (int k = 0; k < lines.Count; k++)
                if (lines[k].Id == p.Need) { at = k; break; }
            if (at < 0) lines.Add(new SeekLine { Id = p.Need, Line = p.Line, Planned = true, Habit = p.Habit });
            else if (p.Line > lines[at].Line) lines[at] = new SeekLine { Id = p.Need, Line = p.Line, Planned = true, Habit = p.Habit };
        }

        bool night = RestedWake.NightWake(world, npc, nowMs); // #361: de madrugada, antes da hora dela, a fome e a sede só pesam abaixo da linha da madrugada (o dado)
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (night && RestedWake.NightLine(world, l.Id) is { } nl && nl.Line < l.Line) l.Line = nl.Line;
            l.Gap = l.Line - (HomeLife.Value(world, npc, l.Id, nowMs) ?? 100);
            l.Vital = l.Gap > 0 && rules.VitalFirst is { } vital && vital.Contains(l.Id);
            lines[i] = l;
        }

        lines.Sort(static (a, b) => a.Vital != b.Vital ? b.Vital.CompareTo(a.Vital) : b.Gap != a.Gap ? b.Gap.CompareTo(a.Gap) : string.CompareOrdinal(a.Id, b.Id)); // #443: a fome e a sede abaixo da procura primeiro
        return lines;
    }

    /// <summary>Playtest 12 (P2): o mesmo aviso de cuidado ("Usar o vaso") não se repete em sequência: se o último aviso desta pessoa e tipo tem o mesmo texto e é de menos de 20 min, não grava de novo (o corpo age do mesmo jeito).</summary>
    /// <summary>#278: a frase do diário do cuidado vem do dado (<c>NeedCritical.said</c>: <c>{who}</c>, <c>{use}</c>); sem a frase, o cenário não quer o aviso (nulo).</summary>
    private static string? Said(NeedCritical rules, string key, Npc npc, string use) =>
        rules.Said is { } said && said.TryGetValue(key, out var text) ? text.Replace("{who}", npc.GivenName).Replace("{use}", use) : null;

    private static void AutoNote(WorldState world, CareerLedger? ledger, Npc npc, CareerCatalog? catalog, long nowMs, string? text)
    {
        if (text is null || ledger is null || catalog is null) return;
        for (int i = ledger.Notices.Count - 1; i >= 0; i--) // #281: o mesmo texto dos últimos 20 min não se repete, mesmo que outro texto tenha vindo no meio (dois avisos que se alternam a cada minuto enchiam o livro e jogavam fora o aviso do pagamento)
        {
            var last = ledger.Notices[i];
            if (nowMs - last.Ms >= 20 * 60_000L) break;
            if (last.Npc == npc.Id.Value && last.Kind == AutoKind && last.Text == text) return;
        }

        ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, text, 0, null, catalog.Rules.NoticeKeep);
    }

    private static void Say(WorldState world, Npc npc, CareerCatalog? catalog, long nowMs, string text)
    {
        if (npc.ControllerId is null || catalog is null) return; // só o corpo do jogador conta no livro de avisos (o parceiro cuida de si sem encher o livro de 40 avisos)
        world.CareersLedger().Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, AutoKind, text, 0, null, catalog.Rules.NoticeKeep);
        world.CareersChanged();
    }

    /// <summary>#958: a necessidade está em <paramref name="value"/>. De volta à linha crítica ou acima dela, o que já se avisou dela se apaga: cruzar a linha outra vez avisa de novo.</summary>
    internal static void Rose(WorldState world, Npc npc, string id, double value)
    {
        if (npc.WarnedNeeds is not null && RulesOf(world) is { } rules && rules.Below.TryGetValue(id, out double line) && value >= line) npc.ForgetNeedWarning(id);
    }

    /// <summary>#958: avisar esta necessidade crítica agora? Com o corpo se cuidando, uma vez por <c>RepeatHours</c>, pelo livro. Quando ele não se cuida (<paramref name="alone"/>: o botão desligado, ou
    /// parado numa forma), uma vez por cruzamento da linha: o aviso desce o tempo, e quem acelera de novo não é parado outra vez pela mesma necessidade. O que já se avisou fica no corpo
    /// (<see cref="Npc.WarnedNeeds"/>): o livro guarda poucos avisos, os da vila toda. Com o botão desligado, outra vez quando ela passa a tirar saúde: ninguém vai cuidar dela pelo jogador.</summary>
    private static bool Warns(NeedCritical rules, CareerLedger ledger, Npc npc, string id, string head, long nowMs, bool harms, bool alone)
    {
        var warned = npc.WarnedNeeds?.FirstOrDefault(w => w.Need == id);
        if (harms && warned is not { Harms: true }) return true;
        if (alone && warned is not null) return false;
        foreach (var n in ledger.Notices)
            if (n.Npc == npc.Id.Value && n.Kind == NoticeKind && nowMs - n.Ms < rules.RepeatHours * (long)WorldMillis.PerHour && n.Text.StartsWith(head, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>#958: parado numa luta ou numa forma, o corpo atende só o que o está matando (<see cref="PlayerStance.Deadly"/>): o uso da casa, ou a volta para ela se ela atende. #908: a fome que mata sem
    /// o que comer em casa leva à compra, antes da cama, como em quem está livre (a luta, que dura segundos, não). Nada de turno, da compra da semana nem de lazer.</summary>
    /// <param name="woke">Dormia e levanta se achar como se atender (<see cref="RisesForDeadly"/>).</param>
    private static bool CareForDeadly(WorldState world, TickContext ctx, Npc npc, NeedCritical rules, CareerLedger? ledger, CareerCatalog? catalog, long nowMs, bool woke = false)
    {
        if (npc.CurrentAction == ActionType.Sleep && !woke) return false;
        var deadly = PlayerStance.Deadly(world, npc);
        bool shops = deadly.Contains("hunger") && !PlayerStance.Fighting(world, npc);
        foreach (string id in deadly.Where(id => id != "sleep"))
            if (Use(id)) return true;
        if (shops && npc.UseQueue is { Count: > 0 }) return ObjectUsage.DrainQueue(world, ctx, npc); // a fila que sobrou prende a ida, como no corpo livre
        if (shops && Groceries.Shop(world, ctx, npc, nowMs, woke, starving: true) && CareerWork.IsAway(world, npc))
        {
            PowerCommands.StopCharge(world, ctx, npc);
            world.CareersChanged();
            return true;
        }

        if (deadly.Contains("sleep") && Use("sleep")) return true;
        if (!deadly.Any(id => !HomeLife.HomeCannotServe(world, npc, id)) || !GoHome(world, ctx, npc)) return false;
        PowerCommands.StopCharge(world, ctx, npc);
        AutoNote(world, ledger, npc, catalog, nowMs, $"{npc.GivenName} voltou para casa: precisa cuidar de si.");
        world.CareersChanged();
        return true;

        bool Use(string id)
        {
            if (ObjectUsage.TryCritical(world, ctx, npc, id) is not { } use) return false;
            PowerCommands.StopCharge(world, ctx, npc); // usar encerra a carga, como na ordem do jogador
            AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "care", npc, use));
            world.CareersChanged();
            return true;
        }
    }

    /// <summary>#908: parado numa forma e dormindo, já fora do sono crítico, com o vital da lista do dado (a sede, a fome, a bexiga) no que mata: levanta, como o corpo livre (<c>WakeForCritical</c>), mas só se achar
    /// agora como se atender; com o mercado fechado e a despensa vazia segue dormindo. Sem isto a noite de quem deitou exausto passava inteira com a fome a zero.</summary>
    private static bool RisesForDeadly(WorldState world, TickContext ctx, Npc npc, NeedCritical rules, CareerLedger? ledger, CareerCatalog? catalog, long nowMs)
    {
        if (!rules.WakeForCritical || npc.CurrentAction != ActionType.Sleep || PlayerStance.Fighting(world, npc)
            || (HomeLife.Value(world, npc, "sleep", nowMs) ?? 0) <= rules.Below.GetValueOrDefault("sleep", 0)
            || !PlayerStance.Deadly(world, npc).Any(id => id != "sleep" && rules.SleepFirst?.Contains(id) != false)) return false;
        var order = npc.ControlledAction;
        npc.SetControlledAction(ActionType.Idle);
        if (CareForDeadly(world, ctx, npc, rules, ledger, catalog, nowMs, woke: true)) return true;
        npc.SetControlledAction(order);
        return false;
    }

    private static string TextOf(WorldState world, NeedCritical rules, string id)
    {
        if (rules.Texts is not null && rules.Texts.TryGetValue(id, out var text)) return text;
        return HomeLife.Catalog(world)?.Find(id) is { } def ? def.Alert ?? def.Name : id;
    }

    /// <summary>#270: os tipos de aviso que pedem tempo normal para este corpo: o dado do cenário, menos <c>need-critical</c> quando o livre-arbítrio está ligado (ele mesmo cuida) e o dado manda calar.</summary>
    public static IReadOnlyList<string>? StopKindsFor(WorldState world, Npc npc, IReadOnlyList<string>? kinds) =>
        kinds is not null && RulesOf(world) is { QuietWithFreeWill: true } && FreeWill(world, npc) ? kinds.Where(k => k != NoticeKind).ToList() : kinds;

    /// <summary>Na hora de decidir do corpo conduzido: avisa a necessidade crítica (<see cref="Warns"/>) e, com o livre-arbítrio e sem ordem do jogador, o corpo vai atendê-la. Verdadeiro se começou um uso.</summary>
    public static bool OnWake(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { } rules) return false;
        PowerCommands.StopFullCharge(world, ctx, npc); // #958
        if (npc.WarnedNeeds is not null)
            foreach (var (id, _) in rules.Below) Rose(world, npc, id, HomeLife.Value(world, npc, id, nowMs) ?? 0); // #958: o que subiu por outro caminho (o sono, a refeição do motor)
        if (CareerWork.IsAway(world, npc)) return false; // fora do mapa (no trabalho): nada a atender em casa
        if (npc.Wardrobe is not null) Wardrobe.AtHome(world, npc, nowMs); // #361: em casa, o agasalho segue o frio de dentro
        var critical = Now(world, npc, nowMs);
        var catalog = CareerWork.CatalogOf(world); // #372: as carreiras só dão o livro dos avisos e o quanto ele guarda; o mundo de catálogo sem elas se cuida do mesmo jeito, sem avisar
        var ledger = catalog is null ? null : world.CareersLedger();
        bool? wantsBed = null; // uma conta da cama por despertar: as perguntas abaixo (ceia, volta a dormir, ida à cama) são do mesmo instante e do mesmo estado
        bool WantsBedNow() => wantsBed ??= Rhythm.WantsBed(world, npc, nowMs);
        bool off = npc.ControllerId is not null && !FreeWillOn(world, npc), alone = off || PlayerStance.HeldByPower(world, npc); // #958
        bool tell = npc.ControllerId is not null; // #275: o livro de avisos e a cama por uso são do corpo do jogador; o parceiro cuida de si pelo mesmo caminho (crítico, o que procura, a conta), sem enchê-lo, e deita pela rotina do motor
        for (int ci = 0; ci < critical.Count && tell && ledger is not null; ci++)
        {
            var (id, value, _) = critical[ci];
            string head = TextOf(world, rules, id);
            bool harms = off && value < HomeLife.HealthLine(world, id);
            if (!Warns(rules, ledger, npc, id, head, nowMs, harms, alone)) continue;
            ledger.Notify(nowMs, npc.Id.Value, npc.Household?.Value ?? 0, NoticeKind, $"{head} ({(int)Math.Round(value)}%){(harms ? ": já faz mal à saúde" : "")}", (long)Math.Round(value), null, catalog!.Rules.NoticeKeep);
            if (alone) npc.WarnNeed(id, harms);
            world.CareersChanged();
        }

        // #404: quem dorme e ainda não descansou (o trecho de sono da ação acabou no meio do sono dela) segue pela regra do exausto: só o vital da lista a levanta. Sem isto, no mundo de passo de uma hora, quem
        // deitou exausto às 17 h acordava às 21 h com o sono a 40 e, já fora do crítico, começava o banho pela higiene baixa: o sono em pedaços de 1 a 4 h, um cuidado de uma hora a cada despertar
        bool sleepsOn = rules.SleepFirst is not null && npc.CurrentAction == ActionType.Sleep && npc.ControlledAction is null or ActionType.Sleep && npc.SleepRecoverPerHour > 0 && !ObjectUse.Rested(world, npc, nowMs);
        bool woke = false;
        // playtest 7: quem dorme por ordem de Sono (a cama, o livre-arbítrio) acorda para uma necessidade crítica que não é o sono, se ainda não está exausto: a bexiga a 0 por 9 h dormindo não é sono, é descuido
        if (rules.WakeForCritical && FreeWill(world, npc) && npc.CurrentAction == ActionType.Sleep && npc.ControlledAction is null or ActionType.Sleep
            && critical.Any(c => c.Id != "sleep" && (rules.Seek is null || rules.Seek.ContainsKey(c.Id)) && (rules.SleepFirst is null || rules.SleepFirst.Contains(c.Id))) && (HomeLife.Value(world, npc, "sleep", nowMs) ?? 0) > rules.Below.GetValueOrDefault("sleep", 0)) // #275: só acorda pelo que o corpo procura (o dado de seek: bexiga, fome, sede, higiene); diversão e companhia a noite espera (acordava às 01:30 para o telefone)
        { if (npc.ControllerId is null) { ObjectUsage.Stop(world, ctx, npc); npc.SetCurrentActionAtMs(ActionType.Idle, nowMs); } else npc.SetControlledAction(ActionType.Idle); woke = true; }
        if (!off && npc.ControlledAction is null or ActionType.Idle or ActionType.Sleep && PlayerTasks.Of(world, npc) is null && PlayerStance.Holds(world, npc) && !BodyCare.InHand(world, npc)
            && RisesForDeadly(world, ctx, npc, rules, ledger, catalog, nowMs)) return true;
        if (off || BodyCare.InHand(world, npc) || npc.ControlledAction is { } order && order != ActionType.Idle || PlayerTasks.Of(world, npc) is not null) return false;
        if (PlayerStance.Holds(world, npc)) return CareForDeadly(world, ctx, npc, rules, ledger, catalog, nowMs); // #958
        // #274: a conta da casa vencida, se há com que pagar (dado `payBills`): sem isso a água e a luz cortadas fechavam o vaso e o banho do corpo livre
        if (rules.PayBills && world.Careers is { Bills.Count: > 0 } books && npc.Household is { } billHome)
            foreach (var bill in books.Bills.FindAll(b => b.Household == billHome.Value && b.Open > 0 && nowMs >= b.DueMs))
                if (!Groceries.FoodBeforeBill(world, npc, bill, nowMs) && CareerWork.PayBill(world, ctx, npc, bill.Bill, nowMs).IsSuccess)
                    Say(world, npc, catalog, nowMs, $"{npc.GivenName} pagou a conta de {CareerWork.CatalogOf(world)?.FindBill(bill.Bill)?.Name ?? bill.Bill}.");
        // #274: a fila que sobrou sem nada em curso trancava o livre-arbítrio para sempre (o corpo parado fora de casa chegava a tudo 0 e saúde 0 em dias): começa o que dá, descarta o que não dá
        if (npc.UseQueue is { Count: > 0 }) return ObjectUsage.DrainQueue(world, ctx, npc);
        // #270: várias necessidades críticas em fila num só despertar (até QueueMax), o sono por último: quem cuida do banho e do vaso antes de deitar
        int started = 0;
        bool inBed = rules.Seek is not null && ShouldBeInBed(world, npc, nowMs); // #275: na hora de deitar, cansado, a diversão e a companhia esperam (a noite virava uma fila de telefone, TV e banho até as 06:00)
        bool spent = sleepsOn && !woke || Spent(world, npc, rules, nowMs); // #396: exausto (o sono abaixo do crítico) ou de madrugada passada a rotina da noite; #404: ou no meio do sono
        foreach (var (id, _, _) in critical.Where(c => c.Id != "sleep").Concat(critical.Where(c => c.Id == "sleep" && tell)))
        {
            if (spent && id != "sleep" && !rules.SleepFirst!.Contains(id)) continue; // #396: exausto, só o vital da lista (a bexiga, a fome, a sede) vem antes da cama; a higiene espera
            if (inBed && id != "sleep" && !rules.Seek!.ContainsKey(id)) continue;
            if (started >= rules.QueueMax) break;
            if (ObjectUsage.TryCritical(world, ctx, npc, id, queue: started > 0) is not { } use) continue;
            if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "care", npc, use));
            world.CareersChanged();
            started++;
        }

        // #396 (sleepFirst): com o sono abaixo do limiar crítico do dado (below.sleep), só o crítico da lista reabre a vigília: a refeição, o vaso da procura, a roupa, a compra, o passatempo esperam a manhã.
        // Sem isto, no mundo de passo de uma hora, cada despertar achava um cuidado (comer, vaso, banho, trocar de roupa) e a cama nunca vencia: o comerciante que lavou roupa à meia-noite ficou mais de um dia acordado
        // e os avisos da casa empurravam os da conta para fora do livro. O corpo do jogador deita pelo sono crítico da fila acima; o parceiro, pela ação do motor (o candidato já é o sono)
        if (spent)
        {
            if (started == 0 && npc.CurrentAction != ActionType.Sleep && npc.Wardrobe is not null && ShouldBeInBed(world, npc, nowMs) && Wardrobe.TryDress(world, ctx, npc, nowMs, forBed: true) is { } spentDress)
            {
                if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "care", npc, spentDress)); // o pijama ainda vem antes da cama
                world.CareersChanged();
                return true;
            }

            if (started == 0 && tell && npc.CurrentAction != ActionType.Sleep && AtHomeNow(world, npc) && ObjectUsage.TryCritical(world, ctx, npc, "sleep") is { } lateBed)
            {
                AutoNote(world, ledger, npc, catalog, nowMs, $"{npc.GivenName} foi dormir: {lateBed}."); // o corpo do jogador passada a rotina: a cama, sem outro cuidado antes
                world.CareersChanged();
                return true;
            }

            if (started == 0 && npc.ControllerId is not null && GoHome(world, ctx, npc))
            {
                if (tell) AutoNote(world, ledger, npc, catalog, nowMs, $"{npc.GivenName} voltou para casa: precisa cuidar de si.");
                world.CareersChanged();
                return true;
            }

            // #404: a fome crítica sem o que comer em casa: a compra é o cuidado dela, mesmo exausta (a ida ao mercado, ou a entrega se não há como ir); com o mercado fechado, dorme e vai de manhã
            if (started == 0 && npc.CurrentAction != ActionType.Sleep && critical.Any(c => c.Id == "hunger") && FreeWill(world, npc) && Groceries.Shop(world, ctx, npc, nowMs)) return true;
            return started > 0;
        }

        // #320: o sintoma que pede deitar (a febre, a fraqueza forte): depois do que é crítico, a pessoa vai deitar em vez de procurar comida, passatempo ou visita. O parceiro deita pela ação
        // do motor (a escolha da hora já virou Sleep em BodySymptoms.Constrain): aqui só não procura mais nada; o corpo do jogador deita pelo uso da cama, como no sono crítico
        // #298: a lista da casa leva ao mercado (a compra da semana ou a ida rápida) antes da roupa e do passatempo; quem está de cama pela doença pede a entrega
        if (started == 0 && npc.CurrentAction != ActionType.Sleep && FreeWill(world, npc) && Groceries.Shop(world, ctx, npc, nowMs) && CareerWork.IsAway(world, npc)) return true;
        if (started == 0 && npc.CurrentAction != ActionType.Sleep && BodySymptoms.WantsRest(world, npc, nowMs))
        {
            // #397: de cama pela doença, o que a madrugada atende (o dado `wake.night`: o copo d'água, o lanche, pelo uso curto) ainda se atende antes de deitar; só o crítico a levantava, e a
            // diarreia levava a sede a 10 com a água ao lado
            if (RestedWake.Rules(world)?.Night is { } sickBed)
                foreach (var (id, line) in sickBed.Lines.OrderBy(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) - kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= line || ObjectUsage.TryCritical(world, ctx, npc, id, shortMin: sickBed.MaxMin) is not { } sickUse) continue;
                    if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "care", npc, sickUse));
                    world.CareersChanged();
                    return true;
                }

            if (npc.Wardrobe is not null && Wardrobe.TryDress(world, ctx, npc, nowMs) is { } restDress) // #384: quem deita pela febre veste o pijama antes
            {
                if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "care", npc, restDress));
                world.CareersChanged();
                return true;
            }

            if (!tell) return false;
            if (ObjectUsage.TryCritical(world, ctx, npc, "sleep") is not { } restUse) return false;
            AutoNote(world, ledger, npc, catalog, nowMs, BodySymptoms.RulesOf(world)?.Texts?.GetValueOrDefault("rest")?.Replace("{who}", npc.GivenName).Replace("{use}", restUse));
            world.CareersChanged();
            return true;
        }

        // #277/#278: o plano do dia. As compras com motivo não ocupam o corpo; o hábito e a antecipação do turno entram na procura abaixo como linhas de urgência (HomePlan.Pressures), não como chamadas à parte
        var pressures = HomePlan.Pressures(world, npc, nowMs); // uma vez por despertar: a procura abaixo usa esta lista
        if (HomePlan.Of(world) is not null && FreeWill(world, npc)) HomePlan.Goals(world, ctx, npc, nowMs);
        if (HomeHaulTrip.IsAway(npc)) return true; // #422: saiu para buscar o móvel na loja
        if (npc.Wardrobe is not null) Wardrobe.Deliver(world, npc, nowMs); // #316: a encomenda que chegou
        if (npc.Wardrobe is not null && FreeWill(world, npc) && Wardrobe.Shop(world, ctx, npc, nowMs) && CareerWork.IsAway(world, npc)) return true; // #316: a roupa que gastou leva a comprar (a encomenda não ocupa o corpo; a ida à loja o leva)

        // #277: a ceia de quem ninguém conduz: na hora de deitar, o que o dado manda atender antes da cama (`bedtime.before`) e é de sempre (fome, sede) se atende aqui; o vaso e o banho já passam pelo TryCare do motor, e o corpo conduzido tem o seu bloco abaixo
        if (started == 0 && !tell && npc.CurrentAction != ActionType.Sleep && rules.Bedtime is { Before: { } supperLines } && WantsBedNow())
            foreach (var (id, level) in supperLines.Where(kv => NeedIds.IsBuiltin(kv.Key)).OrderBy(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) - kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) < level && ObjectUsage.TryCritical(world, ctx, npc, id, topUp: rules.Bedtime.TopUp) is not null) { started++; break; }

        // #273: acordado de madrugada pela necessidade, depois do cuidado volta a dormir (na fila, o sono por último)
        if (tell && started > 0 && woke && rules.Interrupt is { BackToSleep: true } && (WantsBedNow() || RestedWake.StaysInBed(world, npc, nowMs))
            && critical.All(c => c.Id != "sleep") && ObjectUsage.TryCritical(world, ctx, npc, "sleep", queue: true) is not null) { }

        // playtest 7: sem crítica, o corpo livre já procura o que está abaixo da faixa "seek" (dado), antes do crítico: come, vai ao vaso, toma banho a tempo, não só no limite.
        // #278: a urgência do plano (a hora do hábito, a projeção do turno) sobe a linha da necessidade; é a mesma procura, na fila quando é do plano (comer e ir ao banheiro antes de sair)
        if (started == 0 && npc.CurrentAction != ActionType.Sleep && (rules.Seek is not null || pressures.Count > 0))
        {
            var lines = SeekLines(world, npc, nowMs, rules, pressures);
            for (int li = 0; li < lines.Count; li++)
            {
                string id = lines[li].Id;
                double line = lines[li].Line;
                bool planned = lines[li].Planned;
                var habit = lines[li].Habit;
                if (started >= rules.QueueMax) break;
                if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= line || ObjectUsage.TryCritical(world, ctx, npc, id, queue: started > 0) is not { } seekUse) continue;
                if (tell) AutoNote(world, ledger, npc, catalog, nowMs, (habit is not null ? HomePlan.SaidHabit(world, npc, habit, seekUse) : planned ? HomePlan.SaidAnticipated(world, npc, seekUse) : null) ?? Said(rules, "care", npc, seekUse));
                else if (planned && habit is null) HomePlan.Note(world, npc, nowMs, HomePlan.SaidAnticipated(world, npc, seekUse));
                world.CareersChanged();
                started++;
                if (!planned) break;
            }
        }

        // #316: trocar de roupa por um motivo (acordou, vai ao turno, voltou dele, vai deitar, saiu do banho, frio): depois do que o corpo pede, antes do lazer e da cama
        if (started == 0 && npc.CurrentAction != ActionType.Sleep && npc.Wardrobe is not null && Wardrobe.TryDress(world, ctx, npc, nowMs) is { } dressUse)
        {
            if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "care", npc, dressUse));
            world.CareersChanged();
            started++;
        }

        // playtest 11: à toa, fora da hora de deitar, o corpo conduzido procura diversão e companhia abaixo da faixa `leisure` (dado): sem isto só o fundo do poço (10%) o movia e o salto do admin o deixava a 2% de companhia
        if (started == 0 && tell && !inBed && rules.Leisure is { } leisure && npc.CurrentAction != ActionType.Sleep)
            foreach (var (id, line) in leisure.OrderByDescending(kv => kv.Value - (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100)).ThenBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= line || ObjectUsage.TryCritical(world, ctx, npc, id) is not { } leisureUse) continue;
                AutoNote(world, ledger, npc, catalog, nowMs, $"{npc.GivenName} procurou o que fazer: {leisureUse}.");
                world.CareersChanged();
                started++;
                break;
            }

        // #279 (P1.3): a tarde livre. Sem nada que o corpo peça, em casa e à toa, a pessoa faz o que o dado do plano lista (TV, sofá, jornal de vagas, a louça), sorteado pelo RNG do mundo
        // #349: no turno (veio em casa consertar algo, comer, trocar de roupa) não há tarde livre: a rotina a leva de volta ao posto
        if (started == 0 && !inBed && npc.CurrentAction == ActionType.Idle && !HomeRepair.OnShift(world, npc, nowMs) && HomePlan.Pastime(world, ctx, npc, nowMs) is { } pastime)
        {
            string said = HomePlan.SaidPastime(world, npc, pastime) ?? $"{npc.GivenName} foi fazer algo: {pastime}.";
            if (tell) { AutoNote(world, ledger, npc, catalog, nowMs, said); world.CareersChanged(); } // só o corpo conduzido conta no livro: o passatempo de cada vizinho, todo dia, empurraria os avisos que importam (conta, turno) para fora do livro
            started++;
        }

        // #270: a hora de deitar (dado): o corpo livre vai à cama pela rotina da noite, sem esperar o sono ficar crítico
        // #271: antes de deitar passa pelo que o dado manda (bedtime.before: vaso, banho) se está abaixo do nível, na fila, e o sono por último
        if (tell && started == 0 && rules.Bedtime is { } bed && WantsBedNow() && npc.CurrentAction != ActionType.Sleep && !(npc.Wardrobe is not null && Wardrobe.WaitsToDress(world, npc, nowMs)) && !ObjectUsage.WaitsTurnBeforeBed(world, npc, bed.Before)) // #384: o guarda-roupa ocupado: espera a vez do pijama; #397: o banheiro ocupado, a vez do banho antes da cama
        {
            int before = 0;
            if (bed.Before is { } beforeBed)
                foreach (var (id, level) in beforeBed.OrderBy(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) - kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if ((HomeLife.Value(world, npc, id, nowMs) ?? 100) >= level || before >= rules.QueueMax - 1 || ObjectUsage.TryCritical(world, ctx, npc, id, queue: before > 0, topUp: bed.TopUp) is not { } beforeUse) continue;
                    if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "careBeforeBed", npc, beforeUse));
                    before++;
                }

            bool showerTurn = before == 0 && npc.Wardrobe is not null && Wardrobe.WaitsShowerRoom(world, npc, nowMs); // #410: o banheiro trancado por outra pessoa: espera a vez do banho (nem o pijama, nem a cama)
            if (!showerTurn && before == 0 && npc.Wardrobe is not null && Wardrobe.HeldForShower(world, npc, nowMs) && Wardrobe.TryDress(world, ctx, npc, nowMs, forBed: true) is { } bedDress)
            {
                if (tell) AutoNote(world, ledger, npc, catalog, nowMs, Said(rules, "careBeforeBed", npc, bedDress)); // #397: sem o banho antes, o pijama vem antes da cama
                before++;
            }
            else if (!showerTurn && before == 0 && SocialInteractions.TryBedtime(world, ctx, npc)) before++; // #369: o carinho na cama antes de dormir (ou a espera pelo outro), a mesma regra do parceiro
            else if (!showerTurn && ObjectUsage.TryCritical(world, ctx, npc, "sleep", queue: before > 0) is { } bedUse)
            {
                if (tell) AutoNote(world, ledger, npc, catalog, nowMs, $"{npc.GivenName} foi dormir: {bedUse}.");
                before++;
            }

            if (before > 0) world.CareersChanged();
            started += before;
        }

        // #272: o corpo livre fora de casa (a vaga, a loja) com a necessidade crítica não tinha como atendê-la (o vaso é da casa): ficava horas na rua com a bexiga a 15. Volta para casa pelo "ir até"; ao chegar, a próxima olhada cuida.
        // #495: só a necessidade que a casa atende agora chama para casa (a mesma regra do parceiro, CareCallsHome): com a água cortada a bexiga não leva o corpo de volta a um vaso parado
        if (started == 0 && npc.ControllerId is not null && (critical.Any(c => !HomeLife.HomeCannotServe(world, npc, c.Id)) || BelowSeek(world, npc, rules, nowMs, served: true) || npc.Wardrobe is not null && Wardrobe.ColdCallsHome(world, npc, nowMs)) && GoHome(world, ctx, npc)) // #388: o frio sem agasalho também
        {
            if (tell) AutoNote(world, ledger, npc, catalog, nowMs, $"{npc.GivenName} voltou para casa: precisa cuidar de si.");
            world.CareersChanged();
            return true;
        }

        return started > 0;
    }

    /// <summary>#396 (<c>sleepFirst</c>, <c>bedtime.routineMin</c>): a pessoa quer a cama e já passou mais de <c>routineMin</c> minutos da hora dela de deitar (o hábito aprendido, ou a do dado), no escuro,
    /// até seis horas depois dela e sem ter deitado desde então: a rotina de antes de deitar acabou, só o crítico da lista vem antes da cama. Sem isto, no mundo de passo de uma hora, cada cuidado da rotina custava uma hora e a fome, a
    /// bexiga e a sede voltavam abaixo da linha antes de a rotina acabar: a noite inteira acordado.</summary>
    /// <summary>#396: exausto (o sono abaixo do crítico, <c>below.sleep</c>) ou passada a rotina da noite (<see cref="LateForBed"/>): só o crítico de <c>sleepFirst</c> reabre a vigília ou interrompe a ida à cama.</summary>
    internal static bool Spent(WorldState world, Npc npc, NeedCritical rules, long nowMs) =>
        rules.SleepFirst is not null && (rules.Below.TryGetValue("sleep", out var line) && HomeLife.Value(world, npc, "sleep", nowMs) is { } v && v < line || LateForBed(world, npc, nowMs));

    /// <summary>#404: quem já deitou esta noite e levantou no meio dela (o vaso de madrugada, <see cref="RestedWake.NightWake"/>) volta para a cama sem refazer a rotina de antes de deitar (o banho, a roupa): só o que
    /// a madrugada atende (<c>wake.night</c>) e o crítico. No mundo de passo de uma hora, a rotina refeita custava três ou quatro horas da noite.</summary>
    internal static bool BackToBed(WorldState world, Npc npc, long nowMs) => RulesOf(world) is { SleepFirst: not null } && RestedWake.NightWake(world, npc, nowMs);

    internal static bool LateForBed(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { SleepFirst: not null, Bedtime.RoutineMin: > 0 and var routine } || Rhythm.Rules(world) is not { } r || !HomeTending.IsDarkAt(world, nowMs) || !ShouldBeInBed(world, npc, nowMs)) return false; // a noite: no escuro (quem volta do turno da noite de manhã segue a rotina dele)
        double dayMin = world.Calendar.HoursPerDay * 60.0;
        double bedMin = world.Careers?.RhythmOf(npc.Id.Value) is { BedKnown: true } pr ? pr.BedMin : r.Bed.Custom.Hour * 60;
        double past = ((nowMs / 60_000.0 - bedMin) % dayMin + dayMin) % dayMin;
        if (past <= routine || past >= dayMin / 2 || Rhythm.WakeTargetMs(world, npc, nowMs) <= nowMs) return false; // a noite dela: até a hora de acordar dela
        long bedAtMs = nowMs - (long)(past * 60_000);
        return world.Careers?.RhythmOf(npc.Id.Value) is not { SleptMs: > 0 } slept || slept.SleptMs < bedAtMs - routine * 60_000L; // já deitou desde a hora dela (ou perto dela): a noite já começou, levanta ou volta à cama pela regra de sempre (#280)
    }

    /// <summary>#363: o corpo procura cuidado agora (uma necessidade de <c>seek</c> abaixo da faixa): o convite a dois não o põe no próximo trecho antes de ele se cuidar.</summary>
    internal static bool SeeksCare(WorldState world, Npc npc, long nowMs) => npc.ExtraNeeds is not null && RulesOf(world) is { } rules && BelowSeek(world, npc, rules, nowMs);

    /// <summary>#368: o uso em curso começou com uma necessidade que ele atende abaixo da linha de interromper (o vaso com a bexiga a 20; o nível do começo é o de agora menos o que o uso já deu):
    /// a saída para o turno não o desmancha (sem isto a saída largava o vaso e a interrupção largava a ida, hora após hora, e a bexiga ia a 2 em casa).</summary>
    internal static bool InCare(WorldState world, Npc npc, long nowMs)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { Interrupt: { } it } || npc.BodyTask is not { Action: ObjectUsage.Action, Use: { } useId } task) return false;
        if (ObjectUsage.Resolve(world, task.Building, task.Piece, useId) is not { IsSuccess: true } resolved) return false;
        double hours = Math.Max(0, nowMs - task.StartedAtMs) / (double)WorldMillis.PerHour;
        foreach (var e in resolved.Value!.Use.Effects)
            if (e.PerHour > 0 && it.Below.TryGetValue(e.Need, out var line) && HomeLife.Value(world, npc, e.Need, nowMs) is { } v && v - e.PerHour * hours < line) return true;
        return false;
    }

    /// <summary>#443 (<c>vitalFirst</c>): quem ninguém conduz, em casa e à toa, com a fome ou a sede abaixo da linha de procura (a da madrugada, de noite), come ou bebe antes do cuidado que pode esperar
    /// (<see cref="ObjectUsage.TryCare"/>: a TV, o banho), a mais abaixo da linha primeiro. O cuidado crítico do catálogo (<see cref="ObjectUsage.HasCriticalNeed"/>: a bexiga a zero) segue antes; a rotina de
    /// antes de deitar segue a dela (<c>bedtime</c>: a ceia e o lanche que enche). Verdadeiro se começou um uso; sem nada em casa que a atenda, o cuidado segue.</summary>
    internal static bool VitalFirst(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { VitalFirst: { Count: > 0 } vital, Seek: { } seek } || npc.ExtraNeeds is null || ObjectUsage.HasCriticalNeed(world, npc, nowMs)) return false;
        bool? night = null;
        int tried = 0; // as já tentadas (bit por posição da lista do dado, que é curta)
        while (true)
        {
            int pick = -1;
            double worst = 0;
            for (int i = 0; i < vital.Count && i < 32; i++)
            {
                if ((tried & (1 << i)) != 0) continue;
                string id = vital[i];
                double line = seek[id];
                if (RestedWake.NightLine(world, id) is { } nl && nl.Line < line && (night ??= RestedWake.NightWake(world, npc, nowMs)) == true) line = nl.Line; // de madrugada, a linha dela (o copo d'água, não a refeição)
                double gap = line - (HomeLife.Value(world, npc, id, nowMs) ?? 100);
                if (gap > worst) { worst = gap; pick = i; } // empate: a primeira da lista do dado
            }

            if (pick < 0) return false;
            tried |= 1 << pick;
            if (ObjectUsage.TryCritical(world, ctx, npc, vital[pick]) is not null) return true;
        }
    }

    /// <summary>A fome abaixo da linha em que o corpo procura comida (<c>seek</c>).</summary>
    internal static bool HungryNow(WorldState world, Npc npc, long nowMs) =>
        RulesOf(world) is { Seek: { } seek } && seek.TryGetValue("hunger", out double line) && (HomeLife.Value(world, npc, "hunger", nowMs) ?? 100) < line;

    /// <summary>#1147: no passo de uma hora, quem está na rua à toa ou conversando, com fome e com comida em casa, volta para comer. Sem isto passava horas fora, a uma quadra da despensa, até a fome crítica.</summary>
    internal static bool HungryAwayFromPantry(WorldState world, Npc npc, long nowMs) =>
        HourChain(world) && HungryNow(world, npc, nowMs) && !AtHomeNow(world, npc) && !CareerWork.IsAway(world, npc) && Groceries.RulesOf(world)?.Groceries is { } g
        && npc.Household is { } hid && world.FindHousehold(hid) is { } household && Groceries.DaysOf(world, g, household, nowMs) >= Groceries.EmptyDays && BodySymptoms.Refusing(world, npc, "hunger", nowMs) is null;

    /// <summary>#443: a necessidade vital (<c>vitalFirst</c>) abaixo da linha crítica (<c>below</c>) que o uso <paramref name="next"/> da fila não atende: ela passa na frente dele (a roupa depois do banho, a lavagem
    /// esperam a refeição). Nulo se nenhuma; a mais abaixo da linha primeiro.</summary>
    internal static string? VitalAhead(WorldState world, Npc npc, ObjectUseDef next, long nowMs)
    {
        if (npc.ExtraNeeds is null || RulesOf(world) is not { VitalFirst: { Count: > 0 } vital } rules) return null;
        string? worst = null;
        double gap = 0;
        for (int i = 0; i < vital.Count; i++)
        {
            string id = vital[i];
            if (!rules.Below.TryGetValue(id, out var line) || line - (HomeLife.Value(world, npc, id, nowMs) ?? 100) is not (> 0 and var g) || Serves(rules, next, id)) continue;
            if (g > gap) { worst = id; gap = g; } // empate: a primeira da lista do dado
        }

        return worst;
    }

    /// <summary>#443: o uso atende a necessidade? Pelo efeito que a sobe, ou pelo que o dado diz que ele serve (<c>interrupt.serves</c>: o fogão serve a fome, a ação delegada de comer também).</summary>
    internal static bool Serves(WorldState world, ObjectUseDef use, string need) => RulesOf(world) is { } rules && Serves(rules, use, need);

    private static bool Serves(NeedCritical rules, ObjectUseDef use, string need)
    {
        foreach (var e in use.Effects)
            if (e.Need == need && e.PerHour > 0) return true;
        if (rules.Interrupt?.Serves is not { } serves) return false;
        return serves.TryGetValue("use:" + use.Id, out var byUse) && byUse.Contains(need)
            || use.Action is { } action && serves.TryGetValue(((ActionType)action).ToString(), out var byAction) && byAction.Contains(need);
    }

    private static bool BelowSeek(WorldState world, Npc npc, NeedCritical rules, long nowMs, bool served = false) =>
        rules.Seek is { } seek && seek.Any(kv => (HomeLife.Value(world, npc, kv.Key, nowMs) ?? 100) < kv.Value && (!served || !HomeLife.HomeCannotServe(world, npc, kv.Key)));

    /// <summary>Põe o corpo a caminho da própria casa se ele está fora dela e a rota existe; a própria soleira vira entrada ao chegar (<c>OwnDoorBuilding</c>).</summary>
    private static bool GoHome(WorldState world, TickContext ctx, Npc npc)
    {
        if (HomeLife.HomeOf(world, npc) is not { } home || world.FindHousehold(npc.Household!.Value) is not { } household) return false;
        if (npc.CurrentLocation == household.Location || PlayerGround.InsideBuilding(world, npc) == home.Id.Value) return false; // já em casa: TryCritical cuida
        if (PlayerGround.DoorOf(home) is not { } door) return false;
        if (!PlayerGo.Begin(world, ctx, npc, new PlayerGo.Target(door.Doorstep, null), "Casa").IsSuccess) return false;
        npc.SetBodyTask(npc.BodyTask! with { Auto = true }); // #958: foi ele que quis ir, não o jogador: uma luta ou uma forma o para no lugar
        return true;
    }
}
