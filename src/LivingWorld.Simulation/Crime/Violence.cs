using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>Violência entre pessoas (AD-150): propensão, mágoa e briga. A briga fere (a saúde dinâmica do AD-134 cuida da
/// recuperação e do risco de morte depois), às vezes mata na hora, deixa mágoa em quem apanhou e chama a vingança dos
/// parentes. A briga daqui é fora de casa; a violência doméstica tem caminho próprio (<see cref="DomesticViolence"/>, AD-154).</summary>
internal static class Violence
{
    /// <summary>Propensão à violência (pessoa comum ≈ 1): agressividade do corpo (testosterona por idade e sexo, AD-139) na
    /// potência do cenário, vezes impulsividade e instabilidade emocional.</summary>
    public static double Propensity(WorldState world, ViolenceRules rules, Npc npc, long now)
    {
        double body = LivingWorld.Simulation.Population.Body.Endocrine.AggressionFactor(world, npc, now);
        double pow = 1.0;
        for (int i = 0; i < (int)rules.SexAgeExponent; i++) pow *= body;
        var p = PersonalityMechanic.AgainstPeers(world, npc); // a idade já está no corpo: aqui conta só a diferença para os da mesma idade
        return pow * (0.5 + p.Impulsivity / 100.0) * (1.5 - p.EmotionalStability / 100.0) * Nurture(world, npc, now);
    }

    /// <summary>#164: o que a vida fez com a propensão: a violência da casa em que cresceu (só no adulto) e a bebida de agora. 1 sem nenhuma das duas.</summary>
    internal static double Nurture(WorldState world, Npc npc, long now)
    {
        if (world.Crime is not { } ledger || (ledger.Upbringing is null && ledger.Drunk is null)) return 1.0;
        double factor = 1.0;
        if (world.CrimeRules!.AftermathOn is { LearnedGain: > 0 } after && ledger.MarkOf(npc.Id.Value) is var mark and > 0
            && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Child)
            factor *= 1 + after.LearnedGain * mark / 100.0;
        if (world.CrimeRules.DrinkOn is { } drink && CrimeLedger.Active(ledger.Drunk, npc.Id.Value, now)) factor *= 1 + drink.PropensityGain;
        return factor;
    }

    /// <summary>O maior <see cref="Nurture"/> possível hoje: o teto das chances do dia cresce com ele (1 sem marcas nem embriagados).</summary>
    internal static double NurtureCeiling(WorldState world)
    {
        if (world.Crime is not { } ledger) return 1.0;
        double factor = 1.0;
        if (ledger.Upbringing is not null && world.CrimeRules!.AftermathOn is { } after) factor *= 1 + after.LearnedGain;
        if (ledger.Drunk is not null && world.CrimeRules!.DrinkOn is { } drink) factor *= 1 + drink.PropensityGain;
        return factor;
    }

    /// <summary>#164: quem acabou de agredir é de quem a vizinhança foge por algumas horas.</summary>
    internal static void MarkAggressor(WorldState world, Npc aggressor, long now)
    {
        if (world.CrimeRules?.Danger is { Enabled: true } danger)
            world.Crime!.Aggressors = CrimeLedger.Until(world.Crime.Aggressors, aggressor.Id.Value, now + danger.AggressorHours);
    }

    /// <summary>O casal e quem mora junto: não brigam na rua; a agressão entre eles é a doméstica (AD-154).</summary>
    public static bool Domestic(Npc a, Npc b) =>
        a.Spouse == b.Id || b.Spouse == a.Id || (a.Household is { } home && b.Household == home);

    public static int Intensity(ViolenceRules rules, Grudge grudge, long now, int hoursPerDay)
    {
        double days = Math.Max(0, now - grudge.Tick) / (double)hoursPerDay;
        return (int)(grudge.Intensity * DeterministicMath.Exp(-0.6931471805599453 * days / rules.GrudgeHalfLifeDays));
    }

    /// <summary>Soma mágoa (a mais forte vence; reforço soma até 100). Teto de mágoas: a mais fraca sai.</summary>
    public static void AddGrudge(WorldState world, long holder, long target, string motive, int intensity, long now)
    {
        if (!world.CrimeOn || holder == target || holder < 0 || target < 0) return;
        var rules = world.CrimeRules!.Violence;
        var ledger = world.Crime!;
        int hpd = world.Calendar.HoursPerDay;
        if (ledger.GrudgeOf(holder, target) is { } had)
        {
            int current = Intensity(rules, had, now, hpd);
            had.Intensity = Math.Min(100, Math.Max(current, intensity) + Math.Min(current, intensity) / 2);
            had.Tick = now;
            if (intensity >= current) had.Motive = motive;
            return;
        }
        ledger.InsertGrudge(new Grudge { Holder = holder, Target = target, Motive = motive, Intensity = Math.Clamp(intensity, 0, 100), Tick = now });
        if (ledger.Grudges.Count <= rules.MaxGrudges) return;
        int weakest = 0, weakestValue = int.MaxValue;
        for (int i = 0; i < ledger.Grudges.Count; i++)
        {
            int v = Intensity(rules, ledger.Grudges[i], now, hpd);
            if (v < weakestValue) { weakest = i; weakestValue = v; }
        }
        ledger.Grudges.RemoveAt(weakest);
    }

    /// <summary>#1504: quem assalta quer o dinheiro e a rua livre: de força fora do comum, empurra com a força de gente em vez de matar. Só o cruel (altruísmo no chão e
    /// impulso no alto) bate com tudo, e todos batem com tudo em quem também é forte demais. Quem leva vida dupla de vigilante já chega de guarda alta: só passa a parte que um bloqueio
    /// deixa, a não ser que já tenha bloqueado este golpe; quem joga levanta a própria guarda. Devolve quanto da força entra no golpe; 1 para quem não tem poder contra quem não espera briga.</summary>
    internal static double Held(WorldState world, Npc robber, Npc? against = null, bool blocked = false)
    {
        double guard = against is { ControllerId: null } && !blocked && world.DoubleLifeOf(against.Id.Value) is { Side: LivingWorld.Simulation.Players.HiddenLife.Vigilant }
            ? Math.Clamp(world.Players.BlockPasses / Math.Max(0.1, LivingWorld.Simulation.Players.PlayerCombat.Capacity(world, against)), 0.1, 0.9) : 1;
        if (against is not null && LivingWorld.Simulation.Extraordinary.Mechanics.AttributeMechanic.StrengthMultiplier(world, against) > EvenMatch) return guard;
        double strong = LivingWorld.Simulation.Extraordinary.Mechanics.AttributeMechanic.StrengthMultiplier(world, robber);
        double cruel = Math.Clamp((robber.Personality.Impulsivity - robber.Personality.Altruism - 60) / 40.0, 0, 1);
        return guard * (strong <= 1 ? 1 : (1 + (strong - 1) * cruel) / strong);
    }

    private const double EvenMatch = 1.5; // um cinto ou um treino não fazem de ninguém um par para quem dobra aço

    /// <summary>Uma agressão: dano pela força relativa (músculo), golpe mortal raro, ferimento ou morte, mágoa em quem apanhou,
    /// vingança dos parentes e o caso para a justiça.</summary>
    /// <summary>#234: devolve o dano dado e se matou. <paramref name="damageFactor"/> (1 = o golpe inteiro) é o que a guarda de quem
    /// apanha deixa passar (bloqueio); <paramref name="defense"/> é o revide ou a ajuda a quem apanhou: fere pelo mesmo caminho, mas
    /// não abre caso na justiça (o crime foi o primeiro golpe).</summary>
    public static (int Harm, bool Lethal) Fight(WorldState world, TickContext ctx, Npc aggressor, Npc victim, string motive, WorldRng rng,
        double damageFactor = 1.0, bool defense = false, bool victimKnows = false, double held = 1.0)
    {
        if (!aggressor.IsAlive || !victim.IsAlive || aggressor.Id == victim.Id) return (0, false);
        var rules = world.CrimeRules!.Violence;
        double strength = Math.Clamp((aggressor.MuscleMass + 5) / Math.Max(5.0, victim.MuscleMass + 5), 0.4, 2.5);
        double spread = 1 + rules.HarmSpread * (2 * rng.NextDouble() - 1);
        // ADR-0073: a força e a resistência que um poder (ou a forma) dá valem no golpe; sem poder, as duas são 1
        double passes = LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.Passes(world, victim, LivingWorld.Simulation.Extraordinary.Mechanics.ResistMechanic.Impact);
        double gift = LivingWorld.Simulation.Extraordinary.Mechanics.AttributeMechanic.StrengthMultiplier(world, aggressor);
        strength *= gift * passes * held;
        int harm = passes <= 0 ? 0 : Math.Max(1, (int)Math.Round(rules.HarmMean * strength * damageFactor * spread));
        if (gift > 1.5 && harm > rules.HarmMean && LivingWorld.Simulation.Players.Mercy.Measured(world, aggressor, victim, harm, rules.HarmMean) is var measured && measured < harm)
            (harm, strength) = (measured, strength / gift); // #1426: quem conhece a própria força mede o golpe, se não quer matar
        bool vowed = LivingWorld.Simulation.Players.Mercy.Vowed(world, aggressor); // #1426: quem prometeu não matar segura o braço
        if (vowed) harm = LivingWorld.Simulation.Players.Mercy.Checked(world, aggressor, victim, harm);
        // o golpe que deixaria a saúde no piso de "perigo observável" (≤ 1) mata: ferido vivo nunca fica ali, onde quem está
        // perto foge sem parar (AD-150: a vila fugia de um ferido até morrer de sede com água em casa)
        bool lethal = (rng.NextDouble() < rules.LethalChance * strength || victim.Health - harm <= AliveNpcIndex.EndangeredHealth) && !vowed;
        Wound(world, ctx, aggressor, victim, motive, harm, lethal, rng, defense, victimKnows);
        if (world.Players.Impact is not null) // #1191: o golpe também empurra
            LivingWorld.Simulation.Players.Impacts.Struck(world, ctx, aggressor, victim, harm, LivingWorld.Simulation.Players.Impacts.Blow,
                defense || LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.Started(victim, aggressor, world.CurrentDate.TotalMilliseconds), bare: true);
        if (!lethal && world.Players.CombatOn && aggressor.ControllerId is null && LivingWorld.Simulation.Players.Aftershock.Applies(world, victim)) // #1460: quem apanha de um morador reage como quem apanha do jogador
        {
            LivingWorld.Simulation.Players.PlayerCombat.NoteIncoming(victim, damageFactor < 1 ? CombatOutcome.Blocked : CombatOutcome.Hit, harm, aggressor.Id.Value, world.CurrentDate.TotalMilliseconds); // o abalo mede-se pela dor
            LivingWorld.Simulation.Players.PlayerCombat.React(world, ctx, victim, aggressor, world.CurrentDate.TotalMilliseconds, answers: !defense);
        }
        else if (!lethal && world.Players.CombatOn && world.FineTime && aggressor.ControllerId is null && victim.ControllerId is not null) // #1426: o corpo do jogador também sente o golpe do morador
            LivingWorld.Simulation.Players.PlayerCombat.NoteIncoming(victim, damageFactor < 1 ? CombatOutcome.Blocked : CombatOutcome.Hit, harm, aggressor.Id.Value, world.CurrentDate.TotalMilliseconds);
        return (harm, lethal);
    }

    /// <summary>#1452: a agressão que ele já responde e que não parou de ferir: o caso que este uso abriu fica mais grave. Falso = não há caso
    /// dele (um soco de há pouco é outra agressão).</summary>
    /// <param name="firstCase">O primeiro número de caso que o uso poderia abrir.</param>
    internal static bool Goes(WorldState world, Npc aggressor, Npc victim, int harm, long? firstCase)
    {
        var known = world.Crime!.Cases.FindLast(c => c.Id >= firstCase && c.Kind == CrimeKind.Assault && c.Offender == aggressor.Id.Value && c.Victim == victim.Id.Value);
        if (known is null) return false;
        known.Value += harm;
        foreach (var knower in known.Knowers) knower.Value += harm;
        return true;
    }

    /// <summary>O ferimento já medido (pela briga ou por um poder, ADR-0073) e as consequências dele: caso, mágoa, vingança, morte.</summary>
    internal static void Wound(WorldState world, TickContext ctx, Npc aggressor, Npc victim, string motive, int harm, bool lethal, WorldRng rng,
        bool defense, bool victimKnows = false)
    {
        var rules = world.CrimeRules!.Violence;
        long now = ctx.CurrentTick;
        LivingWorld.Simulation.Players.PlayerStance.Fought(world, aggressor, world.CurrentDate.TotalMilliseconds); // #958: a defesa também é luta
        LivingWorld.Simulation.Players.PlayerStance.Fought(world, victim, world.CurrentDate.TotalMilliseconds);
        if (!defense) defense = LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.NoteAttack(world, aggressor, victim, world.CurrentDate.TotalMilliseconds); // ADR-0073
        var where = victim.CurrentLocation;
        if (!defense) MarkAggressor(world, aggressor, now);
        var outcome = defense
            ? new CrimeOutcome(-1, 0, -1)
            : Justice.OnCrime(world, ctx, lethal ? CrimeKind.Homicide : CrimeKind.Assault, aggressor, victim,
                victim.Id.Value, where, harm, "corpo", motive, caught: false, rng, victimKnows);
        ctx.LogEvent(WorldEventKind.Assault,
            $"{aggressor.Id.Value}|{victim.Id.Value}|{motive}|{harm}|{(lethal ? "morto" : "ferido")}|{outcome.Seers}|{outcome.CaseId}",
            Theft.SourceName);

        if (!defense && world.FineTime && world.Players.CombatOn) LivingWorld.Simulation.Players.Aftershock.Seen(world, ctx, aggressor, victim, harm, lethal); // #1460: antes da morte, enquanto ele ainda está ali
        LivingWorld.Simulation.Favors.FavorBook.Struck(world, ctx, aggressor.Id.Value, victim.Id.Value); // #1444: alguém pediu esta vingança

        // quem bateu desabafou: a mágoa dele cai à metade
        if (world.Crime!.GrudgeOf(aggressor.Id.Value, victim.Id.Value) is { } vented)
        {
            vented.Intensity = Intensity(rules, vented, now, world.Calendar.HoursPerDay) / 2;
            vented.Tick = now;
        }

        if (lethal)
        {
            NpcDeath.Apply(world, ctx, victim, WorldEventKind.Homicide, motive == Objects.CarCrash.Motive ? motive : "", killer: aggressor.Id); // #1433
            foreach (var kin in KinOf(world, victim))
                DeathNews.KinMurdered(world, kin, victim, LivingWorld.Simulation.Players.DoubleLife.Fools(world, kin, aggressor) ? -1 : aggressor.Id.Value, rules.KinKilledGrudge, now, where); // #144: ao saber; #1369: do mascarado não se sabe quem é
            return;
        }

        victim.SetHealth(victim.Health - harm);
        LivingWorld.Simulation.Extraordinary.Study.StudyCurses.Bitten(world, ctx, aggressor, victim); // #1371
        bool fooled = LivingWorld.Simulation.Players.DoubleLife.Fools(world, victim, aggressor); // #1369: apanhou do mascarado, e não sabe de quem guardar mágoa
        if (world.NeedsRules.Psyche.Enabled) PsycheMechanic.Experience(world, victim, LifeEventKind.Violence, fooled ? -1 : aggressor.Id.Value, now, place: where);
        if (!fooled)
        {
            var bond = world.GetOrCreateRelationship(new RelationshipKey(victim.Id, aggressor.Id), now);
            bond.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
            bond.MarkContact(now);
            AddGrudge(world, victim.Id.Value, aggressor.Id.Value, "agressao", rules.AssaultGrudge, now);
            if (harm >= 2 * rules.HarmMean)
                foreach (var kin in KinOf(world, victim).Where(k => !LivingWorld.Simulation.Players.DoubleLife.Fools(world, k, aggressor)))
                    AddGrudge(world, kin.Id.Value, aggressor.Id.Value, "vinganca", rules.KinWoundedGrudge, now);
        }

        LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.Wounded(world, ctx, victim);
        if (!defense) LivingWorld.Simulation.Extraordinary.Realtime.PowerConduct.OnWounded(world, ctx, aggressor, victim);
    }

    /// <summary>Se <paramref name="other"/>, vivo, está entre os <see cref="KinOf"/> de <paramref name="npc"/>, sem montar a lista.</summary>
    internal static bool IsKin(Npc npc, Npc other) =>
        other.IsAlive && other.Id != npc.Id
        && (npc.Spouse == other.Id || npc.MotherId == other.Id || npc.FatherId == other.Id || other.MotherId == npc.Id || other.FatherId == npc.Id
            || (npc.MotherId is { } mother && other.MotherId == mother) || (npc.FatherId is { } father && other.FatherId == father));

    /// <summary>Parentes vivos próximos (cônjuge, pais, filhos, irmãos), em ordem de id. Uma passada pelos vivos: só em briga.</summary>
    public static List<Npc> KinOf(WorldState world, Npc npc)
    {
        var kin = new SortedDictionary<long, Npc>();
        void Add(Npc? who) { if (who is { IsAlive: true } && who.Id != npc.Id) kin[who.Id.Value] = who; }
        if (npc.Spouse is { } s) Add(world.FindNpc(s));
        if (npc.MotherId is { } m) Add(world.FindNpc(m));
        if (npc.FatherId is { } f) Add(world.FindNpc(f));
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.MotherId == npc.Id || other.FatherId == npc.Id
                || (npc.MotherId is { } om && other.MotherId == om) || (npc.FatherId is { } of && other.FatherId == of))
                Add(other);
        return [.. kin.Values];
    }
}
