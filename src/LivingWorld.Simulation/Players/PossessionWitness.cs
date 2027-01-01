using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>Estranhamento, descoberta e reação à posse (AD-197f, decisão do dono: "se agir imitando igual ninguém repara, se agir
/// diferente podem estranhar"; "nada hardcoded"). Vale para qualquer corpo conduzido de fora (posse comum ou plena), sem sorteio:
/// <list type="bullet">
/// <item><b>Desvio</b>: a ação pedida comparada com o costume da pessoa naquela hora (a rotina do ofício e da idade): igual não
/// desvia; diferente desvia <see cref="PossessionRules.OffRoutineDeviation"/>. Um golpe desvia na medida do quanto ferir vai
/// contra os valores dela (no mínimo <see cref="PossessionRules.StrikeDeviation"/>).</item>
/// <item><b>Quem repara</b>: quem convive com ela (mora junto) e quem tem vínculo com ela e está na mesma célula, na medida do
/// vínculo; quem vigia repara sempre. O estranhamento fica no <see cref="PossessionLedger"/>.</item>
/// <item><b>Boato</b>: passado <see cref="PossessionRules.RumorAt"/>, o observador comenta: quem mora com ele ouve, pela metade, estando os dois
/// acordados e juntos (<see cref="Hears"/>); quem não está ouve quando se encontrarem (#1059).</item>
/// <item><b>Conclusão</b> (crença, não verdade): estranhamento a partir de <see cref="PossessionRules.ConcludeAt"/> / crença de quem
/// estranha (<see cref="Belief"/>).</item>
/// <item><b>Reação</b> de quem conclui: quem se importa com a pessoa apoia (a resistência dela sobe e ela pode expulsar a posse);
/// quem não se importa e é violento ataca o corpo (a briga e a justiça de sempre); o resto vigia. Quem apoia e crê o bastante vai
/// atrás de quem saiba tratar (<see cref="PossessionTreatment"/>).</item>
/// </list></summary>
public static class PossessionWitness
{
    internal const string TellKind = "pr";

    private static bool On(WorldState world) => world.Players.Enabled && world.Players.Possession.Strangeness;

    /// <summary>O controlador pediu <paramref name="action"/>: desvia do costume da pessoa nesta hora?</summary>
    internal static void OnAction(WorldState world, TickContext ctx, Npc body, ActionType? action)
    {
        if (!On(world) || action is not { } chosen) return;
        var routine = RoutineOf(world, body);
        if (chosen == routine) return; // imitou: ninguém repara
        Observe(world, ctx, body, world.Players.Possession.OffRoutineDeviation, PossessionManner.Routine, usual: routine);
    }

    /// <summary>O que a pessoa costuma fazer agora.</summary>
    internal static ActionType RoutineOf(WorldState world, Npc body) => LivingWorld.Simulation.Careers.CareerRoutine.Now(world, body, world.ActionCatalog,
        body.Profession == ProfessionType.None ? null : body.Profession, world.LifeStageRules.LifeStageOf(body.AgeYears(world.CurrentDate))); // #285

    /// <summary>O corpo golpeou <paramref name="target"/>: desvio na medida dos valores da pessoa.</summary>
    internal static void OnStrike(WorldState world, TickContext ctx, Npc body, Npc target)
    {
        if (!On(world)) return;
        Observe(world, ctx, body, Math.Max(world.Players.Possession.StrikeDeviation, PossessionContest.HarmWeight(world, body, target)), PossessionManner.Strike);
    }

    /// <summary>AD-197d: o corpo cumpriu uma ordem contra o que a pessoa valoriza (vender a casa, abandonar o filho): desvio na medida
    /// do peso dela, como o golpe.</summary>
    internal static void OnOrder(WorldState world, TickContext ctx, Npc body, double weight)
    {
        if (!On(world)) return;
        Observe(world, ctx, body, Math.Max(world.Players.Possession.StrikeDeviation, weight), PossessionManner.Order);
    }

    /// <summary>#209: apareceu uma lacuna: quem possui não sabia o que a pessoa saberia. <paramref name="addressed"/> é com quem ela
    /// falou (repara sempre, conhece a pessoa); nulo, repara quem convive com ela.</summary>
    internal static void OnGap(WorldState world, TickContext ctx, Npc body, double deviation, Npc? addressed, string why)
    {
        if (!On(world)) return;
        Observe(world, ctx, body, deviation, why, addressed);
    }

    /// <summary>#1462: o corpo tratou mal, por palavra ou gesto, alguém de quem a pessoa gosta: quem ouviu e quem estava ali estranham.</summary>
    internal static void OnHarsh(WorldState world, TickContext ctx, Npc body, Npc other)
    {
        if (!On(world) || PossessorLore.RulesFor(world, body) is not { } rules || !PossessionManner.Fond(world, body, other)) return;
        Observe(world, ctx, body, rules.HarshAmount, PossessionManner.Harsh, other);
    }

    /// <summary>O quanto <paramref name="observer"/> crê em possessão (0 a 1, #208): os valores dele (o alvo <c>belief.possession</c> da
    /// cultura) e a fé que ele tem (#305, a mesma conta de quem admira um dom) sobre o que o mundo dá a ver — inteiro onde o extraordinário existe, metade onde não. Zero = nunca conclui.</summary>
    internal static double Belief(WorldState world, Npc observer) => Math.Clamp(
        (world.Extraordinary.Enabled ? 1.0 : 0.5) * CultureMechanic.PersonFactor(world, static m => m.PossessionBelief, observer)
            * LivingWorld.Simulation.Objects.FaithMechanic.AweOf(world, observer, world.CurrentDate.TotalMilliseconds), 0, 1);

    private static void Observe(WorldState world, TickContext ctx, Npc body, double deviation, string why, Npc? addressed = null, ActionType? usual = null)
    {
        if (deviation <= 0) return;
        if (body.PlayerCharacterOf is { } owner && body.ControllerId == owner) return; // #63: o personagem próprio não é possuído: o que ele faz é dele
        var book = world.PossessionBook();
        var home = body.Household;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == body.Id || other.City != body.City) continue;
            bool together = home is not null && other.Household == home;
            bool spoken = addressed is not null && other.Id == addressed.Id;
            double familiarity = together || spoken ? 1.0 : Math.Max(Familiarity(world, other, body), PossessionAbsence.AtTheSamePost(other, body)); // #1085: o colega de posto vê o serviço errado
            bool vigil = book.Suspicions.Count > 0 && Find(book, other.Id.Value, body.Id.Value) is { Vigil: true };
            bool absent = !spoken && !Hears(world, other, body);
            if (absent) // #1085: quem não está ali acordado só repara que ele faltou onde devia estar
            {
                if (usual == ActionType.Sleep && together && PossessionAbsence.SleepsAtHome(world, other)) { Unslept(world, ctx, book, other, body, deviation); continue; }
                if (usual is not { } missed || PossessionAbsence.Misses(world, other, body, missed, together) is not (> 0 and var known)) continue;
                familiarity = Math.Max(familiarity, known);
            }
            else if (!vigil && (familiarity <= 0 || (!together && !spoken && other.CurrentLocation != body.CurrentLocation))) continue;
            Add(world, ctx, book, other, body, deviation * Math.Max(familiarity, vigil ? 1.0 : 0), why, saw: !absent);
        }

        if (book.Suspicions.Count == 0) world.TrimPossession();
    }

    /// <summary>#1085: dormia ao lado de uma cama vazia: na manhã seguinte dá por isso. A noite inteira pesa de uma vez, ao acordar.</summary>
    private static void Unslept(WorldState world, TickContext ctx, PossessionLedger book, Npc sleeper, Npc body, double deviation)
    {
        var s = book.Of(sleeper.Id.Value, body.Id.Value);
        if (s.Overnight == 0) TellNextHour(world, ctx, s, world.CurrentDate.TotalMilliseconds);
        s.Overnight += deviation;
    }

    private static Suspicion? Find(PossessionLedger book, long observer, long body) =>
        book.Suspicions.FirstOrDefault(s => s.Observer == observer && s.Body == body);

    /// <summary>Quanto <paramref name="observer"/> conhece o jeito de <paramref name="body"/> (0..1): o laço que tem com ele, a partir
    /// do vínculo próximo da AD-196.</summary>
    private static double Familiarity(WorldState world, Npc observer, Npc body)
    {
        if (!world.Relationships.TryGetValue(new RelationshipKey(observer.Id, body.Id), out var tie)) return 0;
        double bond = (tie.Trust + tie.Affection) / 2;
        return bond >= Disappearance.CloseBond ? bond / 100.0 : 0;
    }

    private static void Add(WorldState world, TickContext ctx, PossessionLedger book, Npc observer, Npc body, double amount, string why, bool saw = true)
    {
        var rules = world.Players.Possession;
        var s = book.Of(observer.Id.Value, body.Id.Value);
        s.Value += amount;
        s.Tick = ctx.CurrentTick;
        s.Why = why;
        if (saw) PossessionPursuit.Notice(world, s, observer, body); // #1059: quem o vê guarda onde
        if (!s.Rumored && s.Value >= rules.RumorAt)
        {
            s.Rumored = true;
            ctx.LogEvent(WorldEventKind.PossessionSuspected,
                string.Create(CultureInfo.InvariantCulture, $"{observer.Id.Value}|{body.Id.Value}|{s.Value:0}"), PossessionSystem.SystemName);
            if (observer.Household is { } oh && world.FindHousehold(oh) is { } house)
            {
                s.Untold = house.Members.Where(m => m != observer.Id && m != body.Id).Select(m => m.Value).Order().ToList();
                Tell(world, ctx, book, s, observer, body, world.CurrentDate.TotalMilliseconds);
            }
        }
        if (!s.Concluded && Belief(world, observer) is > 0 and var belief && s.Value >= rules.ConcludeAt / belief) Conclude(world, ctx, s, observer, body);
    }

    /// <summary>#1059: conta a quem mora com ele e o ouve agora: o estranhamento, pela metade, e onde viu o corpo. Faltando alguém, tenta de novo na hora
    /// seguinte, por até <see cref="PlayerRules.NewsDays"/> dias: sem ninguém por ouvir, nada roda.</summary>
    private static void Tell(WorldState world, TickContext ctx, PossessionLedger book, Suspicion s, Npc teller, Npc body, long sinceMs)
    {
        foreach (long id in s.Untold!.ToList())
        {
            var listener = world.FindNpc(new NpcId(id));
            bool lives = listener is { IsAlive: true } && listener.Household == teller.Household;
            if (lives && !Hears(world, listener!, teller)) continue;
            s.Untold!.Remove(id);
            if (!lives) continue;
            var heard = book.Of(id, body.Id.Value);
            if (s.Seen is { } told && (heard.Seen?.AtMs ?? -1) < told.AtMs) heard.Seen = told;
            Add(world, ctx, book, listener!, body, s.Value / 2, PossessionManner.Told);
        }

        long now = world.CurrentDate.TotalMilliseconds;
        if (now - sinceMs >= world.Players.NewsDays * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour) s.Untold!.Clear();
        if (s.Untold!.Count == 0) { s.Untold = null; return; }
        TellNextHour(world, ctx, s, sinceMs);
    }

    private static void TellNextHour(WorldState world, TickContext ctx, Suspicion s, long sinceMs) =>
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + WorldMillis.PerHour, BodyTaskSystem.SystemName,
            string.Create(CultureInfo.InvariantCulture, $"{s.Observer}|{sinceMs}|{TellKind}|{s.Body}"));

    /// <summary>O evento da hora do boato (<c>id|desde|pr|corpo</c>).</summary>
    internal static void TellLater(WorldState world, TickContext ctx, long tellerId, long sinceMs, long bodyId)
    {
        if (world.Possession is null) return;
        var book = world.PossessionBook();
        if (Find(book, tellerId, bodyId) is { Overnight: > 0 } slept)
        {
            if (world.FindNpc(new NpcId(tellerId)) is { IsAlive: true } sleeper && world.FindNpc(new NpcId(bodyId)) is { IsAlive: true } absent)
            {
                if (sleeper.CurrentAction == ActionType.Sleep) { TellNextHour(world, ctx, slept, sinceMs); return; }
                (double night, slept.Overnight) = (slept.Overnight, 0);
                Add(world, ctx, book, sleeper, absent, night, PossessionManner.Routine, saw: false);
            }
            else slept.Overnight = 0;
            return;
        }

        if (Find(book, tellerId, bodyId) is not { Untold: not null } s) return;
        if (world.FindNpc(new NpcId(tellerId)) is { IsAlive: true } teller && world.FindNpc(new NpcId(bodyId)) is { IsAlive: true } body) Tell(world, ctx, book, s, teller, body, sinceMs);
        else s.Untold = null;
    }

    /// <summary>Ouve quem está acordado e junto de quem conta: no mesmo prédio, ou perto na rua; ninguém ouve de quem está no turno ou no mercado.</summary>
    internal static bool Hears(WorldState world, Npc listener, Npc teller) =>
        listener.CurrentAction != ActionType.Sleep && teller.CurrentAction != ActionType.Sleep && Together(world, listener, teller);

    /// <summary>No mesmo lugar, e nenhum dos dois no turno, no mercado ou numa viagem.</summary>
    private static bool Together(WorldState world, Npc listener, Npc teller) =>
        listener.City == teller.City && ReturnNews.Near(world, listener, teller)
        && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, listener) && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, teller);

    private static void Conclude(WorldState world, TickContext ctx, Suspicion s, Npc observer, Npc body)
    {
        s.Concluded = true;
        long now = ctx.CurrentTick;
        ctx.LogEvent(WorldEventKind.PossessionConcluded,
            string.Create(CultureInfo.InvariantCulture, $"{observer.Id.Value}|{body.Id.Value}|{s.Value:0}"), PossessionSystem.SystemName);
        world.AddNpcMemory(observer.Id, MemoryCategory.Episodic, $"{observer.Name} acredita que {body.Name} não é mais {body.Name}: está {LivingWorld.Domain.Objects.Gendered.Pick("possuído", "possuída", body.Sex)}",
            80, now, [body.Id], observer.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);
        var rules = world.Players.Possession;
        if (!world.Players.Enabled || !rules.Reaction) return;

        double care = PossessionWill.CareFor(world, observer, body);
        string how;
        if (care >= rules.HelpCare)
        {
            how = "apoio"; // fica perto, chama a pessoa pelo nome: a vontade dela ganha força
            PossessionContest.Shift(world, body, now, rules.SupportBoost);
            PsycheMechanic.Experience(world, observer, LivingWorld.Domain.Cognition.LifeEventKind.KinDisappeared, body.Id.Value, now, care / 100.0,
                world.Players.KinDisappeared); // perdeu a pessoa para outra vontade: luto e medo como no sumiço
        }
        else if (world.CrimeOn
                 && LivingWorld.Simulation.Crime.Violence.Propensity(world, world.CrimeRules!.Violence, observer, now) >= rules.ViolentPropensity)
        {
            PossessionPursuit.React(world, ctx, s, observer, body); // #954: ao alcance bate; longe, vai até ele; perdendo-o de vista, vigia
            return;
        }
        else
        {
            how = "vigilia";
            s.Vigil = true;
        }
        ctx.LogEvent(WorldEventKind.PossessionConfronted, $"{observer.Id.Value}|{body.Id.Value}|{how}", PossessionSystem.SystemName);
        if (how == "apoio") PossessionTreatment.Seek(world, ctx, observer, body);
    }
}
