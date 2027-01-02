using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>O que a justiça soube no instante do crime: o caso (-1 = nenhum: ninguém viu nem suspeitou), quantos viram e quem
/// é apontado (-1 = ninguém).</summary>
internal readonly record struct CrimeOutcome(long CaseId, int Seers, long Accused);

/// <summary>Justiça conforme a época (AD-150): testemunha, boato, denúncia ou silêncio, julgamento, punição e dissuasão.
/// Tudo por evento (o crime) e por dia (boato, denúncia, corte), em ordem de id.</summary>
internal static class Justice
{
    private const double Ln2 = 0.6931471805599453;

    private static double Decay(double value, long fromTick, long now, int halfLifeDays, int hoursPerDay) =>
        value * DeterministicMath.Exp(-Ln2 * Math.Max(0, now - fromTick) / (double)hoursPerDay / halfLifeDays);

    public static double CityDeterrence(WorldState world, CityId city, long now)
    {
        if (!world.CrimeOn) return 0;
        foreach (var d in world.Crime!.Deterrence)
            if (d.City == city.Value)
                return Decay(d.Level, d.Tick, now, world.CrimeRules!.Justice.DeterrenceHalfLifeDays, world.Calendar.HoursPerDay);
        return 0;
    }

    /// <summary>Má fama atual (0..100) e a parte violenta dela.</summary>
    public static (double All, double Violent) InfamyOf(WorldState world, long npc, long now)
    {
        if (!world.CrimeOn || world.Crime!.RecordOf(npc) is not { } record) return (0, 0);
        int half = world.CrimeRules!.Justice.InfamyHalfLifeDays, hpd = world.Calendar.HoursPerDay;
        return (Decay(record.Infamy, record.InfamyTick, now, half, hpd), Decay(record.ViolentInfamy, record.InfamyTick, now, half, hpd));
    }

    /// <summary>AD-178: a fama como os outros a veem — a própria e, atenuada, a do pior da mesma linhagem (mesmo nome de família)
    /// na mesma cidade. Lida pela suspeita, pela troca de culpado na memória e pelo crédito; a própria fama é que se grava.
    /// AD-183: a boa fama vista (a própria e a da linhagem) desconta, na fração <c>HonorOffsetsInfamy</c>.</summary>
    public static double ReputationOf(WorldState world, long npc, long now)
    {
        double own = InfamyOf(world, npc, now).All;
        if (!world.CrimeOn || world.FindNpc(new NpcId(npc)) is not { } who) return own;
        var names = world.FamilyRules.Names;
        double seen = own;
        if (names.LineageInfamySpill > 0)
        {
            double worst = 0;
            foreach (var record in world.Crime!.Records)
                if (record.Npc != npc && world.FindNpc(new NpcId(record.Npc)) is { IsAlive: true } other && other.City == who.City
                    && LivingWorld.Simulation.Population.Naming.NameBonds.SameLineage(other, who))
                    worst = Math.Max(worst, InfamyOf(world, record.Npc, now).All);
            seen = Math.Min(100, own + names.LineageInfamySpill * worst);
        }
        if (names.HonorOffsetsInfamy > 0 && seen > 0)
            seen = Math.Max(0, seen - names.HonorOffsetsInfamy * LivingWorld.Simulation.Population.Naming.Honor.StandingOf(world, who, now));
        return seen;
    }

    /// <summary>AD-183: a fama do pior da linhagem pesou na suspeita (a dele sozinha não passava do que a linhagem somou).</summary>
    internal static bool LineageWeighed(WorldState world, long npc, long now) =>
        world.FamilyRules.Names.LineageInfamySpill > 0 && ReputationOf(world, npc, now) > InfamyOf(world, npc, now).All;

    /// <summary>#171: a cobrança na corte é pública: fica na fama do devedor.</summary>
    internal static void Shame(WorldState world, long npc, int amount, long now)
    {
        if (world.Crime is not null) AddInfamy(world, npc, amount, false, now);
    }

    internal static void AddInfamy(WorldState world, long npc, int amount, bool violent, long now)
    {
        if (npc < 0 || amount <= 0) return;
        var record = world.Crime!.EnsureRecord(npc);
        var (all, viol) = InfamyOf(world, npc, now);
        record.Infamy = (int)Math.Min(100, all + amount);
        record.ViolentInfamy = (int)Math.Min(100, viol + (violent ? amount : 0));
        record.InfamyTick = now;
    }

    /// <summary>#1367: a violência sexual e o sequestro por posse são só entre adultos (#164): ninguém mais novo é apontado por engano. Zero = qualquer um, como antes.</summary>
    private static int AccusedFrom(WorldState world, CrimeKind kind, string motive) => kind switch
    {
        CrimeKind.SexualAssault => Math.Max(SexualViolenceRules.AdultYears, world.CrimeRules!.SexualViolence?.MinAgeYears ?? 0),
        CrimeKind.Kidnapping when motive == "posse" => world.CrimeRules!.Kidnapping?.PossessionFromYears ?? SexualViolenceRules.AdultYears,
        CrimeKind.EndedPregnancy or CrimeKind.Infanticide => RefusedBirthRules.AdultYears, // #1436: a decisão é só de adulta
        _ => 0,
    };

