using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>Os degraus da pena (#165), do mais leve ao mais grave.</summary>
internal enum SentenceDegree
{
    Restitution = 0,
    Labour = 1,
    Jail = 2,
    Flogging = 3,
    Banishment = 4,
    Execution = 5,
}

/// <summary>A corte presidida por uma pessoa (#165): quem julga, o que os laços dela pesam, a pena que cresce com o dano e a reincidência e
/// cai com a fome, a apelação ao seguinte na ordem, o perdão, e o dia da cadeia, da fiança, do asilo e dos foras da lei.</summary>
internal static class CourtSession
{
    // --- quem julga ---

    /// <summary>Quem preside a corte da cidade: por toda a vida; vaga, a regra do cenário escolhe. Nulo se não há adulto que sirva.</summary>
    internal static Npc? JudgeOf(WorldState world, TickContext ctx, CityId city)
    {
        var court = (world.Crime!.Court ??= new CourtLedger()).EnsureCity(city.Value);
        long now = ctx.CurrentTick;
        var before = court.Judge >= 0 ? world.FindNpc(new NpcId(court.Judge)) : null;
        if (before is not null && Sits(world, city, before, now)) return before;
        var choice = Choice(world);
        Npc? next = null;
        string how = choice switch { JudgeChoice.Richest => "riqueza", JudgeChoice.Eldest => "idade", _ => "respeito" };
        if (choice == JudgeChoice.Richest && before is not null)
        {
            next = EstateSystem.HeirsOf(world, before).FirstOrDefault(h => Sits(world, city, h, now)); // o senhorio passa ao herdeiro
            if (next is not null) how = "heranca";
        }
        next ??= Ranked(world, city, choice, now).FirstOrDefault();
        court.Judge = next?.Id.Value ?? -1;
        if (next is not null) ctx.LogEvent(WorldEventKind.OfficeTaken, $"{next.Id.Value}|{city.Value}|juiz|{how}", Theft.SourceName);
        return next;
    }

    /// <summary>Quem julga este caso: o juiz da cidade, ou o seguinte na ordem quando ele é parte (ou já julgou, na apelação).</summary>
    private static Npc? JudgeFor(WorldState world, TickContext ctx, CityId city, CrimeCase crime, long except = -1)
    {
        bool Party(Npc n) => n.Id.Value == crime.Accused || n.Id.Value == crime.Victim || n.Id.Value == crime.ReportedBy || n.Id.Value == except
            || !RefusedBirths.MayHear(world, crime.Kind, n); // #1436: destes casos só julga adulto, e nunca por quem joga
        if (JudgeOf(world, ctx, city) is { } judge && !Party(judge)) return judge;
        return Ranked(world, city, Choice(world), ctx.CurrentTick).FirstOrDefault(n => !Party(n));
    }

    private static JudgeChoice Choice(WorldState world) => world.CrimeRules!.CourtOn!.Judge is var chosen && chosen != JudgeChoice.ByAuthority ? chosen
        : world.CrimeRules.Justice.Authority == JusticeAuthority.Lord ? JudgeChoice.Richest : JudgeChoice.MostRespected;

    private static bool Sits(WorldState world, CityId city, Npc npc, long now) =>
        npc.IsAlive && npc.City == city && !world.Crime!.Holds(npc.Id.Value)
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Child
        && Justice.InfamyOf(world, npc.Id.Value, now).All < 30;

    private static IEnumerable<Npc> Ranked(WorldState world, CityId city, JudgeChoice choice, long now)
    {
        var fit = new List<Npc>();
        foreach (var npc in world.AliveNpcIndex.Alive) if (Sits(world, city, npc, now)) fit.Add(npc);
        double Rank(Npc n) => choice switch
        {
            JudgeChoice.Richest => n.Wallet.Amount,
            JudgeChoice.Eldest => 0,
            _ => Honor.RegardOf(world, n, now),
        };
        return fit.Select(n => (Npc: n, Rank: Rank(n))).OrderByDescending(x => x.Rank)
            .ThenBy(x => x.Npc.BirthDate.TotalHours).ThenBy(x => x.Npc.Id.Value).Select(x => x.Npc);
    }

    /// <summary>O que o juiz sente, somado à chance de condenar: parente e afeto livram, parente da vítima e mágoa apertam, a fama violenta
    /// do acusado mete medo. Zero com <see cref="CourtRules.Partiality"/> zero.</summary>
    internal static double Bias(WorldState world, Npc? judge, Npc accused, long victim, long now)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (rules.Partiality <= 0 || judge is null) return 0;
        double bias = 0;
        var kin = Violence.KinOf(world, judge);
        if (kin.Exists(k => k.Id == accused.Id)) bias -= rules.KinBias;
        if (kin.Exists(k => k.Id.Value == victim)) bias += rules.KinBias;
        bias -= rules.AffectionBias * Affection(world, judge, accused);
        if (world.Crime!.GrudgeOf(judge.Id.Value, accused.Id.Value) is { } grudge)
            bias += rules.GrudgeBias * Violence.Intensity(world.CrimeRules.Violence, grudge, now, world.Calendar.HoursPerDay) / 100.0;
        bias -= rules.FearBias * Justice.InfamyOf(world, accused.Id.Value, now).Violent / 100.0;
        return rules.Partiality * bias;
    }

    /// <summary>O afeto do juiz pelo acusado acima do de um conhecido (0..1).</summary>
    private static double Affection(WorldState world, Npc? judge, Npc accused) =>
        judge is not null && world.Relationships.TryGetValue(new RelationshipKey(judge.Id, accused.Id), out var bond) ? Math.Clamp((bond.Affection - 50) / 50.0, 0, 1) : 0;

    // --- da denúncia à corte ---

    private static bool HungerTheft(CrimeCase crime) => crime.Kind == CrimeKind.Theft && crime.Motive == "fome";

    /// <summary>O denunciado de crime grave (ou reincidente) é preso se foi pego, se a guarda o alcança ou se os vizinhos o seguram; quem
    /// furtou por fome espera solto. Depois a família pode pagar a fiança. Devolve se foi preso (e então não foge).</summary>
    public static bool OnReported(WorldState world, TickContext ctx, CrimeCase crime, Npc accused, WorldRng rng)
    {
        var rules = world.CrimeRules!.CourtOn!;
        bool grave = crime.Kind is CrimeKind.Homicide or CrimeKind.Kidnapping or CrimeKind.SexualAssault or CrimeKind.Infanticide
            || (Justice.IsProperty(crime.Kind) && crime.Value >= world.CrimeRules.Justice.GraveTheftValue)
            || (world.Crime!.RecordOf(accused.Id.Value)?.Convictions ?? 0) >= 2;
        if (!grave || HungerTheft(crime) || world.Crime!.Holds(accused.Id.Value)
            || world.LifeStageRules.LifeStageOf(accused.AgeYears(world.CurrentDate)) == LifeStage.Child) return false;
        string how = "flagrante";
        if (!crime.Caught)
        {
            double guard = CityWatch.ArrestChance(world, accused.City), crowd = crime.Witnesses >= 2 ? rules.CrowdArrestChance : 0;
            double roll = rng.NextDouble();
            if (roll < guard) how = "guarda";
            else if (roll < guard + (1 - guard) * crowd) how = "vizinhos";
            else return false;
        }
        if (!CourtCustody.Arrest(world, ctx, accused, crime.Id, Justice.KindName(crime.Kind), how)) return false;
        CourtCustody.TryBail(world, ctx, accused, crime, rng);
        return true;
    }

    /// <summary>Quem foge da corte entra no asilo que o cenário declara, se a cidade tem um. Falso: foge da vila, como antes.</summary>
    public static bool TryAsylum(WorldState world, TickContext ctx, Npc accused, CrimeCase crime)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (rules.AsylumLocationTypeId is not { } type) return false;
        Workplace? refuge = null;
        foreach (var place in world.Workplaces)
            if (place.City == accused.City && place.LocationType.Id == type && (refuge is null || place.Id.Value < refuge.Id.Value)) refuge = place;
        if (refuge is null) return false;
        long now = ctx.CurrentTick;
        CourtCustody.Put(world, accused, CustodyKind.Asylum, crime.Id, refuge.Location, now + (long)rules.AsylumDays * world.Calendar.HoursPerDay, now);
        LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, accused); // #201
        ctx.LogEvent(WorldEventKind.AsylumTaken, $"{accused.Id.Value}|{crime.Id}|{Justice.KindName(crime.Kind)}", Theft.SourceName);
        return true;
    }

    // --- o julgamento ---

    /// <summary>O que o crime custa em moeda ao condenado: devolver e a multa (quem furtou por fome só devolve).</summary>
    internal static long Owed(WorldState world, CrimeCase crime)
    {
        var rules = world.CrimeRules!.Justice;
        return crime.Kind switch
        {
            CrimeKind.Theft or CrimeKind.Damage => HungerTheft(crime) ? crime.Value : crime.Value + (long)(rules.FineMultiple * crime.Value),
            CrimeKind.SexualAssault => world.CrimeRules.SexualViolence!.Fine,
            CrimeKind.Assault or CrimeKind.DomesticAssault => rules.AssaultFine,
            CrimeKind.EndedPregnancy => world.CrimeRules.RefusedBirth?.EndingFine ?? 0, // #1436
            _ => 0,
        };
    }

    /// <summary>O rigor de quem julga: o costume da cidade vezes o temperamento (o altruísta é brando), menos para quem ele estima.</summary>
    internal static double Rigour(WorldState world, CityCourt court, Npc? judge, Npc accused) =>
        court.Custom * Temper(judge) * (1 - 0.3 * world.CrimeRules!.CourtOn!.Partiality * Affection(world, judge, accused));

    private static double Temper(Npc? judge) => judge is null ? 1.0 : 1.2 - 0.4 * judge.Personality.Altruism / 100.0;

    /// <summary>A gravidade do caso: o dano (0..2), mais a reincidência, menos a fome, vezes o rigor.</summary>
    internal static double Gravity(WorldState world, CrimeCase crime, int priors, double rigour)
    {
        var rules = world.CrimeRules!.CourtOn!;
        double damage = crime.Kind switch
        {
            CrimeKind.Theft or CrimeKind.Damage => crime.Value / (double)Math.Max(1, world.CrimeRules.Justice.GraveTheftValue),
            CrimeKind.Assault or CrimeKind.DomesticAssault => 0.5 + crime.Value / (2.0 * Math.Max(1, world.CrimeRules.Violence.HarmMean)),
            CrimeKind.EndedPregnancy => 0.5, // #1436: como a agressão sem ferimento
            _ => 2.0,
        };
        return Math.Max(0, Math.Min(2.0, damage) + rules.PriorWeight * priors - (HungerTheft(crime) ? rules.HungerMitigation : 0)) * rigour;
    }

    /// <summary>O degrau da pena pela gravidade. O banimento só para o ladrão grave já condenado tantas vezes; quem furtou por fome
    /// nunca passa do trabalho: preso, deixaria sem comida a casa que ele alimenta, e na quebra de safra isso mata as crianças dela.</summary>
    internal static SentenceDegree DegreeOf(WorldState world, CrimeCase crime, int priors, double gravity)
    {
        var rules = world.CrimeRules!.CourtOn!;
        var degree = gravity >= rules.BanishFrom ? SentenceDegree.Banishment : gravity >= rules.FlogFrom ? SentenceDegree.Flogging
            : gravity >= rules.JailFrom ? SentenceDegree.Jail : gravity >= rules.LabourFrom ? SentenceDegree.Labour : SentenceDegree.Restitution;
        if (HungerTheft(crime) && degree > SentenceDegree.Labour) return SentenceDegree.Labour;
        if (degree == SentenceDegree.Banishment && !(Justice.IsProperty(crime.Kind) && priors >= rules.BanishAfterConvictions
            && crime.Value >= world.CrimeRules.Justice.GraveTheftValue)) return SentenceDegree.Flogging;
        return degree;
    }

    /// <summary>A pena da condenação: a que a regra diz ou, se a época não a tem, a mais próxima que ela tem (#1023).</summary>
    internal static SentenceDegree Decide(WorldState world, CrimeCase crime, int priors, double gravity, WorldRng rng)
    {
        var degree = Usual(world, crime, priors, gravity, rng);
        return world.CrimeRules!.CourtOn!.Penalties is { } epoch ? (SentenceDegree)epoch.Nearest((int)degree) : degree;
    }

    /// <summary>#1023: a fração de cada pena que a época dá a este crime, ou nulo.</summary>
    private static GravePenalty? GraveOf(WorldState world, CrimeKind kind) =>
        world.CrimeRules!.CourtOn!.Penalties?.Gravest is { } gravest && gravest.TryGetValue(Justice.KindName(kind), out var share) ? share : null;

    private static SentenceDegree Usual(WorldState world, CrimeCase crime, int priors, double gravity, WorldRng rng)
    {
        var crimes = world.CrimeRules!;
        if (crime.Kind == CrimeKind.Homicide && crime.Motive == Objects.CarCrash.Motive) return SentenceDegree.Jail; // #1433: matou sem querer, ao volante
        if (GraveOf(world, crime.Kind) is { } grave)
        {
            double at = rng.NextDouble();
            return at < grave.Execution ? SentenceDegree.Execution
                : at < grave.Execution + grave.Banishment || crime.Kind == CrimeKind.SexualAssault && crime.Good == "crianca" && crimes.CourtOn!.Penalties!.Has((int)SentenceDegree.Banishment)
                    ? SentenceDegree.Banishment : SentenceDegree.Jail;
        }

        switch (crime.Kind)
        {
            case CrimeKind.Homicide:
                return rng.NextDouble() < crimes.Justice.ExecutionShare ? SentenceDegree.Execution : SentenceDegree.Banishment;
            case CrimeKind.Kidnapping:
                return rng.NextDouble() < crimes.Kidnapping!.ExecutionShare ? SentenceDegree.Execution : SentenceDegree.Banishment;
            case CrimeKind.Infanticide when crimes.RefusedBirth is { } refused: // #1436
                double fate = rng.NextDouble();
                if (fate < refused.ExecutionShare) return SentenceDegree.Execution;
                if (fate < refused.ExecutionShare + refused.BanishShare) return SentenceDegree.Banishment;
                return SentenceDegree.Jail;
            case CrimeKind.SexualAssault:
                double roll = rng.NextDouble();
                if (roll < crimes.SexualViolence!.ExecutionShare) return SentenceDegree.Execution;
                if (roll < crimes.SexualViolence.ExecutionShare + crimes.SexualViolence.BanishShare || crime.Good == "crianca") return SentenceDegree.Banishment;
                break;
        }
        return DegreeOf(world, crime, priors, gravity);
    }

    private static string Name(SentenceDegree degree) => degree switch
    {
        SentenceDegree.Restitution => "reposicao",
        SentenceDegree.Labour => "trabalho",
        SentenceDegree.Jail => "cadeia",
        SentenceDegree.Flogging => "acoite",
        SentenceDegree.Banishment => "banimento",
        _ => "forca",
    };

    /// <summary>O julgamento de um caso denunciado, no dia da corte. Quem está em asilo não é julgado; quem saiu sob fiança pode fugir.</summary>
    public static void Try(WorldState world, TickContext ctx, CrimeCase crime, WorldRng rng)
    {
        var rules = world.CrimeRules!.CourtOn!;
        long now = ctx.CurrentTick;
        if (world.FindNpc(new NpcId(crime.Accused)) is not { IsAlive: true } accused)
        {
            if (JailBreak.Waits(world, world.FindNpc(new NpcId(crime.Accused))) || JailBreak.Skipped(world, crime, now)) return; // #1247
            crime.Closed = true;
            if (world.Crime!.Court is not null) CourtCustody.SettleBond(world, crime.Accused, crime.Id, forfeited: false);
            return;
        }
        var city = new CityId(crime.City);
        var judge = JudgeFor(world, ctx, city, crime); // nulo: todos os adultos são parte no caso; julga a assembleia, sem quem a presida
        var ledger = world.Crime!.Court!;
        var held = ledger.CustodyOf(accused.Id.Value);
        if (held is { Kind: CustodyKind.Asylum }) return;
        if (held is null && ledger.Bonds.Exists(b => b.Npc == accused.Id.Value && b.CaseId == crime.Id) && rng.NextDouble() < rules.BailFleeChance)
        {
            crime.Closed = true;
            CourtCustody.SettleBond(world, accused.Id.Value, crime.Id, forfeited: true);
            Justice.Banish(world, ctx, accused, crime, "fuga");
            return;
        }

        crime.Closed = true;
        double evidence = Justice.Evidence(world, accused, crime, now);
        bool guilty = rng.NextDouble() < Math.Clamp(evidence + Bias(world, judge, accused, crime.Victim, now), 0, 1);
        int priors = world.Crime.RecordOf(accused.Id.Value)?.Convictions ?? 0;
        var court = ledger.EnsureCity(crime.City);
        double gravity = Gravity(world, crime, priors, Rigour(world, court, judge, accused));
        var degree = SentenceDegree.Restitution;
        string via = "";
        if (guilty)
        {
            degree = Decide(world, crime, priors, gravity, rng);
            if (degree >= SentenceDegree.Jail && CanAppeal(crime) && (crime.Appeal == true || rng.NextDouble() < rules.AppealChance)
                && JudgeFor(world, ctx, city, crime, except: judge?.Id.Value ?? -1) is { } second)
            {
                via = "apelacao";
                guilty = rng.NextDouble() < Math.Clamp(evidence + Bias(world, second, accused, crime.Victim, now), 0, 1);
            }
        }

        string punishment = "nenhuma";
        long paid = 0, relief = 0;
        if (guilty)
        {
            court.Custom = Math.Clamp(court.Custom + rules.CustomPull * (Temper(judge) - court.Custom), 0.7, 1.3); // o precedente
            if (degree >= SentenceDegree.Flogging) degree = Pardon(world, ctx, judge, accused, crime, degree, rules.PardonBase, rng);
            Justice.Mark(world, accused, crime, now, degree switch { SentenceDegree.Restitution => 0.5, SentenceDegree.Labour => 0.75, _ => 1.0 });
            if (degree < SentenceDegree.Banishment) (paid, relief) = Settle(world, accused, crime, degree, now);
            punishment = Name(degree);
        }
        else Violence.AddGrudge(world, accused.Id.Value, crime.ReportedBy, "denuncia", world.CrimeRules.Violence.DenunciationGrudge / 2, now);

        ctx.LogEvent(WorldEventKind.Verdict,
            $"{accused.Id.Value}|{crime.Victim}|{crime.Id}|{Justice.KindName(crime.Kind)}|{(guilty ? "culpado" : "inocentado")}|{punishment}|{paid}|"
                + $"{(accused.Id.Value == crime.Offender ? 1 : 0)}|{judge?.Id.Value ?? -1}|{via}|{relief}", Theft.SourceName);
        if (held is not null) CourtCustody.Release(world, ctx, held, guilty ? "sentenca" : "inocentado", silent: guilty, onward: guilty && degree == SentenceDegree.Jail);
        CourtCustody.SettleBond(world, accused.Id.Value, crime.Id, forfeited: false);
        if (!guilty) return;
        switch (degree)
        {
            case SentenceDegree.Jail: Jail(world, ctx, accused, crime, gravity, held); break;
            case SentenceDegree.Flogging: // nunca abaixo do piso de perigo, de onde a vizinhança fugiria
                accused.SetHealth(Math.Max(Math.Min(accused.Health, AliveNpcIndex.EndangeredHealth + 1), accused.Health - world.CrimeRules.Justice.CorporalHarm));
                break;
            case SentenceDegree.Banishment: Justice.Banish(world, ctx, accused, crime, "sentenca"); return;
            case SentenceDegree.Execution: NpcDeath.Apply(world, ctx, accused, WorldEventKind.Executed); return;
        }
        JailBreak.Owed(world, ctx, accused, crime, held); // #1247
    }

    /// <summary>Só a prova fraca se discute de novo: até uma testemunha e sem flagrante.</summary>
    internal static bool CanAppeal(CrimeCase crime) => crime.Witnesses <= 1 && !crime.Caught;

    internal static void Jail(WorldState world, TickContext ctx, Npc npc, CrimeCase crime, double gravity, Custody? from = null)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (world.FindActiveCity(npc.City) is not { } city)
        {
            if (from is not null) PrisonVisits.GiveBackFood(world, from);
            return;
        }
        double share = crime.Kind is CrimeKind.Homicide or CrimeKind.Kidnapping or CrimeKind.SexualAssault or CrimeKind.Infanticide ? 1
            : Math.Clamp((gravity - rules.JailFrom) / Math.Max(0.01, rules.FlogFrom - rules.JailFrom), 0, 1);
        int days = GraveOf(world, crime.Kind) is { JailDays: > 0 } grave ? grave.JailDays
            : rules.Penalties?.DaysFor(crime.Kind is CrimeKind.Homicide or CrimeKind.Kidnapping or CrimeKind.SexualAssault or CrimeKind.Infanticide ? Math.Max(gravity, rules.BanishFrom) : gravity)
                ?? rules.JailDaysMin + (int)Math.Round((rules.JailDaysMax - rules.JailDaysMin) * share);
        CourtCustody.Put(world, npc, CustodyKind.Sentence, crime.Id, city.Location, ctx.CurrentTick + (long)days * world.Calendar.HoursPerDay, ctx.CurrentTick, from);
        LeavesBehind(world, ctx, npc);
    }

    /// <summary>O que a cela tira do condenado: a criança que cuidava, a carreira e o emprego.</summary>
    internal static void LeavesBehind(WorldState world, TickContext ctx, Npc npc)
    {
        LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, npc); // #201
        LivingWorld.Simulation.Careers.CareerWork.Jailed(world, ctx, npc);
        if (npc.Employer is not { } employer) return;
        world.FindWorkplace(employer)?.Fire(npc.Id); // o patrão não espera
        npc.Fire();
        ctx.LogEvent(WorldEventKind.Fired, $"{npc.Id.Value}|{employer.Value}", sourceSystem: "EmploymentSystem");
    }

    /// <summary>Restituição e multa: o que o condenado tem paga agora; o resto (e os dias de trabalho da pena) vira dívida. A casa de quem
    /// furtou por fome recebe comida comprada pela cidade, para não precisar furtar de novo.</summary>
    private static (long Paid, long Relief) Settle(WorldState world, Npc convict, CrimeCase crime, SentenceDegree degree, long now)
    {
        var rules = world.CrimeRules!.CourtOn!;
        long owed = Owed(world, crime);
        long toVictim = Justice.IsProperty(crime.Kind) ? Math.Min(owed, crime.Value) : owed;
        var city = world.FindCity(new CityId(crime.City));
        bool victimLives = world.FindNpc(new NpcId(crime.Victim)) is { IsAlive: true };
        long paid = Math.Min(city is not null ? owed : victimLives ? toVictim : 0, convict.Wallet.Amount); // sem cidade não há caixa para a multa
        if (paid > 0 && convict.TryDebitWallet(new Money(paid)).IsSuccess)
        {
            long restitution = victimLives ? Math.Min(paid, toVictim) : 0, fine = paid - restitution;
            if (restitution > 0) world.FindNpc(new NpcId(crime.Victim))!.CreditWallet(new Money(restitution));
            if (fine > 0)
            {
                city!.CreditTreasury(new Money(fine));
                world.RecordTreasury(city.Id, now, revenue: fine, spending: 0);
            }
        }
        if (city is null) return (paid, 0);
        long left = Math.Max(0, toVictim - paid), leftCity = Math.Max(0, owed - Math.Max(paid, toVictim));
        if (degree == SentenceDegree.Labour) leftCity += (rules.LabourDays * LivingWorld.Simulation.Cities.Streets.PavingDecision.DayWage(world) + 1) / 2;
        if (!victimLives) (left, leftCity) = (0, left + leftCity);
        var debts = world.Crime!.Court!.Debts;
        if (left > 0) debts.Add(new PenalDebt { Npc = convict.Id.Value, Creditor = crime.Victim, City = crime.City, Coin = left, SinceTick = now });
        if (leftCity > 0) debts.Add(new PenalDebt { Npc = convict.Id.Value, City = crime.City, Coin = leftCity, SinceTick = now });
        return (paid, HungerTheft(crime) ? Relief(world, convict, city, now) : 0);
    }

    private static long Relief(WorldState world, Npc convict, LivingWorld.Domain.Cities.City city, long now)
    {
        if (convict.Household is not { } id || world.FindHousehold(id) is not { } home) return 0;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long want = (long)world.CrimeRules!.CourtOn!.ReliefDays * Math.Max(1, home.Members.Count) - home.Stock.GetValueOrDefault(food);
        if (want <= 0) return 0;
        long got = Math.Min(want, city.Stock.GetValueOrDefault(food)); // primeiro o que a cidade guarda (a despensa confiscada), depois a compra
        if (got > 0 && !city.WithdrawStock(food, got).IsSuccess) got = 0;
        if (got < want) got += CourtCustody.BuyFromStall(world, city, food, want - got, now);
        if (got > 0) home.Deposit(food, got);
        return got;
    }

    /// <summary>A casa de todo preso, dia a dia: se quem ficou não tem um dia de comida nem quem ganhe salário, a cidade compra.</summary>
    private static void SupportHome(WorldState world, Npc held, long now)
    {
        if (held.Household is not { } id || world.FindHousehold(id) is not { Members.Count: > 1 } home || world.FindActiveCity(held.City) is not { } city
            || home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) >= home.Members.Count) return;
        foreach (var member in home.Members)
            if (member != held.Id && world.FindNpc(member) is { IsAlive: true, Employer: not null } && !world.Crime!.Holds(member.Value)) return;
        Relief(world, held, city, now);
    }

    // --- perdão e fora da lei ---

    /// <summary>O pedido de perdão: a chance sobe com o vínculo do juiz (parente vale inteiro), a boa fama e o que a família paga (só se
    /// perdoado). A pena desce um degrau; a dívida com a vítima fica.</summary>
    private static SentenceDegree Pardon(WorldState world, TickContext ctx, Npc? judge, Npc convict, CrimeCase crime, SentenceDegree degree, double basis, WorldRng rng)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (judge is null) return degree; // sem ninguém que presida, não há a quem pedir
        double bond = Violence.KinOf(world, judge).Exists(k => k.Id == convict.Id) ? 1 : Affection(world, judge, convict);
        double chance = basis + rules.PardonBond * rules.Partiality * bond + rules.PardonRegard * Math.Max(0, Honor.RegardOf(world, convict, ctx.CurrentTick));
        double roll = rng.NextDouble();
        long fee = 0;
        if (roll >= chance)
        {
            if (roll >= chance + rules.PardonPaid || rules.PardonFee <= 0 || world.FindActiveCity(convict.City) is not { } city
                || CourtCustody.PayerOf(world, convict, rules.PardonFee, crime.Kind) is not { } payer || !payer.TryDebitWallet(new Money(rules.PardonFee)).IsSuccess) return degree;
            fee = rules.PardonFee;
            city.CreditTreasury(new Money(fee));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: fee, spending: 0);
        }
        var less = degree switch
        {
            SentenceDegree.Execution => SentenceDegree.Banishment,
            _ => SentenceDegree.Jail,
        };
        if (rules.Penalties is { } epoch) less = (SentenceDegree)epoch.Nearest((int)less, most: (int)degree - 1); // #1023
        ctx.LogEvent(WorldEventKind.Pardoned, $"{convict.Id.Value}|{judge.Id.Value}|{crime.Id}|{Name(degree)}|{Name(less)}|{fee}", Theft.SourceName);
        return less;
    }

    /// <summary>O pedido de perdão do banido escondido, feito por quem o conduz: a mesma conta do pedido da família. Devolve se foi perdoado.</summary>
    internal static bool Petition(WorldState world, TickContext ctx, Npc npc, WorldRng rng)
    {
        var court = world.Crime!.Court!;
        if (court.OutlawOf(npc.Id.Value) is not { } outlaw || court.CustodyOf(npc.Id.Value) is not { } held) return false;
        JudgeOutlaw(world, ctx, court, outlaw, held, rng, petition: true);
        return court.OutlawOf(npc.Id.Value) is null;
    }

    /// <summary>O banido que voltou, diante da corte: perdoado, fica; senão é banido de novo (ou, só no pedido da família, segue escondido).</summary>
    private static void JudgeOutlaw(WorldState world, TickContext ctx, CourtLedger court, Outlaw outlaw, Custody held, WorldRng rng, bool petition)
    {
        if (world.FindNpc(new NpcId(outlaw.Npc)) is not { IsAlive: true } npc) return;
        var asCase = new CrimeCase { Id = outlaw.CaseId, Kind = outlaw.Kind, Accused = outlaw.Npc, Offender = outlaw.Npc, Victim = -1, City = outlaw.City };
        var judge = JudgeFor(world, ctx, new CityId(outlaw.City), asCase);
        var degree = Pardon(world, ctx, judge, npc, asCase, SentenceDegree.Banishment, world.CrimeRules!.CourtOn!.OutlawPardonChance, rng);
        if (degree < SentenceDegree.Banishment)
        {
            court.Outlaws.Remove(outlaw);
            CourtCustody.Release(world, ctx, held, "sentenca", silent: true); // volta a viver com os seus; a má fama fica
        }
        else if (petition) return;
        else if (world.CrimeRules!.CourtOn!.Penalties is { } epoch && !epoch.Has((int)SentenceDegree.Banishment)) // #1023: quem fugiu e voltou cumpre a pena que a época tem
        {
            court.Outlaws.Remove(outlaw);
            CourtCustody.Release(world, ctx, held, "sentenca", silent: true, onward: epoch.Has((int)SentenceDegree.Jail));
            if (epoch.Has((int)SentenceDegree.Jail)) Jail(world, ctx, npc, asCase, world.CrimeRules.CourtOn!.BanishFrom, held);
            JailBreak.Owed(world, ctx, npc, asCase, held); // #1247
        }
        else Justice.Banish(world, ctx, npc, asCase, "reincidente");
    }

    /// <summary>Quem saiu pela justiça vira fora da lei, e a corte deixa de cuidar do que era dele.</summary>
    public static void OnBanished(WorldState world, Npc npc, CrimeCase crime, long now)
    {
        var court = world.Crime!.Court ??= new CourtLedger();
        CellNursling.GoHome(world, npc, now);
        var was = court.CustodyOf(npc.Id.Value);
        if (was is not null) PrisonVisits.GiveBackFood(world, was); // #1022
        court.Custody.RemoveAll(c => c.Npc == npc.Id.Value);
        court.Debts.RemoveAll(d => d.Npc == npc.Id.Value);
        if (court.OutlawOf(npc.Id.Value) is { } again) { again.SinceTick = now; return; }
        court.Outlaws.Add(new Outlaw { Npc = npc.Id.Value, CaseId = crime.Id, Kind = crime.Kind, City = npc.City.Value, SinceTick = now }
            .Against(crime, was, PrisonVisits.Rules(world) is not null));
    }

    // --- o dia ---

    /// <summary>O dia da corte fora do julgamento: revista da guarda, cadeia, asilo, fianças a devolver, dívidas de pena e foras da lei.</summary>
    public static void Daily(WorldState world, TickContext ctx, long day, bool courtDay)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (day % rules.GuardReviewDays == 0) CityWatch.Review(world, ctx);
        if (world.Crime!.Court is not { } court) return;
        long now = ctx.CurrentTick;
        if (court.Bonds.Count > 0) CourtCustody.ReturnBonds(world, court, now);
        CourtCustody.PayDebts(world, court, now);
        if (court.Wards is { Count: > 0 }) CourtCustody.SendHome(world, court);
        if (court.Custody.Count == 0 && court.Outlaws.Count == 0) return;
        var rng = ctx.OneShot($"court-day-{day}");
        foreach (var held in court.Custody.ToList()) Watch(world, ctx, court, held, courtDay, now, rng);
        PrisonVisits.Daily(world, ctx, court, day); // #1022

        double back = rules.OutlawReturnPerYear * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
        for (int i = 0; i < court.Outlaws.Count; i++)
        {
            var outlaw = court.Outlaws[i];
            if (world.FindNpc(new NpcId(outlaw.Npc)) is not { } npc || (!npc.IsAlive && !npc.Emigrated && !npc.IsAway)) { court.Outlaws.RemoveAt(i--); continue; }
            if (npc.IsAway) continue; // #1166: fugiu para onde a corte não alcança; o que deve o espera
            if (npc.IsAlive && court.CustodyOf(outlaw.Npc) is null && npc.City.Value == outlaw.City) // voltou, e anda solto
            {
                if (rng.NextDouble() < rules.OutlawSpottedPerDay * (1 + CityWatch.Density(world, npc.City)))
                    CourtCustody.Arrest(world, ctx, npc, outlaw.CaseId, Justice.KindName(outlaw.Kind), "reconhecido");
                continue;
            }
            if (!npc.IsAlive && outlaw.Returns < rules.OutlawMaxReturns && rng.NextDouble() < back) CourtCustody.ReturnHidden(world, ctx, outlaw);
        }
    }

    private static void Watch(WorldState world, TickContext ctx, CourtLedger court, Custody held, bool courtDay, long now, WorldRng rng)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (world.FindNpc(new NpcId(held.Npc)) is not { IsAlive: true } npc)
        {
            if (JailBreak.Waits(world, world.FindNpc(new NpcId(held.Npc)))) return; // #1247: a cela espera quem saiu do jogo, com a cesta
            PrisonVisits.GiveBackFood(world, held);
            court.Custody.Remove(held);
            return;
        }
        if (JailBreak.Tried(world, ctx, court, held, npc)) return;
        if (held.Kind is CustodyKind.Awaiting or CustodyKind.Sentence) SupportHome(world, npc, now);
        CellNursling.GoHome(world, npc, now, onlyGrown: true);
        var outlaw = court.OutlawOf(held.Npc);
        switch (held.Kind)
        {
            case CustodyKind.Awaiting when outlaw is not null:
                if (courtDay || held.Unfed) JudgeOutlaw(world, ctx, court, outlaw, held, rng, petition: false); // sem quem o sustente, não espera a corte
                return;
            case CustodyKind.Awaiting when !world.Crime!.Cases.Exists(c => c.Id == held.CaseId && !c.Closed):
                CourtCustody.Release(world, ctx, held, "sem_caso");
                return;
            case CustodyKind.Awaiting or CustodyKind.Sentence when held.Unfed: // sob palavra: o caso segue
                CourtCustody.Release(world, ctx, held, "sem_sustento");
                return;
            case CustodyKind.Sentence when now >= held.UntilTick:
                CourtCustody.Release(world, ctx, held, "cumpriu");
                return;
            case CustodyKind.Asylum when now >= held.UntilTick || held.Unfed:
                CellNursling.GoHome(world, npc, now);
                PrisonVisits.GiveBackFood(world, held);
                court.Custody.Remove(held);
                if (world.Crime!.Cases.Find(c => c.Id == held.CaseId && !c.Closed) is not { } crime) return;
                if (rng.NextDouble() < rules.AsylumSurrenderChance) CourtCustody.Arrest(world, ctx, npc, crime.Id, Justice.KindName(crime.Kind), "entregou-se");
                else
                {
                    crime.Closed = true;
                    Justice.Banish(world, ctx, npc, crime, "abjurou");
                }
                return;
            case CustodyKind.Hidden when outlaw is null:
                court.Custody.Remove(held);
                return;
            case CustodyKind.Hidden:
                if (rng.NextDouble() < rules.OutlawSpottedPerDay * (1 + CityWatch.Density(world, npc.City)) || held.Unfed) // a fome o tira do esconderijo
                    CourtCustody.Arrest(world, ctx, npc, held.CaseId, Justice.KindName(outlaw.Kind), "reconhecido");
                else if (courtDay && rng.NextDouble() < 0.05) JudgeOutlaw(world, ctx, court, outlaw, held, rng, petition: true); // a família pede
                return;
        }
    }
}
