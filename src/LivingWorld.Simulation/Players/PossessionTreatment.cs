using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>Tratar quem se crê possuído (#208), pela regra <see cref="PossessionRite"/> do cenário. Quem concluiu, se importa e crê o
/// bastante vai atrás de quem saiba (quem aprendeu o ofício, na mesma cidade, e que também creia); os dois andam até o corpo e ficam com ele o
/// tempo do ritual, que gasta a paga e o material. Dando certo, a resistência da pessoa sobe e a força de quem a possui cai por um
/// tempo: quem expulsa segue sendo ela, pela disputa de sempre (<see cref="PossessionContest"/>). Dando errado, ela perde saúde e
/// resistência. Quem possui pode levar o corpo embora antes do fim. Uma pessoa por vez num caso por corpo; só eventos agendados,
/// nada por tick. Quem está preso ou sequestrado não trata, não chama nem é tratado: o caso espera. O corpo que o jogador conduz só chama se ele pedir
/// (<see cref="PlayerRite"/>). Sem cultura ou sem a regra, nada roda. Na posse plena não há disputa: o ritual não a alcança.</summary>
public static class PossessionTreatment
{
    /// <summary>A tarefa do corpo de quem trata, de quem chamou e do tratado que nenhum jogador conduz.</summary>
    public const string Action = "rite";

    public const string Strengthened = "fortaleceu", Failed = "falhou", Escaped = "escapou", NoMaterial = "material", NoPay = "paga", Declined = "recusou", Stopped = "interrompido";

    internal static PossessionRite? RulesOf(WorldState world) =>
        world.CultureModel is not null && world.Players is { Enabled: true, Possession: { Reaction: true, Rite: { } rite } } ? rite : null;

    private static double Cap => ScenarioRunner.DefaultSkillsRules.Cap;

    /// <summary>A parte da força do controle que sobra agora: 1 sem ritual recente.</summary>
    internal static double ControlLeft(WorldState world, Npc npc, long tick) =>
        world.Possession?.CaseOf(npc.Id.Value) is { Cut: > 0 } rite && WorldMillis.FromHours(tick) < rite.CutUntilMs ? 1 - rite.Cut : 1;

    /// <summary>Quem concluiu possessão e apoia a pessoa vai atrás de quem trate, se crê o bastante e ninguém já foi.</summary>
    internal static void Seek(WorldState world, TickContext ctx, Npc seeker, Npc body)
    {
        if (RulesOf(world) is not { } rules || !Cares(world, rules, seeker, body) || world.Possession?.CaseOf(body.Id.Value) is not null) return;
        var rite = new RiteCase { Body = body.Id.Value, Seeker = seeker.Id.Value };
        world.PossessionBook().Open(rite);
        Call(world, ctx, rules, rite, seeker, body, world.CurrentDate.TotalMilliseconds);
    }

    internal static void OnEvent(WorldState world, TickContext ctx, string? payload)
    {
        if (payload?.Split('|') is not { Length: 2 } parts || !long.TryParse(parts[0], out long id) || !long.TryParse(parts[1], out long at)) return;
        if (world.Possession?.CaseOf(id) is not { } rite || rite.AtMs != at) return;
        var book = world.PossessionBook(); // marca o livro: o caso muda daqui em diante
        long now = world.CurrentDate.TotalMilliseconds;
        var body = world.FindNpc(new NpcId(id));
        var seeker = world.FindNpc(new NpcId(rite.Seeker));
        if (RulesOf(world) is not { } rules || body is not { IsAlive: true } || !Possessed(world, body))
        {
            Release(world, rite, now);
            book.Close(rite);
            return;
        }

        switch (rite.Stage)
        {
            case RiteStage.Going: Begin(world, ctx, rules, rite, seeker, body, now); break;
            case RiteStage.Holding: Finish(world, ctx, rules, rite, seeker, body, now); break;
            default:
                if (Jailed(world, body) && !RiteVisits.LetsIn(world, body)) { Wait(world, ctx, rite, now + (RiteVisits.InCell(world, body) ? 1 : rules.EveryHours) * WorldMillis.PerHour); break; } // #1279: na cadeia, na hora da visita
                if (!(rite.Asked && seeker is { IsAlive: true } && seeker.City == body.City && !Jailed(world, seeker)))
                {
                    rite.Asked = false;
                    bool cares = seeker is not null && Cares(world, rules, seeker, body);
                    bool later = cares && Jailed(world, seeker!) || now < rite.CutUntilMs; // sai da prisão e volta a procurar; o que o último ritual tirou ainda vale
                    if (!cares || Jailed(world, seeker!)) seeker = NextSeeker(world, rules, book, body);
                    if (seeker is null)
                    {
                        if (later) Wait(world, ctx, rite, now + rules.EveryHours * WorldMillis.PerHour);
                        else book.Close(rite);
                        break;
                    }
                }
                rite.Seeker = seeker!.Id.Value;
                Call(world, ctx, rules, rite, seeker, body, now);
                break;
        }
    }

    /// <summary>Na cadeia, no asilo, no esconderijo ou num cativeiro: não sai dali, nem alguém entra para tratar.</summary>
    internal static bool Jailed(WorldState world, Npc npc) => world.Crime is { AnyHeld: true } crime && crime.Holds(npc.Id.Value);

    /// <summary>Não está ali para tratar, chamar nem ser tratado agora: preso, seguro por um poder, fora (no turno, numa ida, do mundo), desmaiado ou no chão por um impacto.</summary>
    internal static bool Held(WorldState world, Npc npc) =>
        Jailed(world, npc) || Crime.Seizure.Holds(world, npc) || npc.IsAway || CareerWork.IsAway(world, npc) || Fainting.Down(npc) || Impacts.Down(world, npc);

    /// <summary>#1279: não dá para tratá-lo agora: fora dali, ou numa cela em que a guarda não deixa ninguém entrar. Quem está na cadeia é tratado lá dentro.</summary>
    internal static bool Out(WorldState world, Npc body, bool within = false) => Jailed(world, body)
        ? !(within ? RiteVisits.InCell(world, body) : RiteVisits.LetsIn(world, body)) || Extraordinary.Realtime.PowerCombat.IsHeld(world, body) || body.IsAway || Fainting.Down(body) || Impacts.Down(world, body) : Held(world, body);

    /// <summary>Quem trata ainda está nisso: por vontade própria ou, conduzido, pelo sim do jogador, enquanto não larga o que faz.</summary>
    private static bool Treats(WorldState world, RiteCase rite, Npc healer, Npc body) => Came(world, healer, body)
        || rite.LedBy is { } player && healer is { IsAlive: true, BodyTask: { Action: Action } task } && healer.ControllerId == player && task.Partner == body.Id.Value && !Held(world, healer);

    /// <summary>No meio de um ritual (a caminho dele ou nele): o emprego e o trabalho por dia não a tiram dali.</summary>
    internal static bool Busy(Npc npc) => npc.BodyTask is { Action: Action };

    /// <summary>A decisão o deixa no ritual até o evento que o encerra, que num passo grande vem no mesmo tick, depois dela: sem isso ia lavar a louça com quem chamou à espera.</summary>
    internal static bool Holds(Npc npc, long nowMs) => npc.BodyTask is { Action: Action } task && nowMs <= task.UntilMs + WorldMillis.PerHour;

    internal static bool Possessed(WorldState world, Npc body) =>
        body.ControllerId is not null || Extraordinary.Mechanics.ControlMechanic.PossessingPower(world, body) is not null;

    private static bool Believes(WorldState world, PossessionRite rules, Npc npc) => PossessionWitness.Belief(world, npc) >= rules.SeekBelief;

    private static bool Cares(WorldState world, PossessionRite rules, Npc npc, Npc body) =>
        npc.IsAlive && npc.ControllerId is null && npc.City == body.City && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Child && Believes(world, rules, npc) && PossessionWill.CareFor(world, npc, body) >= world.Players.Possession.HelpCare;

    /// <summary>Quem chamava morreu, foi embora ou deixou de crer: outro que também concluiu e se importa assume.</summary>
    private static Npc? NextSeeker(WorldState world, PossessionRite rules, PossessionLedger book, Npc body)
    {
        foreach (var s in book.Suspicions)
            if (s.Body == body.Id.Value && s.Concluded && world.FindNpc(new NpcId(s.Observer)) is { } other && Cares(world, rules, other, body) && !Jailed(world, other)) return other;
        return null;
    }

    /// <summary>Pode largar o que faz agora: acordado, no mapa, sem tarefa do corpo que o prenda (a louça e a TV ele larga, como quem ouve a campainha), sem turno antes do fim do ritual, dono de si e solto.</summary>
    private static bool Free(WorldState world, PossessionRite rules, Npc npc) =>
        Visits.DropsWhatItDoes(world, npc) && Own(world, npc) && world.CurrentDate.TotalMilliseconds is var now && now + (rules.Hours + 1) * WorldMillis.PerHour is var until
        && !CareerWork.ShiftLeavesBefore(world, npc, now, until) && (HomePlan.NextCommitment(world, npc, now) is not { } next || next.Leave > until);

    /// <summary>Ainda está no ritual a que veio, e por vontade própria.</summary>
    private static bool Came(WorldState world, Npc npc, Npc body) => npc.BodyTask is { Action: Action } task && task.Partner == body.Id.Value && Own(world, npc);

    private static bool Own(WorldState world, Npc npc) =>
        npc.IsAlive && npc.ControllerId is null && npc.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && !Visits.Holds(world, npc) && !Extraordinary.Mechanics.ControlMechanic.IsPossessed(world, npc) && !Held(world, npc);

    /// <summary>Quem mais sabe tratar na cidade e está livre agora, também quem aprendeu o ofício e vive de outro (a curandeira que lavra); <c>Known</c>: há alguém que saiba, livre ou não.</summary>
    internal static (Npc? Healer, bool Known) FindHealer(WorldState world, PossessionRite rules, Npc body, Npc? seeker = null)
    {
        var skill = new SkillType(rules.Skill);
        Npc? healer = null;
        bool known = false;
        foreach (var other in world.AliveNpcIndex.Alive) // em ordem de id: empate fica com o menor
        {
            if (other.City != body.City || other.Id == body.Id || other.Skills.Get(skill) < rules.MinSkill
                || world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) == LifeStage.Child || !Believes(world, rules, other)) continue;
            known = true;
            if ((Free(world, rules, other) || seeker is not null && RiteVisits.Asks(world, seeker, other, body)) && !Population.Family.HouseholdCare.StaysHome(world, other, world.CurrentDate.TotalHours) // #760: o dia é de cuidar do idoso, ou do resguardo
                && (healer is null || other.Skills.Get(skill) > healer.Skills.Get(skill))) healer = other;
        }
        return (healer, known);
    }

    internal static void Call(WorldState world, TickContext ctx, PossessionRite rules, RiteCase rite, Npc seeker, Npc body, long now)
    {
        var (healer, known) = FindHealer(world, rules, body, seeker);
        if (!known)
        {
            if (rite.Healer != RiteCase.Nobody) Sought(ctx, rite, RiteCase.Nobody);
            Wait(world, ctx, rite, now + rules.EveryHours * WorldMillis.PerHour);
            return;
        }

        if (healer is null || Out(world, body) || (rite.Asked && seeker.ControllerId is not null ? Held(world, seeker) : !Free(world, rules, seeker))) { Wait(world, ctx, rite, now + WorldMillis.PerHour); return; } // de noite, em viagem: tenta na hora seguinte
        if (rite.Healer != healer.Id.Value) Sought(ctx, rite, healer.Id.Value);
        if (Short(world, rules, seeker, healer) is { } lacking) { End(world, ctx, rules, rite, lacking, now); return; }
        if (healer.ControllerId is not null && !RiteVisits.Agreed(world, rules, seeker, healer, body)) { Wait(world, ctx, rite, now + WorldMillis.PerHour); return; } // #1279: o jogador responde

        rite.LedBy = healer.ControllerId;
        var spot = PlayerGround.PoseOf(world, body);
        long arrive = now + WalkMs(world, Cells(PlayerGround.PoseOf(world, seeker), PlayerGround.PoseOf(world, healer)) + Cells(PlayerGround.PoseOf(world, healer), spot));
        Move(rite, RiteStage.Going, now);
        Hold(world, ctx, healer, body, now, arrive, walking: true);
        if (seeker.Id != healer.Id && seeker.ControllerId is null) Hold(world, ctx, seeker, body, now, arrive, walking: true);
        Schedule(ctx, rite, arrive);
    }

    /// <summary>Chegaram: confere de novo quem trata e quem chamou (no caminho um jogador pode ter tomado o corpo de um deles), gasta a paga e o material e começa. O corpo que ninguém ordena fica; o do jogador só fica se ele deixar.</summary>
    private static void Begin(WorldState world, TickContext ctx, PossessionRite rules, RiteCase rite, Npc? seeker, Npc body, long now)
    {
        if (world.FindNpc(new NpcId(rite.Healer)) is not { IsAlive: true } healer || seeker is not { IsAlive: true } || healer.City != body.City || Out(world, body)
            || !Treats(world, rite, healer, body) || seeker.Id != healer.Id && !(rite.Asked && seeker.ControllerId is not null ? !Held(world, seeker) : Came(world, seeker, body)))
        {
            Release(world, rite, now);
            Wait(world, ctx, rite, now + WorldMillis.PerHour);
            return;
        }

        if (Short(world, rules, seeker, healer) is { } lacking) { End(world, ctx, rules, rite, lacking, now); return; }
        if (healer.Household != seeker.Household && rules.Fee > 0)
        {
            seeker.TryDebitWallet(new Money(rules.Fee));
            healer.CreditWallet(new Money(rules.Fee));
        }
        if (rules.Material is { } material) PantryWith(world, rules, seeker, healer)!.Withdraw(new ResourceType(material), rules.MaterialUnits);

        long until = now + rules.Hours * WorldMillis.PerHour;
        Move(rite, RiteStage.Holding, now);
        Hold(world, ctx, healer, body, now, until, walking: false);
        if (seeker.Id != healer.Id && seeker.ControllerId is null) Hold(world, ctx, seeker, body, now, until, walking: false);
        if (body.ControllerId is null && !Jailed(world, body)) body.SetBodyTask(new BodyTask(Action, now, until) { Partner = healer.Id.Value, Doing = true });
        Schedule(ctx, rite, until);
    }

    private static void Finish(WorldState world, TickContext ctx, PossessionRite rules, RiteCase rite, Npc? seeker, Npc body, long now)
    {
        var healer = world.FindNpc(new NpcId(rite.Healer));
        if (healer is null || !Treats(world, rite, healer, body) || Out(world, body, within: true)) { End(world, ctx, rules, rite, Stopped, now); return; }
        if (!Beside(world, healer, body)) { End(world, ctx, rules, rite, Escaped, now); return; }

        var skill = new SkillType(rules.Skill);
        double level = Math.Clamp(healer.Skills.Get(skill) / Cap, 0, 1);
        bool worked = ctx.OneShot($"rite-{healer.Id.Value}-{body.Id.Value}-{now}").NextDouble() < rules.SuccessBase + rules.SuccessPerSkill * level;
        long hour = WorldMillis.ToHourFloor(now);
        if (worked)
        {
            PossessionContest.Shift(world, body, hour, rules.Resistance * level);
            rite.Cut = rules.ControlCut * level;
            rite.CutUntilMs = now + rules.ControlCutHours * WorldMillis.PerHour;
        }
        else
        {
            PossessionContest.Shift(world, body, hour, -rules.FailResistance);
            body.SetHealth(Math.Max(Math.Min(body.Health, AliveNpcIndex.EndangeredHealth + 1), body.Health - rules.FailHealth));
        }

        // o ofício se pratica tratando (vale um dia de oficina); e o resultado pesa no que quem chamou sente por quem tratou
        healer.GainSkill(skill, SkillPracticeSystem.PracticeGain(world, world.TradesOf(ScenarioRunner.DefaultSkillsRules), healer, skill), Cap);
        if (seeker is { IsAlive: true } && seeker.Id != healer.Id)
        {
            var tie = world.GetOrCreateRelationship(new RelationshipKey(seeker.Id, healer.Id), hour);
            tie.ApplyEvent(worked ? RelationshipEventType.Help : RelationshipEventType.Trade, world.FamilyRules);
            tie.MarkContact(hour);
        }

        Remember(world, body, $"{healer.Name} fez um ritual para livrar {body.Name}: {(worked ? "ajudou" : "fez mal")}", hour, healer, body);
        if (seeker is { IsAlive: true }) Remember(world, seeker, $"{healer.Name} fez um ritual para livrar {body.Name}: {(worked ? "ajudou" : "fez mal")}", hour, healer, body);
        End(world, ctx, rules, rite, worked ? Strengthened : Failed, now);
    }

    private static void Remember(WorldState world, Npc who, string text, long hour, Npc healer, Npc body) =>
        world.AddNpcMemory(who.Id, MemoryCategory.Episodic, text, 70, hour, [healer.Id, body.Id], who.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);

    /// <summary>O que falta para o ritual, ou nulo: a paga de quem é de outra casa e o material numa das duas despensas.</summary>
    internal static string? Short(WorldState world, PossessionRite rules, Npc seeker, Npc healer)
    {
        if (healer.Household != seeker.Household && seeker.Wallet.Amount < rules.Fee) return NoPay;
        return rules.Material is not null && PantryWith(world, rules, seeker, healer) is null ? NoMaterial : null;
    }

    private static Household? PantryWith(WorldState world, PossessionRite rules, Npc seeker, Npc healer)
    {
        var material = new ResourceType(rules.Material!.Value);
        foreach (var who in (ReadOnlySpan<Npc>)[seeker, healer])
            if (who.Household is { } id && world.FindHousehold(id) is { } home && home.Stock.GetValueOrDefault(material) >= rules.MaterialUnits) return home;
        return null;
    }

    internal static void End(WorldState world, TickContext ctx, PossessionRite rules, RiteCase rite, string how, long now)
    {
        Release(world, rite, now);
        rite.How = how;
        rite.SinceMs = now;
        rite.Asked = false;
        ctx.LogEvent(WorldEventKind.RiteHeld, $"{rite.Healer}|{rite.Body}|{rite.Seeker}|{how}", PossessionSystem.SystemName);
        Wait(world, ctx, rite, now + rules.EveryHours * WorldMillis.PerHour);
    }

    private static void Move(RiteCase rite, RiteStage stage, long now)
    {
        rite.Stage = stage;
        rite.SinceMs = now;
        rite.How = null;
    }

    private static void Sought(TickContext ctx, RiteCase rite, long healer)
    {
        rite.Healer = healer;
        ctx.LogEvent(WorldEventKind.RiteSought, $"{rite.Seeker}|{rite.Body}|{healer}", PossessionSystem.SystemName);
    }

    private static void Wait(WorldState world, TickContext ctx, RiteCase rite, long at)
    {
        rite.Stage = RiteStage.Waiting;
        Schedule(ctx, rite, at);
    }

    private static void Schedule(TickContext ctx, RiteCase rite, long at)
    {
        rite.AtMs = at;
        ctx.ScheduleEventAtMs(at, PossessionSystem.SystemName, $"{rite.Body}|{at}");
    }

    /// <summary>O corpo fica nisso até <paramref name="until"/>: a decisão da hora o deixa em paz (como quem acode um desmaiado).</summary>
    private static void Hold(WorldState world, TickContext ctx, Npc npc, Npc body, long now, long until, bool walking)
    {
        if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
        npc.SetUseQueue(null);
        if (npc.IntentStatus == IntentStatus.Active) npc.InvalidateIntent();
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        if (!walking) SocialInteractions.PlaceBeside(world, npc, body);
        npc.SetBodyTask(new BodyTask(Action, now, until) { Partner = body.Id.Value, Doing = !walking });
        npc.Step(until, 0, now);
    }

    private static void Release(WorldState world, RiteCase rite, long now)
    {
        foreach (long id in (ReadOnlySpan<long>)[rite.Healer, rite.Seeker, rite.Body])
        {
            if (world.FindNpc(new NpcId(id)) is not { BodyTask.Action: Action } npc) continue;
            npc.SetBodyTask(null);
            npc.Step(now, 0, now);
            PlayerCommands.WakeNow(world, npc);
        }
    }

    /// <summary>Quem trata ainda está com o corpo: o mesmo prédio ou a mesma célula, ou a do lado.</summary>
    private static bool Beside(WorldState world, Npc healer, Npc body)
    {
        var inside = PlayerGround.InsideBuilding(world, body);
        if (inside != PlayerGround.InsideBuilding(world, healer)) return false;
        return inside is not null || Cells(PlayerGround.PoseOf(world, healer), PlayerGround.PoseOf(world, body)) <= 1;
    }

    private static long Cells(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static long WalkMs(WorldState world, long cells) =>
        Math.Max(60_000L, (long)(cells * 1.4 * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000));

    /// <summary>O que se vê do corpo no ritual (o rótulo do balão), ou nulo.</summary>
    internal static BodyView? ViewOf(WorldState world, Npc npc)
    {
        if (npc.BodyTask is not { Action: Action } task || world.FindNpc(new NpcId(task.Partner)) is not { } other) return null;
        if (world.Possession?.CaseOf(npc.Id.Value) is not null) return new BodyView(Action, $"Num ritual com {other.GivenName}", "", other.Id.Value);
        return new BodyView(Action, task.Doing ? $"Num ritual por {other.GivenName}" : $"Indo tratar {other.GivenName}", "", other.Id.Value);
    }
}