    /// <summary>O crime aconteceu: quem estava na célula vê (acordado ou dormindo) e aponta alguém (às vezes a pessoa errada);
    /// sem ninguém, a vítima suspeita de quem tem má fama; sem acusado, impunidade. Com acusado, o caso abre, o boato começa
    /// com quem viu e a má fama do apontado sobe.</summary>
    public static CrimeOutcome OnCrime(WorldState world, TickContext ctx, CrimeKind kind, Npc offender, Npc? victim, long victimId,
        CellCoord where, long value, string good, string motive, bool caught, WorldRng rng, bool victimKnows = false, IReadOnlyList<long>? sightings = null)
    {
        if (!world.CrimeOn || !world.CrimeRules!.Justice.Enabled) return new CrimeOutcome(-1, 0, -1);
        var rules = world.CrimeRules.Justice;
        long now = ctx.CurrentTick;
        victimKnows = LivingWorld.Simulation.Players.DoubleLife.Crime(world, ctx, offender, victim, caught, victimKnows); // #1369: mascarado
        var present = LivingWorld.Simulation.Extraordinary.Realtime.PowerWitness.Of(world, offender, where, motive, open: world.FineTime && (kind is CrimeKind.Assault or CrimeKind.Homicide)); // #1460: a agressão na rua se vê // #825: o golpe de poder se vê de longe
        int minAge = AccusedFrom(world, kind, motive);
        var named = new SortedDictionary<long, int>();
        var knowers = new List<CaseKnower>();
        int seers = 0;
        foreach (var witness in present)
        {
            bool awake = witness.CurrentAction != ActionType.Sleep;
            bool isVictim = victim is not null && witness.Id == victim.Id;
            if (victimKnows && isVictim) continue; // a vítima que conhece o autor entra abaixo, sem confundir quem foi
            bool sees = (caught && (isVictim || seers == 0)) || rng.NextDouble() < (awake ? rules.WitnessSeeChance : rules.SleepingSeeChance);
            if (!sees) continue;
            seers++;
            long pointed = offender.Id.Value;
            if (!caught && rng.NextDouble() < rules.MisidentifyChance)
                pointed = Testimony.WrongPerson(world, witness.Id, offender.Id, present.Where(p => p != victim).ToList(), now, minAge);
            named[pointed] = named.GetValueOrDefault(pointed) + 1;
            knowers.Add(new CaseKnower { Npc = witness.Id.Value, Accused = pointed, Value = value });
        }
        // #165: a ronda que passa na hora vê quem foi (o crime de dentro de casa ou às escondidas a rua não vê)
        if (!IsPersonal(kind) && CityWatch.OnRound(world, offender.City, where, offender, victim, rng) is { } guard && !LivingWorld.Simulation.Players.DoubleLife.Fools(world, guard, offender) && !knowers.Exists(k => k.Npc == guard.Id.Value))
        {
            seers++;
            named[offender.Id.Value] = named.GetValueOrDefault(offender.Id.Value) + 1;
            knowers.Add(new CaseKnower { Npc = guard.Id.Value, Accused = offender.Id.Value, Value = value });
        }
        // AD-154: no crime contra a pessoa a vítima viva sabe quem foi (o agressor é quem a prendeu, a feriu em casa, a violentou)
        bool victimNames = victimKnows && victim is { IsAlive: true };
        if (victimNames && !knowers.Exists(k => k.Npc == victim!.Id.Value))
            knowers.Add(new CaseKnower { Npc = victim!.Id.Value, Accused = offender.Id.Value, Value = value });

        long accused = -1;
        int confirm = 0;
        foreach (var (id, count) in named)
            if (count > confirm || (count == confirm && id == offender.Id.Value)) { accused = id; confirm = count; }
        if (victimNames) (accused, confirm) = (offender.Id.Value, named.GetValueOrDefault(offender.Id.Value)); // a vítima sabe quem foi

        string? why = null;
        // #164: sem quem visse o ato, quem viu o ladrão no caminho pode ligar uma coisa à outra: aponta, mas não confirma como testemunha
        if (accused < 0 && sightings is not null && world.CrimeRules.JourneyOn is { } journey)
            foreach (long seer in sightings)
            {
                if (world.FindNpc(new NpcId(seer)) is not { IsAlive: true } || rng.NextDouble() >= journey.SightingSuspicion) continue;
                (accused, why) = (offender.Id.Value, "visto-no-caminho");
                if (!knowers.Exists(k => k.Npc == seer)) knowers.Add(new CaseKnower { Npc = seer, Accused = accused, Value = value });
            }

        // sem testemunha: a vítima (ou, na morte, a família) desconfia de quem tem má fama
        var suspector = victim is { IsAlive: true } ? victim : kind == CrimeKind.Homicide && victim is not null ? Violence.KinOf(world, victim).FirstOrDefault() : null;
        if (accused < 0 && suspector is not null && Suspect(world, suspector, offender, now, minAge) is { } suspect
            && rng.NextDouble() < rules.SuspicionPerInfamy * ReputationOf(world, suspect, now))
        {
            accused = suspect;
            if (LineageWeighed(world, suspect, now)) why = "fama-da-linhagem"; // AD-183: o motivo da suspeita fica no caso
            knowers.Add(new CaseKnower { Npc = suspector.Id.Value, Accused = suspect, Value = value });
        }

        if (accused < 0) return new CrimeOutcome(-1, seers, -1); // impunidade: ninguém viu
        if (suspector is not null && !knowers.Exists(k => k.Npc == suspector.Id.Value))
            knowers.Add(new CaseKnower { Npc = suspector.Id.Value, Accused = accused, Value = value }); // quem viu conta à vítima

        var ledger = world.Crime!;
        var crime = new CrimeCase
        {
            Id = ledger.NextCaseId++,
            Kind = kind,
            Offender = offender.Id.Value,
            Victim = victimId,
            Tick = now,
            City = offender.City.Value,
            Value = value,
            Good = good,
            Motive = motive,
            Why = why,
            Accused = accused,
            Witnesses = confirm,
            Caught = caught,
            Knowers = knowers,
        };
        ledger.Cases.Add(crime);
        // AD-154: o crime de dentro de casa ou às escondidas só mancha a fama quando alguém de fora viu ou quando é denunciado
        if (!IsPersonal(kind) || seers > 0) AddInfamy(world, accused, rules.InfamyPerCrime, !IsProperty(kind), now);
        return new CrimeOutcome(crime.Id, seers, accused);
    }

