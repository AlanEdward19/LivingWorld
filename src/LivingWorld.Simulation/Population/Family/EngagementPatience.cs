using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>A paciência de quem espera um noivo que um jogador conduz (#1186) ou que deixou este universo (#691). Nada é sorteado nem marcado de antemão: a cada revisão a
/// pessoa pesa de novo quem é, o que sente e o que vive, e sobe um degrau (pergunta, cobra, magoa-se, dá o ultimato) antes de desistir.
/// Mundo sem jogador nem outros universos nunca passa por aqui.</summary>
public static class EngagementPatience
{
    private const double Half = 50, Full = 100;

    /// <summary>Abaixo disto nenhum motivo se destaca: a pessoa só se cansou.</summary>
    private const double MotiveFrom = -0.15;

    /// <summary>Faixa do que a cultura viva muda na espera.</summary>
    private const double MinNorm = 0.25, MaxNorm = 4;

    /// <summary>Uma revisão de <paramref name="self"/>, que ninguém conduz, à espera de <paramref name="other"/>. Verdadeiro = desistiu.</summary>
    /// <param name="earlierDays">Dias que um mundo gravado antes desta regra já contava.</param>
    public static bool Review(WorldState world, TickContext ctx, EngagementRules rules, Npc self, Npc other, int earlierDays)
    {
        long now = ctx.CurrentTick;
        var state = self.Engagement is { Over: false } current && current.With == other.Id.Value ? current
            : new EngagementState(other.Id.Value, earlierDays, OldHurt(rules, self));
        int passed = state.SeenTick > 0 ? (int)((now - state.SeenTick) / world.Calendar.HoursPerDay) : 0;
        double months = passed / (double)world.Calendar.DaysPerMonth;
        double fade = Math.Clamp(rules.HurtFadePerMonth * months * (0.5 + self.Personality.Agreeableness / Full), 0, 1);
        state = state with { WaitedDays = state.WaitedDays + passed, Hurt = state.Hurt * (1 - fade), SeenTick = now };

        double patience = DaysOf(world, rules, self, other, state.Hurt, out var motive);
        if (state.Stage == EngagementStage.Ultimatum && state.WaitedDays >= patience
            && now - state.StageTick >= (long)rules.UltimatumDays * world.Calendar.HoursPerDay)
        {
            GiveUp(world, ctx, rules, self, other, state, motive);
            return true;
        }

        var reached = StageAt(rules, state.WaitedDays / patience);
        if (reached > state.Stage)
        {
            // um degrau por vez: o outro vê cada um chegar
            state = state with { Stage = state.Stage + 1, StageTick = now };
            if (state.Stage == EngagementStage.Hurt)
            {
                state = state with { Hurt = Math.Min(Full, state.Hurt + rules.HurtBlow * (1.5 - self.Personality.EmotionalStability / Full)) };
                if (world.Relationships.TryGetValue(new RelationshipKey(self.Id, other.Id), out var felt)) felt.Shift(RelationshipAxis.Affection, -rules.HurtAffectionLoss);
            }
            Log(ctx, self, other, state.Stage, state.WaitedDays);
        }
        else if (reached < state.Stage)
            state = state with { Stage = reached, StageTick = now }; // algo mudou para melhor: a cobrança esfria
        self.SetEngagement(state);
        return false;
    }

    /// <summary>Ninguém livre espera (os dois são conduzidos): o tempo de quem já esperava para de contar.</summary>
    public static void Pause(Npc npc)
    {
        if (npc.Engagement is { Over: false, SeenTick: > 0 } state) npc.SetEngagement(state with { SeenTick = 0 });
    }

    /// <summary>Quantos dias <paramref name="self"/> espera por <paramref name="other"/>, pelo que é, sente e vive agora; <paramref
    /// name="motive"/> é o que mais encurta a espera.</summary>
    public static double DaysOf(WorldState world, EngagementRules rules, Npc self, Npc? other, double hurt, out EngagementMotive motive)
    {
        var p = self.Personality;
        long tick = world.CurrentDate.TotalHours;
        double affection = other is not null && world.Relationships.TryGetValue(new RelationshipKey(self.Id, other.Id), out var felt) ? felt.Affection : 0;
        double worst = MotiveFrom, sum = 0;
        var why = EngagementMotive.Cansaco;
        void Weigh(double value, EngagementMotive reason)
        {
            sum += value;
            if (value < worst) (worst, why) = (value, reason);
        }

        Weigh(rules.AffectionWeight * Centered(affection), EngagementMotive.PoucoAfeto);
        Weigh(rules.LoyaltyWeight * Centered(p.Loyalty) + rules.StabilityWeight * Centered(p.EmotionalStability)
            - rules.ImpulsivityWeight * Centered(p.Impulsivity), EngagementMotive.Temperamento);
        Weigh(-rules.AmbitionWeight * Centered(p.Ambition), EngagementMotive.Ambicao);
        Weigh(-rules.AgeWeight * Math.Clamp((self.AgeYears(world.CurrentDate) - rules.AgeFrom) / (double)rules.AgeSpanYears, 0, 1), EngagementMotive.Idade);
        if (self.PregnantUntil is not null) Weigh(-rules.PregnancyWeight, EngagementMotive.Gravidez);
        else if (other?.PregnantUntil is not null) Weigh(rules.PregnancyWeight, EngagementMotive.Gravidez);
        if (UnionSystem.IsPoor(world, self)) Weigh(-rules.PovertyWeight, EngagementMotive.Aperto);
        if (LivesWithParent(world, self)) Weigh(-rules.ParentsWeight, EngagementMotive.Familia);
        Weigh(-rules.HurtWeight * hurt / Full, EngagementMotive.Magoa);
        sum += rules.GriefWeight * PsycheMechanic.EmotionOf(world, self, Emotion.Grief, tick);
        sum += rules.SacredWeight * 2 * (rules.Of(self.Culture.Id).Sacred - 0.5);
        motive = why;

        // #115: onde a cidade aceita mal que um casal se desfaça, aceita mal que a promessa se desfaça
        double norm = Math.Clamp(CultureMechanic.CityFactor(world, m => m.Separation, self), MinNorm, MaxNorm);
        double months = world.FamilyRules.Unions.EngagementWaitMonths * DeterministicMath.Exp(sum) / norm;
        return Math.Clamp(months, rules.MinMonths, rules.MaxMonths) * world.Calendar.DaysPerMonth;
    }

    /// <summary>Até quando <paramref name="self"/> espera, se nada mudar: o resto da paciência, e nunca antes de passar pelos degraus que faltam e pelo prazo do
    /// ultimato. É o prazo da proposta que quem é conduzido vê (#955); cada revisão o refaz.</summary>
    internal static long EndOf(WorldState world, EngagementRules rules, Npc self, Npc other)
    {
        if (self.Engagement is not { } state) return world.CurrentDate.TotalHours;
        double left = DaysOf(world, rules, self, other, state.Hurt, out _) - state.WaitedDays;
        double notice = state.Stage == EngagementStage.Ultimatum
            ? rules.UltimatumDays - (world.CurrentDate.TotalHours - state.StageTick) / (double)world.Calendar.HoursPerDay
            : (EngagementStage.Ultimatum - state.Stage) * rules.ReviewDays + rules.UltimatumDays;
        long reviews = (long)Math.Ceiling(Math.Max(Math.Max(left, notice), 1) / rules.ReviewDays); // só desiste numa revisão
        return world.CurrentDate.TotalHours + reviews * rules.ReviewDays * world.Calendar.HoursPerDay + 1;
    }

    /// <summary>#955: quem é conduzido disse não a <paramref name="other"/>, que esperava: a mágoa fica, e a família dele estima menos quem rompeu.</summary>
    internal static void TurnedDown(WorldState world, TickContext ctx, EngagementRules rules, Npc driven, Npc other)
    {
        int waited = other.Engagement is { Over: false } wait && wait.With == driven.Id.Value ? wait.WaitedDays : 0;
        other.SetEngagement(new EngagementState(driven.Id.Value, waited, rules.HurtBlow, EngagementStage.WasLeft, ctx.CurrentTick));
        Resent(world, rules, driven, other);
    }

    private static void GiveUp(
        WorldState world, TickContext ctx, EngagementRules rules, Npc self, Npc other, EngagementState state, EngagementMotive motive)
    {
        long now = ctx.CurrentTick;
        ctx.LogEvent(WorldEventKind.CourtshipRejected,
            $"{CourtshipRejectionReason.SemResposta}|{self.Id.Value}|{other.Id.Value}|{motive}", sourceSystem: "CourtshipSystem");
        Log(ctx, self, other, EngagementStage.GaveUp, state.WaitedDays, motive);
        self.SetEngagement(state with { Stage = EngagementStage.GaveUp, StageTick = now, SeenTick = 0, Motive = motive });
        other.SetEngagement(new EngagementState(self.Id.Value, state.WaitedDays, rules.HurtBlow, EngagementStage.WasLeft, now, Motive: motive));
        Resent(world, rules, self, other);
    }

    /// <summary>Romper tem custo: a família de quem foi deixado confia menos e respeita menos quem rompeu, na medida em que a promessa é sagrada.</summary>
    private static void Resent(WorldState world, EngagementRules rules, Npc self, Npc other)
    {
        var custom = rules.Of(self.Culture.Id);
        double cost = custom.BreakCost * custom.Sacred;
        if (cost <= 0 || other.Household is not { } home || world.FindHousehold(home) is not { } house) return;
        foreach (var id in house.Members)
        {
            if (id == other.Id || id == self.Id || world.FindNpc(id) is not { IsAlive: true }) continue;
            if (!world.Relationships.TryGetValue(new RelationshipKey(id, self.Id), out var regard)) continue;
            regard.Shift(RelationshipAxis.Trust, -cost);
            regard.Shift(RelationshipAxis.Respect, -cost);
        }
    }

    private static void Log(TickContext ctx, Npc self, Npc other, EngagementStage stage, int days, EngagementMotive? motive = null) =>
        ctx.LogEvent(WorldEventKind.EngagementStrained, string.Create(CultureInfo.InvariantCulture,
            $"{self.Id.Value}|{other.Id.Value}|{stage}|{days}") + (motive is { } why ? $"|{why}" : ""), sourceSystem: "CourtshipSystem");

    /// <summary>Quem já foi magoado num noivado começa o outro com parte da mágoa.</summary>
    private static double OldHurt(EngagementRules rules, Npc self) => self.Engagement is { } past ? past.Hurt * rules.OldHurtShare : 0;

    private static EngagementStage StageAt(EngagementRules rules, double spent) =>
        spent >= rules.UltimatumAt ? EngagementStage.Ultimatum
        : spent >= rules.HurtAt ? EngagementStage.Hurt
        : spent >= rules.PressAt ? EngagementStage.Pressed
        : spent >= rules.AskAt ? EngagementStage.Asked : EngagementStage.Waiting;

    private static double Centered(double value) => (value - Half) / Half;

    private static bool LivesWithParent(WorldState world, Npc self) => self.Household is { } home
        && ((self.MotherId is { } m && world.FindNpc(m) is { IsAlive: true } mother && mother.Household == home)
            || (self.FatherId is { } f && world.FindNpc(f) is { IsAlive: true } father && father.Household == home));
}