    /// <summary>#1436: um crime que ninguém viu, mas de que alguém soube: o caso abre com quem sabe, e cada um denuncia ou cala como sempre. Devolve o caso (-1 = nenhum).</summary>
    internal static long OpenKnown(WorldState world, TickContext ctx, CrimeKind kind, Npc offender, long victimId, string good, string motive, IReadOnlyList<Npc> knowers)
    {
        if (!world.CrimeOn || !world.CrimeRules!.Justice.Enabled) return -1;
        var crime = new CrimeCase
        {
            Id = world.Crime!.NextCaseId++,
            Kind = kind,
            Offender = offender.Id.Value,
            Victim = victimId,
            Tick = ctx.CurrentTick,
            City = offender.City.Value,
            Good = good,
            Motive = motive,
            Accused = offender.Id.Value,
            Knowers = [.. knowers.Select(k => new CaseKnower { Npc = k.Id.Value, Accused = offender.Id.Value })],
        };
        world.Crime.Cases.Add(crime);
        return crime.Id;
    }

    /// <summary>#210: o caso de dano aberto hoje contra <paramref name="offender"/> nesta cidade (o prédio que o poder dele atingiu), ou nulo.</summary>
    internal static long? OpenCaseOf(WorldState world, Npc offender, CityId city, long now)
    {
        if (!world.CrimeOn) return null;
        for (int i = world.Crime!.Cases.Count - 1; i >= 0; i--)
            if (world.Crime.Cases[i] is { Closed: false, Kind: CrimeKind.Damage } c && c.Offender == offender.Id.Value && c.City == city.Value
                && c.Tick / world.Calendar.HoursPerDay == now / world.Calendar.HoursPerDay) return c.Id;
        return null;
    }

    /// <summary>#210: alguém morreu do fogo que <paramref name="offender"/> pôs. O caso do incêndio vira de homicídio e guarda os mortos; o de dano (o poder que
    /// acendeu a casa) segue e o homicídio abre com o que já se sabe dele; sem caso nenhum, a família do morto desconfia como em qualquer morte. Devolve o
    /// caso, e os parentes guardam mágoa de quem é apontado.</summary>
    internal static long? Killed(WorldState world, TickContext ctx, long? caseId, long offender, Npc dead, CellCoord where, WorldRng rng)
    {
        if (!world.CrimeOn || !world.CrimeRules!.Justice.Enabled || world.FindNpc(new NpcId(offender)) is not { } author || author.Id == dead.Id) return caseId;
        long now = ctx.CurrentTick;
        var known = caseId is { } id ? world.Crime!.Cases.Find(c => c.Id == id && !c.Closed) : null;
        if (known is { Kind: CrimeKind.Damage })
        {
            var told = known;
            world.Crime!.Cases.Add(known = new CrimeCase
            {
                Id = world.Crime.NextCaseId++,
                Kind = CrimeKind.Homicide,
                Offender = offender,
                Victim = dead.Id.Value,
                Tick = now,
                City = told.City,
                Good = "corpo",
                Motive = "incendio",
                Accused = told.Accused,
                Witnesses = told.Witnesses,
                Caught = told.Caught,
                Knowers = told.Knowers.ConvertAll(k => new CaseKnower { Npc = k.Npc, Accused = k.Accused }),
            });
        }
        else if (known is null)
        {
            var opened = OnCrime(world, ctx, CrimeKind.Homicide, author, dead, dead.Id.Value, where, 0, "corpo", "incendio", caught: false, rng);
            known = opened.CaseId < 0 ? null : world.Crime!.Cases.Find(c => c.Id == opened.CaseId);
            if (known is null) return null; // ninguém sabe quem foi
        }

        known.Kind = CrimeKind.Homicide;
        (known.Dead ??= []).Add(dead.Id.Value);
        if (known.Accused >= 0)
            foreach (var kin in Violence.KinOf(world, dead))
                if (kin.Id.Value != known.Accused) Violence.AddGrudge(world, kin.Id.Value, known.Accused, "vinganca", world.CrimeRules.Violence.KinKilledGrudge, now);
        return known.Id;
    }

    /// <summary>#1361: soube depois, pela boca de outro, quem lhe fez mal (ou a alguém da família): o caso abre com quem ouviu, e ele denuncia ou cala como sempre.
    /// O nome pode ter chegado trocado. Se a justiça já tem o caso, quem ouviu passa a saber dele.</summary>
    internal static void OnNews(WorldState world, TickContext ctx, CrimeKind kind, LivingWorld.Simulation.Players.SprungSnare fall, Npc accused, Npc knower, string motive)
    {
        if (!world.CrimeRules!.Justice.Enabled) return;
        var ledger = world.Crime!;
        var knows = new CaseKnower { Npc = knower.Id.Value, Accused = accused.Id.Value, Value = fall.Harm };
        if (ledger.Cases.Find(c => c.Kind == kind && c.Victim == fall.Victim && c.Offender == fall.By && c.Tick == fall.Tick) is { } open)
        {
            if (!open.Knowers.Exists(k => k.Npc == knows.Npc)) open.Knowers.Add(knows);
            return;
        }
        ledger.Cases.Add(new CrimeCase
        {
            Id = ledger.NextCaseId++,
            Kind = kind,
            Offender = fall.By,
            Victim = fall.Victim,
            Tick = fall.Tick,
            City = (world.FindNpc(new NpcId(fall.By)) ?? accused).City.Value,
            Value = fall.Harm,
            Good = "corpo",
            Motive = motive,
            Accused = accused.Id.Value,
            Knowers = [knows],
        });
        AddInfamy(world, accused.Id.Value, Math.Max(1, world.CrimeRules.Justice.InfamyPerCrime / 10), !IsProperty(kind), ctx.CurrentTick); // ouvi dizer, como em todo boato
    }

    private static long? Suspect(WorldState world, Npc suspector, Npc offender, long now, int minAge)
    {
        long? best = null;
        double worst = 0;
        foreach (var id in world.RelationshipTargetsOf(suspector.Id))
        {
            if (world.FindNpc(id) is not { IsAlive: true } known || minAge > 0 && known.AgeYears(world.CurrentDate) < minAge) continue;
            double infamy = ReputationOf(world, id.Value, now);
            if (infamy > worst) { worst = infamy; best = id.Value; }
        }
        // quem tem má fama e foi mesmo o autor também entra (a fama ajuda a achar o culpado de verdade)
        double own = ReputationOf(world, offender.Id.Value, now);
        if (own > worst) best = offender.Id.Value;
        return best;
    }

    /// <summary>Um dia de justiça: o boato corre, quem sabe denuncia ou cala, o acusado de homicídio foge, a corte julga no seu
    /// dia e casos velhos prescrevem.</summary>
    public static void Daily(WorldState world, TickContext ctx, long day)
    {
        var rules = world.CrimeRules!.Justice;
        var ledger = world.Crime!;
        long now = ctx.CurrentTick;
        var rng = ctx.OneShot($"justice-day-{day}");
        bool courtDay = rules.Authority != JusticeAuthority.None && day % Math.Max(1, rules.CourtEveryDays) == 0;
        long maxAge = (long)rules.CaseLifeDays * world.Calendar.HoursPerDay;
        var court = world.CrimeRules.CourtOn;
        long AgeLimit(CrimeCase c) => court is not null && c.SilentTick is not null ? Math.Max(maxAge, (long)court.LateCaseLifeDays * world.Calendar.HoursPerDay) : maxAge;
        for (int i = 0, known = ledger.Cases.Count; i < known; i++) // o caso que nasce hoje entra no fim e fica para amanhã
        {
            var crime = ledger.Cases[i];
            if (crime.Closed || now - crime.Tick > AgeLimit(crime)) continue;
            // AD-154: o que aconteceu em casa ou às escondidas não corre de boca em boca enquanto ninguém denuncia
            bool quiet = IsPersonal(crime.Kind) && crime.ReportedBy < 0 && crime.Witnesses == 0;
            if (!quiet && now - crime.Tick <= (long)rules.RumorLifeDays * world.Calendar.HoursPerDay) Spread(world, ctx, crime, rng);
            if (crime.ReportedBy < 0) TryReport(world, ctx, crime, rng);
            else if (courtDay && court is { Patrol: null }) CourtSession.Try(world, ctx, crime, rng);
            else if (courtDay && court is null) Try(world, ctx, crime, rng);
        }
        if (world.CultureModel?.Rules.Opinions is not null) // #1226: antes de o caso sair do livro
            foreach (var crime in ledger.Cases)
                if (crime.Closed || now - crime.Tick > AgeLimit(crime)) LivingWorld.Simulation.Cultures.PeopleOpinions.Blame(world, crime);
        ledger.Cases.RemoveAll(c => c.Closed || now - c.Tick > AgeLimit(c));
        if (court is not null) CourtSession.Daily(world, ctx, day, courtDay);
        CivicDuty.Daily(world, ctx, courtDay); // #1020: com a hora da corte, o julgamento é nela
        ledger.Records.RemoveAll(r => r.Convictions == 0 && InfamyOf(world, r.Npc, now).All < 1);
    }

    /// <summary>Boato: cada um que sabe conta, na chance do dia, a um conhecido; às vezes troca o acusado ou aumenta o valor.</summary>
    private static void Spread(WorldState world, TickContext ctx, CrimeCase crime, WorldRng rng)
    {
        var rules = world.CrimeRules!.Justice;
        long now = ctx.CurrentTick;
        int count = crime.Knowers.Count;
        for (int i = 0; i < count && crime.Knowers.Count < rules.RumorMaxKnowers; i++)
        {
            if (rng.NextDouble() >= rules.RumorTellsPerDay) continue;
            var teller = crime.Knowers[i];
            if (world.FindNpc(new NpcId(teller.Npc)) is { } mouth && !RefusedBirths.MayHear(world, crime.Kind, mouth)) continue; // #1436: virou personagem de alguém
            var contacts = world.RelationshipTargetsOf(new NpcId(teller.Npc));
            if (contacts.Count == 0) continue;
            var heard = contacts[Math.Min(contacts.Count - 1, (int)(rng.NextDouble() * contacts.Count))];
            if (heard.Value == crime.Offender && heard.Value == teller.Accused) continue; // não se conta ao próprio acusado
            if (crime.Knowers.Exists(k => k.Npc == heard.Value) || world.FindNpc(heard) is not { IsAlive: true } hearer || !RefusedBirths.MayHear(world, crime.Kind, hearer)) continue;
            long accused = teller.Accused, value = teller.Value;
            if (rng.NextDouble() < rules.RumorDistortChance)
            {
                if (rng.NextDouble() < 0.5 && world.FindNpc(new NpcId(teller.Npc)) is { } t && world.FindNpc(new NpcId(crime.Offender)) is { } off)
                    accused = Testimony.WrongPerson(world, t.Id, off.Id, [], now, AccusedFrom(world, crime.Kind, crime.Motive), RefusedBirths.Blamable(world, crime.Kind));
                else value = value + value / 2 + 1;
            }
            crime.Knowers.Add(new CaseKnower { Npc = heard.Value, Accused = accused, Value = value });
            AddInfamy(world, accused, Math.Max(1, rules.InfamyPerCrime / 10), !IsProperty(crime.Kind), now);
            if (accused >= 0 && world.Relationships.TryGetValue(new RelationshipKey(heard, new NpcId(accused)), out var bond))
                bond.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules); // ouvi dizer: confio menos nele
            if (heard.Value == crime.Victim && crime.Kind == CrimeKind.Theft && world.FindNpc(new NpcId(accused)) is { } who)
                Theft.Discovered(world, ctx, who, hearer, 0, crime.Value > 0);
        }
    }

    /// <summary>Denúncia ou silêncio: a vítima (ou, na morte dela, quem sabe) denuncia o acusado em que acredita, salvo se é
    /// parente, gosta muito dele ou tem medo. Sem autoridade, ninguém julga: fica a mágoa.</summary>
    private static void TryReport(WorldState world, TickContext ctx, CrimeCase crime, WorldRng rng)
    {
        var rules = world.CrimeRules!.Justice;
        long now = ctx.CurrentTick;
        CaseKnower? reporter = null;
        // AD-154: a criança não vai à corte; quem sabe por ela (o pai, a mãe) denuncia
        bool victimGone = crime.Victim < 0 || world.FindNpc(new NpcId(crime.Victim)) is not { IsAlive: true } v
            || (IsPersonal(crime.Kind) && v.AgeYears(world.CurrentDate) < world.CrimeRules!.Violence.MinAgeYears);
        foreach (var k in crime.Knowers)
        {
            if (k.Npc == crime.Victim && !victimGone) { reporter = k; break; }
            // vítima morta ou sem dono (a oficina da cidade): denuncia quem sabe, o primeiro vivo
            if (victimGone && reporter is null && k.Npc != crime.Victim && k.Npc != crime.Offender && world.FindNpc(new NpcId(k.Npc)) is { IsAlive: true } knows
                && RefusedBirths.MayReport(world, crime, knows, k.Accused)) reporter = k; // #1436: quem sabia, ou foi apontado por engano, pode ter virado personagem de alguém
        }
        if (reporter is null || reporter.Accused < 0) return;
        if (world.FindNpc(new NpcId(reporter.Npc)) is not { IsAlive: true } who || world.FindNpc(new NpcId(reporter.Accused)) is not { } accused)
            return;
        if (!accused.IsAlive) { crime.Closed = true; return; }

        if (rules.Authority == JusticeAuthority.None)
        {
            Violence.AddGrudge(world, who.Id.Value, accused.Id.Value, crime.Kind == CrimeKind.Theft ? "furto" : crime.Kind == CrimeKind.Damage ? "dano" : "agressao",
                world.CrimeRules.Violence.AssaultGrudge, now);
            crime.Closed = true;
            return;
        }

        // a vítima de dentro de casa não cala por ser da família (a norma e a dependência já cortam a chance, abaixo)
        bool kin = (!IsPersonal(crime.Kind) || who.Id.Value != crime.Victim) && Violence.IsKin(accused, who);
        double affection = world.Relationships.TryGetValue(new RelationshipKey(who.Id, accused.Id), out var bond) ? bond.Affection : 0;
        // #165: a vítima do crime contra a pessoa que cala não cala de vez: o caso espera a coragem, outra testemunha ou outra vítima
        var late = IsPersonal(crime.Kind) && who.Id.Value == crime.Victim ? world.CrimeRules.CourtOn : null;
        double fear = Math.Max(PsycheMechanic.EmotionOf(world, who, Emotion.Fear, now), InfamyOf(world, accused.Id.Value, now).Violent / 100.0);
        if (crime.SilentTick is { } since && late is not null)
        {
            if ((now - since) / world.Calendar.HoursPerDay % late.LateEveryDays == 0 && affection < rules.SilenceAffection
                && rng.NextDouble() < LateReportChance(world, crime, fear))
                Report(world, ctx, crime, who, accused, rng, late: true);
            return;
        }
        void Silence()
        {
            if (late is null) { crime.Closed = true; return; }
            (crime.SilentTick, crime.SilentFear, crime.SilentKnowers) = (now, (int)(100 * fear), crime.Knowers.Count);
        }
        if (kin || affection >= rules.SilenceAffection) { Silence(); return; } // silêncio de quem é chegado
        double petty = IsProperty(crime.Kind) && crime.Value < rules.PettyTheftValue ? rules.PettyReportFactor : 1.0;
        petty *= ReportFactor(world.CrimeRules, crime.Kind) * Organizations.Rackets.Heard(world, crime); // #1504: a guarda comprada não anota
        if (rng.NextDouble() >= rules.ReportChance * petty * (1 - rules.FearSilence * fear))
        {
            if (IsPersonal(crime.Kind)) Silence(); // AD-154: quem decide calar sobre o que sofreu cala de vez (#165: ou espera)
            return; // hoje não (pode amanhã)
        }
        Report(world, ctx, crime, who, accused, rng, late: false);
    }

    /// <summary>#165: a chance de quem calou falar desta vez: o medo que caiu dá coragem; outra testemunha, ou outro caso conhecido do mesmo
    /// acusado, multiplica; o medo que resta corta.</summary>
    internal static double LateReportChance(WorldState world, CrimeCase crime, double fear)
    {
        var rules = world.CrimeRules!.CourtOn!;
        double courage = 1 + rules.LateCourageGain * Math.Max(0, crime.SilentFear / 100.0 - fear);
        bool company = crime.Knowers.Count > crime.SilentKnowers
            || world.Crime!.Cases.Exists(c => c.Id != crime.Id && c.Accused == crime.Accused && c.Tick >= crime.Tick && (c.Witnesses > 0 || c.ReportedBy >= 0));
        return Math.Min(1, rules.LateReportChance * courage * (company ? rules.LateWitnessFactor : 1) * (1 - world.CrimeRules.Justice.FearSilence * Math.Clamp(fear, 0, 1)));
    }

    /// <summary>#1504: a vítima foi à guarda por conta própria, e a guarda anotou.</summary>
    internal static void Complain(WorldState world, TickContext ctx, CrimeCase crime, Npc who, Npc accused, WorldRng rng)
    {
        if (crime is { Closed: false, ReportedBy: < 0 }) Report(world, ctx, crime, who, accused, rng, late: false);
    }

    /// <summary>#1566: a vítima procura a justiça por vontade própria (a chantagem): o caso abre com ela, que sabe quem foi, e segue o caminho de sempre.</summary>
    internal static bool Denounce(WorldState world, TickContext ctx, CrimeKind kind, Npc offender, Npc victim, long value, WorldRng rng)
    {
        if (!world.CrimeOn || world.CrimeRules!.Justice is not { Enabled: true } rules || rules.Authority == JusticeAuthority.None) return false;
        var crime = new CrimeCase
        {
            Id = world.Crime!.NextCaseId++,
            Kind = kind,
            Offender = offender.Id.Value,
            Victim = victim.Id.Value,
            Tick = ctx.CurrentTick,
            City = victim.City.Value,
            Value = value,
            Good = "moeda",
            Motive = KindName(kind),
            Accused = offender.Id.Value,
            Witnesses = 1,
            Knowers = [new CaseKnower { Npc = victim.Id.Value, Accused = offender.Id.Value, Value = value }],
        };
        world.Crime.Cases.Add(crime);
        AddInfamy(world, offender.Id.Value, rules.InfamyPerCrime, false, ctx.CurrentTick);
        Report(world, ctx, crime, victim, offender, rng, late: false);
        return true;
    }

    private static void Report(WorldState world, TickContext ctx, CrimeCase crime, Npc who, Npc accused, WorldRng rng, bool late)
    {
        var rules = world.CrimeRules!.Justice;
        long now = ctx.CurrentTick;
        crime.SilentTick = null;
        (crime.SilentFear, crime.SilentKnowers) = (0, 0);
        crime.ReportedBy = who.Id.Value;
        if (IsPersonal(crime.Kind)) AddInfamy(world, accused.Id.Value, rules.InfamyPerCrime, true, now);
        ctx.LogEvent(WorldEventKind.CrimeReported,
            $"{who.Id.Value}|{accused.Id.Value}|{crime.Id}|{KindName(crime.Kind)}|{(accused.Id.Value == crime.Offender ? 1 : 0)}"
                + (late ? $"|{crime.Why}|tardia" : crime.Why is { } why ? $"|{why}" : ""),
            Theft.SourceName);
        if (world.CrimeRules.CourtOn is not null && CourtSession.OnReported(world, ctx, crime, accused, rng)) return; // #165: preso não foge
        if (crime.Kind == CrimeKind.Homicide && rng.NextDouble() < rules.HomicideFleeChance)
        {
            if (world.CrimeRules.CourtOn is not null && CourtSession.TryAsylum(world, ctx, accused, crime)) return;
            Banish(world, ctx, accused, crime, "fuga");
            crime.Closed = true;
        }
    }

    /// <summary>Corte: condena pela prova (testemunhas que confirmam, flagrante) e pelo preconceito (má fama); pune conforme o
    /// crime e a época; a punição dissuade a cidade e marca o punido; o condenado guarda mágoa de quem o denunciou.</summary>
    private static void Try(WorldState world, TickContext ctx, CrimeCase crime, WorldRng rng)
    {
        long now = ctx.CurrentTick;
        crime.Closed = true;
        if (world.FindNpc(new NpcId(crime.Accused)) is not { IsAlive: true } accused) return;
        bool guilty = rng.NextDouble() < Math.Clamp(Evidence(world, accused, crime, now), 0, 1);
        bool truly = accused.Id.Value == crime.Offender;
        string punishment = "nenhuma";
        long amount = 0;
        if (guilty) (punishment, amount) = Punish(world, ctx, accused, crime, rng);
        else Violence.AddGrudge(world, accused.Id.Value, crime.ReportedBy, "denuncia", world.CrimeRules!.Violence.DenunciationGrudge / 2, now);

        ctx.LogEvent(WorldEventKind.Verdict,
            $"{accused.Id.Value}|{crime.Victim}|{crime.Id}|{KindName(crime.Kind)}|{(guilty ? "culpado" : "inocentado")}|{punishment}|{amount}|{(truly ? 1 : 0)}",
            Theft.SourceName);
        if (punishment == "banimento") Banish(world, ctx, accused, crime, "sentenca");
        else if (punishment == "forca") NpcDeath.Apply(world, ctx, accused, WorldEventKind.Executed);
    }

    /// <summary>A chance de condenar pela prova (testemunhas, flagrante, a palavra da vítima) e pela má fama do acusado.</summary>
    internal static double Evidence(WorldState world, Npc accused, CrimeCase crime, long now)
    {
        var rules = world.CrimeRules!.Justice;
        double infamy = InfamyOf(world, accused.Id.Value, now).All / 100.0;
        return (rules.ConvictBase + rules.ConvictPerWitness * crime.Witnesses + (crime.Caught ? rules.ConvictCaught : 0)
            + rules.ConvictInfamy * infamy + (IsPersonal(crime.Kind) && crime.Kind is not (CrimeKind.Infanticide or CrimeKind.EndedPregnancy) ? rules.ConvictPerWitness / 2 : 0)) // a palavra da vítima (#1436: aqui não há quem fale)
            * ConvictFactor(world.CrimeRules, crime.Kind);
    }

    /// <summary>O que toda condenação deixa: a ficha e a má fama, o exemplo na cidade (<paramref name="example"/>: 1 = o inteiro), a
    /// lembrança do punido e a mágoa dele de quem o denunciou.</summary>
    internal static CriminalRecord Mark(WorldState world, Npc convict, CrimeCase crime, long now, double example = 1.0)
    {
        var rules = world.CrimeRules!.Justice;
        var record = world.Crime!.EnsureRecord(convict.Id.Value);
        record.Convictions++;
        AddInfamy(world, convict.Id.Value, rules.InfamyPerCrime, !IsProperty(crime.Kind), now);
        var deterrence = world.Crime.EnsureDeterrence(crime.City);
        double level = Decay(deterrence.Level, deterrence.Tick, now, rules.DeterrenceHalfLifeDays, world.Calendar.HoursPerDay);
        deterrence.Level = level + (1 - level) * rules.PunishmentDeterrence * example;
        deterrence.Tick = now;
        if (world.NeedsRules.Psyche.Enabled)
            PsycheMechanic.Experience(world, convict, convict.Id.Value == crime.Offender ? LifeEventKind.Punished : LifeEventKind.WronglyPunished,
                crime.ReportedBy, now);
        Violence.AddGrudge(world, convict.Id.Value, crime.ReportedBy, "denuncia", world.CrimeRules.Violence.DenunciationGrudge, now);
        return record;
    }

    private static (string Punishment, long Amount) Punish(WorldState world, TickContext ctx, Npc convict, CrimeCase crime, WorldRng rng)
    {
        var rules = world.CrimeRules!.Justice;
        long now = ctx.CurrentTick;
        var record = Mark(world, convict, crime, now);

        if (crime.Kind == CrimeKind.Homicide && crime.Motive != Objects.CarCrash.Motive) // #1433: quem matou sem querer, ao volante, paga a multa
            return (rng.NextDouble() < rules.ExecutionShare ? "forca" : "banimento", 0);
        if (crime.Kind == CrimeKind.Kidnapping)
            return (rng.NextDouble() < world.CrimeRules.Kidnapping!.ExecutionShare ? "forca" : "banimento", 0);
        if (crime.Kind == CrimeKind.Infanticide && world.CrimeRules.RefusedBirth is { } refused) // #1436
        {
            double fate = rng.NextDouble();
            if (fate < refused.ExecutionShare) return ("forca", 0);
            if (fate < refused.ExecutionShare + refused.BanishShare) return ("banimento", 0);
        }
        if (crime.Kind == CrimeKind.Arson)
            return (rng.NextDouble() < (world.FireRules?.ArsonExecutionShare ?? 0) ? "forca" : "banimento", 0); // #210
        if (crime.Kind == CrimeKind.SexualAssault)
        {
            var sexual = world.CrimeRules.SexualViolence!;
            double roll = rng.NextDouble();
            if (roll < sexual.ExecutionShare) return ("forca", 0);
            if (roll < sexual.ExecutionShare + sexual.BanishShare || crime.Good == "crianca") return ("banimento", 0);
        }

        long owed = crime is { Kind: CrimeKind.Extortion, Value: 0 } ? rules.AssaultFine // #1566: cobrou e não levou: a multa fixa da tentativa
            : IsProperty(crime.Kind) ? crime.Value + (long)(rules.FineMultiple * crime.Value)
            : crime.Kind == CrimeKind.SexualAssault ? world.CrimeRules.SexualViolence!.Fine
            : crime.Kind == CrimeKind.EndedPregnancy ? world.CrimeRules.RefusedBirth?.EndingFine ?? 0 : rules.AssaultFine;
        long paid = Math.Min(owed, convict.Wallet.Amount);
        if (paid > 0 && convict.TryDebitWallet(new Money(paid)).IsSuccess)
        {
            // restituição à vítima primeiro; o resto (multa) à cidade
            long restitution = IsProperty(crime.Kind) ? Math.Min(paid, crime.Value) : paid;
            long fine = paid - restitution;
            if (world.FindNpc(new NpcId(crime.Victim)) is { IsAlive: true } victim) victim.CreditWallet(new Money(restitution));
            else fine += restitution;
            if (fine > 0 && world.FindCity(new CityId(crime.City)) is { } city)
            {
                city.CreditTreasury(new Money(fine));
                world.RecordTreasury(city.Id, now, revenue: fine, spending: 0);
            }
            else if (fine > 0) convict.CreditWallet(new Money(fine));
        }

        bool grave = IsProperty(crime.Kind) && crime.Value >= rules.GraveTheftValue;
        if (record.Convictions >= rules.BanishAfterConvictions && grave) // só o ladrão grave reincidente; o briguento paga ou apanha
            return ("banimento", paid);
        if (grave || paid < owed)
        {
            // pelourinho, açoite: fere, mas o castigo não mata nem deixa no piso de perigo (≤ 1), de onde a vizinhança fugiria
            convict.SetHealth(Math.Max(Math.Min(convict.Health, AliveNpcIndex.EndangeredHealth + 1), convict.Health - rules.CorporalHarm));
            return (paid > 0 ? "multa_castigo" : "castigo", paid);
        }
        return ("multa", paid);
    }

    /// <summary>Sai do mundo pela justiça (sentença ou fuga): os bens ficam (<see cref="EstateSystem.Forfeit"/>: credores, depois quem
    /// fica na casa ou os herdeiros, senão a cidade), o caso amoroso acaba, a vaga na casa se fecha. A moeda do mundo não muda. Vale
    /// igual para quem o jogador controla: a pena é da pessoa.</summary>
    public static void Banish(WorldState world, TickContext ctx, Npc npc, CrimeCase crime, string mode)
    {
        if (!npc.IsAlive) return;
        if (npc.Union?.AffairWith is { } lover && world.FindNpc(new NpcId(lover)) is { Union: { } theirs } other && theirs.AffairWith == npc.Id.Value)
            other.SetUnion(theirs with { AffairWith = null });
        if (npc.ControllerId is not null) // quem conduzia fica sem corpo e pode tomar outro: o banido que voltar não é mais dele
        {
            LivingWorld.Simulation.Players.PlayerService.PutAway(world, npc); // #1452: o que ele pôs na mão volta para o que a pessoa leva
            LivingWorld.Simulation.Players.PossessionWill.Release(world, npc, ctx.CurrentTick);
            LivingWorld.Simulation.Players.PossessionContest.End(world, npc, ctx.CurrentTick);
            npc.ReleaseController();
        }
        LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, npc); // #201
        npc.LeaveWorld(world.CurrentDate);
        long bundle = world.CrimeRules!.Justice.BanishBundleCoin ?? world.TheftRules.MaxCoinTaken;
        var keeper = Keeper(world, npc);
        long toCity = EstateSystem.Forfeit(world, ctx, npc, keeper, bundle);
        world.AliveNpcIndex.OnDied(npc);
        LivingWorld.Simulation.Behavior.Needs.Customs.CallOff(world, npc); // #149
        world.ForgetHealthOf(npc.Id);
        ctx.LogEvent(WorldEventKind.Banished,
            $"{npc.Id.Value}|{crime.Id}|{KindName(crime.Kind)}|{mode}" + (toCity > 0 ? $"|{toCity}" : ""), Theft.SourceName);
        if (world.CrimeRules.CourtOn is not null) CourtSession.OnBanished(world, npc, crime, ctx.CurrentTick);
        if (npc.Household is { } homeId && world.FindHousehold(homeId) is { } home)
        {
            HouseholdHead.Leave(world, home, npc);
            LivingWorld.Simulation.Population.Family.ServiceSystem.AfterLeaving(world, ctx, home, keeper, npc.City); // morava só ou com criados: a despensa segue os outros bens
            HouseholdCleanup.DissolveIfEmpty(world, ctx, home);
        }
    }

    private static Npc? Keeper(WorldState world, Npc npc)
    {
        if (npc.Household is { } homeId && world.FindHousehold(homeId) is { } home)
            foreach (var memberId in home.Members.OrderBy(id => id.Value))
                if (memberId != npc.Id && world.FindNpc(memberId) is { IsAlive: true, Service: null } member // #192: o criado não fica com o que é do patrão
                    && world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Child)
                    return member;
        return EstateSystem.HeirsOf(world, npc).FirstOrDefault();
    }

    public static string KindName(CrimeKind kind) => kind switch
    {
        CrimeKind.Theft => "furto",
        CrimeKind.Assault => "agressao",
        CrimeKind.DomesticAssault => "violencia_domestica",
        CrimeKind.Kidnapping => "sequestro",
        CrimeKind.SexualAssault => "violencia_sexual",
        CrimeKind.Poaching => "caca_proibida",
        CrimeKind.Damage => "dano",
        CrimeKind.Escape => "fuga",
        CrimeKind.Arson => "incendio",
        CrimeKind.Extortion => "chantagem",
        CrimeKind.Infanticide => "infanticidio",
        CrimeKind.EndedPregnancy => "aborto",
        _ => "homicidio",
    };

    /// <summary>Crime contra o que é dos outros: mancha a fama sem a tornar violenta, e a pena repõe o valor. #167: a caça do senhor também.</summary>
    public static bool IsProperty(CrimeKind kind) => kind is CrimeKind.Theft or CrimeKind.Damage or CrimeKind.Poaching or CrimeKind.Extortion;

    /// <summary>#167: o guarda da cidade pegou quem caçava a caça do senhor: o caso já nasce denunciado, em flagrante, e vai à corte do dia
    /// dela. Sem autoridade ou sem guarda vivo na cidade, ninguém pega. Verdadeiro se o caso abriu.</summary>
    public static bool CaughtPoaching(WorldState world, TickContext ctx, Npc hunter, long value)
    {
        if (!world.CrimeOn || world.CrimeRules!.Justice is not { Enabled: true } rules || rules.Authority == JusticeAuthority.None) return false;
        Npc? warden = null;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.Profession.Id == world.TheftRules.GuardProfessionId && npc.City == hunter.City && npc.Id != hunter.Id
                && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult
                && (warden is null || npc.Id.Value < warden.Id.Value)) warden = npc;
        if (warden is null) return false;
        var ledger = world.Crime!;
        var crime = new CrimeCase
        {
            Id = ledger.NextCaseId++,
            Kind = CrimeKind.Poaching,
            Offender = hunter.Id.Value,
            Victim = -1,
            Tick = ctx.CurrentTick,
            City = hunter.City.Value,
            Value = value,
            Good = "caca",
            Motive = "fome",
            Accused = hunter.Id.Value,
            Witnesses = 1,
            Caught = true,
            ReportedBy = warden.Id.Value,
            Knowers = [new CaseKnower { Npc = warden.Id.Value, Accused = hunter.Id.Value, Value = value }],
        };
        ledger.Cases.Add(crime);
        AddInfamy(world, hunter.Id.Value, Math.Max(1, rules.InfamyPerCrime / 10), violent: false, ctx.CurrentTick); // caçar para comer mancha pouco
        ctx.LogEvent(WorldEventKind.CrimeReported, $"{warden.Id.Value}|{hunter.Id.Value}|{crime.Id}|{KindName(crime.Kind)}|1", Theft.SourceName);
        return true;
    }

    /// <summary>Crime contra a pessoa em que a vítima conhece o autor e decide ela mesma (ou quem fala por ela) se denuncia.</summary>
    public static bool IsPersonal(CrimeKind kind) => kind is CrimeKind.DomesticAssault or CrimeKind.Kidnapping or CrimeKind.SexualAssault
        or CrimeKind.Infanticide or CrimeKind.EndedPregnancy;

    private static double ReportFactor(CrimeRules rules, CrimeKind kind) => kind switch
    {
        CrimeKind.DomesticAssault => rules.Domestic?.ReportFactor ?? 1.0,
        CrimeKind.SexualAssault => rules.SexualViolence?.ReportFactor ?? 1.0,
        _ => 1.0,
    };

    private static double ConvictFactor(CrimeRules rules, CrimeKind kind) => kind switch
    {
        CrimeKind.DomesticAssault => rules.Domestic?.ConvictFactor ?? 1.0,
        CrimeKind.SexualAssault => rules.SexualViolence?.ConvictFactor ?? 1.0,
        _ => 1.0,
    };
}
