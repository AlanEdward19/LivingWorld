using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>Sequestro (AD-154). O motivo sai do estado: <b>vingança</b> (mágoa forte contra alguém: leva o filho pequeno dele
/// ou ele mesmo), <b>resgate</b> (o pobre de pouca moral leva a criança de uma família que tem moeda) e <b>posse</b> (quer alguém
/// que não o quer). A vítima fica presa num cômodo da casa do sequestrador (<see cref="CaptiveRoom"/>), fora da rotina, comendo e bebendo do
/// que a casa dele tem (sem nada, morre de fome ou sede, causa explícita). A família busca todo dia; desfechos: resgate pago
/// (moeda da família para o sequestrador, conservada), soltura, fuga, achada pela família (flagrante), morte. A justiça é a
/// comum: a vítima que volta sabe quem foi.</summary>
internal static class Kidnapping
{
    private static double Callousness(Personality p) => (1.5 - p.Agreeableness / 100.0) * (1.5 - p.Conscientiousness / 100.0);

    public static double CeilingPerYear(KidnappingRules rules, double maxBodyPow) => rules.PerYear * maxBodyPow * 1.5 * 1.5 * 2.25;

    /// <summary>Chance por ano de planejar um sequestro, o motivo e a vítima (nulo: sem motivo no estado, chance zero).</summary>
    public static double ChancePerYear(WorldState world, KidnappingRules rules, ViolenceRules violence, Npc npc, long now, double deterrence,
        out string motive, out Npc? victim, out long ransom)
    {
        motive = "";
        ransom = 0;
        victim = Vengeance(world, rules, npc, now, out double weight);
        if (victim is not null) motive = "vinganca";
        else if (CrimeSystem.IsPoor(world, npc) && (victim = RansomTarget(world, rules, npc, out ransom)) is not null) (motive, weight) = ("resgate", 1.0);
        else if ((victim = Desired(world, rules, npc)) is not null) (motive, weight) = ("posse", 1.0);
        if (victim is null) return 0;
        return rules.PerYear * weight * Violence.Propensity(world, violence, npc, now) * Callousness(PersonalityMechanic.AgainstPeers(world, npc)) * Math.Max(0, 1 - deterrence);
    }

    /// <summary>A mágoa mais forte (acima do mínimo) contra alguém vivo da cidade: leva o filho pequeno da casa dele, ou ele.</summary>
    private static Npc? Vengeance(WorldState world, KidnappingRules rules, Npc npc, long now, out double weight)
    {
        weight = 0;
        var violence = world.CrimeRules!.Violence;
        int hpd = world.Calendar.HoursPerDay;
        Npc? target = null;
        foreach (var grudge in world.Crime!.Grudges)
        {
            if (grudge.Holder != npc.Id.Value) continue;
            int intensity = Violence.Intensity(violence, grudge, now, hpd);
            if (intensity < rules.VengeanceGrudgeMin || intensity / 100.0 <= weight) continue;
            if (world.FindNpc(new NpcId(grudge.Target)) is not { IsAlive: true } other || other.City != npc.City || Violence.Domestic(npc, other)) continue;
            (target, weight) = (other, intensity / 100.0);
        }
        if (target is null) return null;
        return YoungestChildAtHome(world, target) ?? target;
    }

    private static Npc? YoungestChildAtHome(WorldState world, Npc parent)
    {
        if (parent.Household is not { } id || world.FindHousehold(id) is not { } home) return null;
        Npc? youngest = null;
        foreach (var memberId in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(memberId) is { IsAlive: true } kid && (kid.MotherId == parent.Id || kid.FatherId == parent.Id)
                && world.LifeStageRules.LifeStageOf(kid.AgeYears(world.CurrentDate)) == LifeStage.Child
                && (youngest is null || kid.BirthDate.TotalHours > youngest.BirthDate.TotalHours))
                youngest = kid;
        return youngest;
    }

    /// <summary>Resgate: entre os conhecidos, a criança cuja família (pais, em moeda) é a mais rica, acima do mínimo.</summary>
    private static Npc? RansomTarget(WorldState world, KidnappingRules rules, Npc npc, out long ransom)
    {
        ransom = 0;
        Npc? best = null;
        long richest = rules.RansomMinFamilyCoin - 1;
        foreach (var id in world.RelationshipTargetsOf(npc.Id))
        {
            if (world.FindNpc(id) is not { IsAlive: true } contact || contact.City != npc.City || Violence.Domestic(npc, contact)) continue;
            var kid = world.LifeStageRules.LifeStageOf(contact.AgeYears(world.CurrentDate)) == LifeStage.Child ? contact : YoungestChildAtHome(world, contact);
            if (kid is null || kid.Id == npc.Id || Violence.Domestic(npc, kid)) continue;
            long coin = FamilyCoin(world, kid, npc);
            if (coin > richest) (best, richest) = (kid, coin);
        }
        if (best is not null) ransom = Math.Clamp((long)(richest * rules.RansomShare), 1, Math.Max(1, rules.RansomMaxCoin));
        return best;
    }

    /// <summary>Posse: a pessoa solteira do outro sexo, os dois adultos de 18 anos ou mais, de quem ele gosta muito e que não gosta dele.</summary>
    private static Npc? Desired(WorldState world, KidnappingRules rules, Npc npc)
    {
        if (npc.Spouse is not null || !SexualViolence.IsAdult(world, npc)) return null;
        var targets = world.RelationshipTargetsOf(npc.Id);
        var bonds = world.RelationshipsFrom(npc.Id);
        if (bonds is null) return null;
        Npc? best = null;
        double strongest = rules.PossessionAffectionMin;
        for (int i = 0; i < targets.Count && i < bonds.Count; i++)
        {
            if (bonds[i].Affection < strongest) continue;
            if (world.FindNpc(targets[i]) is not { IsAlive: true } other || other.Sex == npc.Sex || other.Spouse is not null || other.City != npc.City) continue;
            if (!SexualViolence.IsAdult(world, other) || Violence.Domestic(npc, other)) continue;
            if (other.AgeYears(world.CurrentDate) < rules.PossessionFromYears) continue;
            double back = world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var rel) ? rel.Affection : 0;
            if (back >= rules.PossessionRejectedBelow) continue;
            (best, strongest) = (other, bonds[i].Affection);
        }
        return best;
    }

    /// <summary>Quem paga pela vítima: pais e cônjuge vivos (fora o sequestrador), em ordem de id.</summary>
    private static List<Npc> Payers(WorldState world, Npc victim, Npc? offender)
    {
        var list = new List<Npc>();
        foreach (var id in new[] { victim.MotherId, victim.FatherId, victim.Spouse })
            if (id is { } v && world.FindNpc(v) is { IsAlive: true } who && who.Id != offender?.Id && !list.Contains(who)) list.Add(who);
        list.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return list;
    }

    private static long FamilyCoin(WorldState world, Npc victim, Npc? offender) => Payers(world, victim, offender).Sum(p => p.Wallet.Amount);

    private static bool BothAdults(WorldState world, Npc a, Npc b) => SexualViolence.IsAdult(world, a) && SexualViolence.IsAdult(world, b);

    /// <summary>O sequestro na hora sorteada: quem estiver no lugar pode ver (caso aberto já); a vítima vai para a casa do
    /// sequestrador e fica presa.</summary>
    public static void Abduct(WorldState world, TickContext ctx, Npc offender, Npc victim, string motive, long ransom, WorldRng rng)
    {
        var ledger = world.Crime!;
        if (!offender.IsAlive || !victim.IsAlive || offender.City != victim.City || offender.Id == victim.Id) return;
        if (ledger.Holds(victim.Id.Value) || ledger.Holds(offender.Id.Value)) return;
        if (motive == "posse" && !BothAdults(world, offender, victim)) return; // #164: vale também para o ato que um mundo salvo antigo já tinha marcado
        if (offender.Household is not { } h || world.FindHousehold(h) is not { } home || victim.Household == h) return;
        long now = ctx.CurrentTick;
        var from = LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, victim); // #1566: de onde foi levada; depois disto o corpo já está no cativeiro
        string category = world.LifeStageRules.LifeStageOf(victim.AgeYears(world.CurrentDate)) == LifeStage.Child ? "crianca" : "adulto";
        var outcome = Justice.OnCrime(world, ctx, CrimeKind.Kidnapping, offender, victim, victim.Id.Value, victim.CurrentLocation,
            ransom, category, motive, caught: false, rng);
        var cell = CaptiveRoom.CellIn(world, home); // #1123
        ledger.AddCaptivity(new Captivity
        {
            Victim = victim.Id.Value,
            Offender = offender.Id.Value,
            Motive = motive,
            StartTick = now,
            HoldX = cell.X,
            HoldY = cell.Y,
            Ransom = ransom,
            CaseId = outcome.CaseId,
        });
        var road = LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.RoadOf(world, victim); // #872: antes de parar o corpo no caminho
        bool leavesChild = LivingWorld.Simulation.Population.Family.StrandedChildren.Fall(world, ctx, victim); // #201: a que ele levava fica ali, até alguém achar
        LivingWorld.Simulation.Population.Family.ChildCare.Release(world, victim); // e ele mesmo, se ia no colo, é tirado dele
        if (world.Stranded is not null) LivingWorld.Simulation.Population.Family.StrandedChildren.Forget(world, victim); // e se estava só, ou com quem a achou, já não é procurada
        Seizure.Take(world, victim, cell, now, road); // #296, #1264
        if (victim.ControllerId is null) CaptiveRoom.Enter(world, victim, cell);
        LivingWorld.Simulation.Health.Lactation.OnTakenOrBack(world, victim, now); // #1258
        long taken = ctx.LogEvent(WorldEventKind.Kidnapped,
            $"{offender.Id.Value}|{victim.Id.Value}|{motive}|{category}|{ransom}|{outcome.Seers}|{outcome.CaseId}", Theft.SourceName);
        if (leavesChild) LivingWorld.Simulation.Population.Family.StrandedChildren.CausedBy(world, victim, taken);
        if (world.Press is not null && outcome.Seers > 0) LivingWorld.Simulation.Press.PressIntake.Taken(world, ctx, victim, motive, from); // sem testemunha, só quando derem falta
    }

    /// <summary>#1050: a vítima muda de lugar sem andar até lá: sai do cômodo em que estava e larga o passo fino, senão a pose, o alcance e o
    /// desenho seguiriam na casa de onde foi tirada.</summary>
    internal static void Put(Npc victim, CellCoord cell, long now)
    {
        if (victim.Interior is not null) victim.ExitBuilding();
        if (victim.Fine is not null) victim.SetFine(null);
        victim.MoveTo(cell, now);
    }

    /// <summary>A hora de quem está preso (chamada pela decisão no lugar da rotina): fica na célula do cativeiro, deitado; com
    /// fome, sede ou sono urgentes, come e bebe do que a casa do sequestrador tem e dorme no chão. Falso para quem não está preso.</summary>
    public static bool Hold(WorldState world, Npc npc, long now)
    {
        if (world.Crime?.CaptivityOf(npc.Id.Value) is not { } held) return false;
        CaptiveRoom.Keep(world, npc, held, now); // #1123
        int urgent = 100 - world.NeedsRules.UrgencyThreshold;
        if (npc.SleepAt(now) <= urgent) npc.SetSleep((int)(100 * world.RestPlaceCatalog.GroundEfficiency), now);
        bool hungry = npc.HungerAt(now) <= urgent, thirsty = npc.ThirstAt(now) <= urgent;
        if (!hungry && !thirsty) return true;
        if (world.FindNpc(new NpcId(held.Offender)) is not { Household: { } h } || world.FindHousehold(h) is not { } jail) return true;
        var economy = world.EconomyRules;
        var food = new ResourceType(economy.FoodResourceId);
        var water = new ResourceType(economy.WaterResourceId);
        if (hungry && jail.Withdraw(food, 1).IsSuccess)
        {
            npc.SetHunger(Math.Max(npc.HungerAt(now), ObjectUse.ConsumeLevel(world, food, ObjectEffectTargets.Hunger)), now);
            world.RecordResourceConsumed(food, 1);
        }
        if (thirsty && jail.Withdraw(water, 1).IsSuccess)
        {
            npc.SetThirst(Math.Max(npc.ThirstAt(now), ObjectUse.ConsumeLevel(world, water, ObjectEffectTargets.Thirst)), now);
            world.RecordResourceConsumed(water, 1);
        }
        return true;
    }

    /// <summary>#210: a casa do cativeiro pegou fogo e a vítima saiu com os outros: o cativeiro acaba ali mesmo, na rua.</summary>
    internal static void FreedByFire(WorldState world, TickContext ctx, Npc victim)
    {
        if (world.Crime?.CaptivityOf(victim.Id.Value) is not { } held) return;
        End(world, ctx, held, victim, world.FindNpc(new NpcId(held.Offender)), "incendio", 0, null, (int)((ctx.CurrentTick - held.StartTick) / world.Calendar.HoursPerDay),
            ctx.OneShot($"kidnap-fire-{held.Victim}-{ctx.CurrentTick}"));
    }

    /// <summary>Um dia de cada cativeiro, em ordem de vítima: morte (de fome ou sede, ou do sequestrador), sequestrador fora do
    /// mundo, fuga, busca da família, resgate pago e o prazo (soltura ou morte).</summary>
    public static void Daily(WorldState world, TickContext ctx, long day)
    {
        if (world.Crime!.Captives is not { } captives) return;
        var rules = world.CrimeRules!.Kidnapping!;
        long now = ctx.CurrentTick;
        int hpd = world.Calendar.HoursPerDay;
        foreach (var held in captives.ToList())
        {
            var rng = ctx.OneShot($"kidnap-day-{held.Victim}-{day}");
            var victim = world.FindNpc(new NpcId(held.Victim));
            var offender = world.FindNpc(new NpcId(held.Offender));
            int days = (int)((now - held.StartTick) / hpd);
            if (victim is not { IsAlive: true }) { End(world, ctx, held, victim, offender, "morte", 0, null, days, rng); continue; }
            if (offender is not { IsAlive: true }) { End(world, ctx, held, victim, offender, "autor_saiu", 0, null, days, rng); continue; }
            if (held.Motive == "posse" && !BothAdults(world, offender, victim)) // #164: o cativeiro que veio de um mundo salvo antigo acaba, e o caso que se abre não fala em posse
            {
                held.Motive = "a-forca";
                End(world, ctx, held, victim, offender, "soltura", 0, null, days, rng);
                continue;
            }
            bool child = world.LifeStageRules.LifeStageOf(victim.AgeYears(world.CurrentDate)) == LifeStage.Child;
            double escape = rules.EscapePerDay * (1.5 - victim.Personality.RiskAversion / 100.0) * (child ? rules.ChildEscapeFactor : 1.0);
            if (rng.NextDouble() < escape) { End(world, ctx, held, victim, offender, "fuga", 0, null, days, rng); continue; }
            if (world.CrimeRules.JourneyOn is { } journey) SearchTrip.Plan(world, ctx, journey, victim, offender, rng); // #164: a família anda à procura
            else if (Search(world, rules, victim, offender, now, rng) is { } finder) { End(world, ctx, held, victim, offender, "achada", 0, finder, days, rng); continue; }
            if (held.Motive == "posse" && Bride(world, ctx, held, victim, offender, days, rng)) continue;
            if (held.Motive == "resgate" && world.CrimeRules.RansomTalks is { Enabled: true } talks)
            {
                if (days >= rules.RansomDemandAfterDays && Negotiate(world, talks, rules, held, victim, offender, days - rules.RansomDemandAfterDays, now, rng) is long settled and > 0)
                {
                    End(world, ctx, held, victim, offender, "resgate", settled, null, days, rng);
                    continue;
                }
            }
            else if (held.Motive == "resgate" && days >= rules.RansomDemandAfterDays && rng.NextDouble() < rules.RansomPayPerDay
                && Pay(world, victim, offender, held.Ransom) is long paid and > 0)
            {
                End(world, ctx, held, victim, offender, "resgate", paid, null, days, rng);
                continue;
            }
            if (days < rules.MaxHoldDays) continue;
            double kill = rules.KillAtEndChance * Violence.Propensity(world, world.CrimeRules.Violence, offender, now)
                * (held.Motive == "vinganca" ? rules.VengeanceKillFactor : 1.0);
            End(world, ctx, held, victim, offender, rng.NextDouble() < kill ? "morte" : "soltura", 0, null, days, rng);
        }
    }

    /// <summary>#164: a busca a pé deu com o cativo.</summary>
    internal static void Found(WorldState world, TickContext ctx, Captivity held, Npc finder, WorldRng rng) =>
        End(world, ctx, held, world.FindNpc(new NpcId(held.Victim)), world.FindNpc(new NpcId(held.Offender)), "achada", 0, finder,
            (int)((ctx.CurrentTick - held.StartTick) / world.Calendar.HoursPerDay), rng);

    /// <summary>#164: onde a norma aceita o rapto, a família pode ceder ao casamento por uma indenização (a moeda passa do autor a ela). Só entre
    /// adultos livres; padrão desligado. Quem não cedeu segue buscando, e o caso segue na justiça.</summary>
    private static bool Bride(WorldState world, TickContext ctx, Captivity held, Npc victim, Npc offender, int days, WorldRng rng)
    {
        if (world.CrimeRules!.AftermathOn is not { BrideAbduction: true } rules || days < rules.BrideAfterDays) return false;
        if (!ImposedUnion.Possible(world, rules, offender, victim) || rng.NextDouble() >= rules.FamilyYieldsPerDay) return false;
        var family = Payers(world, victim, offender);
        long paid = 0;
        if (family.Count > 0)
        {
            if (offender.Wallet.Amount < rules.BridePrice || !offender.TryDebitWallet(new Money(rules.BridePrice)).IsSuccess) return false;
            paid = rules.BridePrice;
            family[0].CreditWallet(new Money(paid));
        }
        ImposedUnion.Marry(world, ctx, rules, offender, victim);
        End(world, ctx, held, victim, offender, "casamento", paid, null, days, rng);
        return true;
    }

    /// <summary>#164: um dia de conversa sobre o resgate. O pedido cai até o piso; a família paga o que tem quando chega a ele; quem faz a ponte
    /// apressa a queda e leva uma parte do que foi pago. Passado o prazo, não se conversa mais. Devolve o que a família pagou (0 = sem acordo).</summary>
    private static long Negotiate(WorldState world, RansomTalksRules talks, KidnappingRules rules, Captivity held, Npc victim, Npc offender, int talked, long now, WorldRng rng)
    {
        if (talked > talks.DeadlineDays) return 0;
        if (held.Broker is null && rng.NextDouble() < talks.BrokerPerDay && Broker(world, talks, victim, offender) is { } trusted) held.Broker = trusted.Id.Value;
        double share = Math.Max(talks.AcceptShareMin, 1 - talks.ConcessionPerDay * talked * (held.Broker is null ? 1 : 2));
        long asked = Math.Max(1, (long)Math.Ceiling(held.Ransom * share));
        if (rng.NextDouble() >= rules.RansomPayPerDay) return 0;
        long paid = Pay(world, victim, offender, asked);
        if (paid > 0 && held.Broker is { } go && world.FindNpc(new NpcId(go)) is { IsAlive: true } broker
            && Math.Min(offender.Wallet.Amount, (long)(paid * talks.BrokerShare)) is var fee and > 0 && offender.TryDebitWallet(new Money(fee)).IsSuccess)
            broker.CreditWallet(new Money(fee));
        return paid;
    }

    /// <summary>Quem faz a ponte: o adulto da cidade, fora das duas casas, em quem a família mais confia (ao menos o mínimo) e que o sequestrador conhece.</summary>
    private static Npc? Broker(WorldState world, RansomTalksRules talks, Npc victim, Npc offender)
    {
        Npc? best = null;
        double most = talks.BrokerTrustMin;
        foreach (var payer in Payers(world, victim, offender))
            foreach (var id in world.RelationshipTargetsOf(payer.Id))
            {
                if (world.FindNpc(id) is not { IsAlive: true } other || other.City != victim.City || Violence.Domestic(offender, other) || Violence.Domestic(victim, other)) continue;
                if (world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) == LifeStage.Child || other.Id == offender.Id || world.Crime!.Holds(other.Id.Value)) continue;
                if (!world.Relationships.ContainsKey(new RelationshipKey(offender.Id, other.Id))) continue;
                double trust = world.Relationships.TryGetValue(new RelationshipKey(payer.Id, other.Id), out var tie) ? tie.Trust : 0;
                if (trust < most || (best is not null && (trust == most && other.Id.Value >= best.Id.Value))) continue;
                (best, most) = (other, trust);
            }
        return best;
    }

    /// <summary>Cada parente na cidade procura; quem desconfia do sequestrador (mágoa contra ele ou fama ruim) acha mais rápido.</summary>
    private static Npc? Search(WorldState world, KidnappingRules rules, Npc victim, Npc offender, long now, WorldRng rng)
    {
        bool suspect = Justice.InfamyOf(world, offender.Id.Value, now).All >= 30;
        foreach (var kin in Violence.KinOf(world, victim))
        {
            if (kin.Id == offender.Id || kin.City != victim.City) continue;
            bool knows = suspect || world.Crime!.GrudgeOf(offender.Id.Value, kin.Id.Value) is not null
                || world.Crime.GrudgeOf(kin.Id.Value, offender.Id.Value) is not null;
            if (rng.NextDouble() < rules.SearchFindPerDay * (knows ? rules.SuspectSearchFactor : 1.0)) return kin;
        }
        return null;
    }

    /// <summary>A família paga o que pode até o resgate pedido (só se juntos têm tudo); a moeda passa ao sequestrador.</summary>
    private static long Pay(WorldState world, Npc victim, Npc offender, long ransom)
    {
        var payers = Payers(world, victim, offender);
        if (ransom <= 0 || payers.Sum(p => p.Wallet.Amount) < ransom) return 0;
        long left = ransom;
        foreach (var payer in payers)
        {
            long part = Math.Min(left, payer.Wallet.Amount);
            if (part <= 0 || !payer.TryDebitWallet(new Money(part)).IsSuccess) continue;
            offender.CreditWallet(new Money(part));
            left -= part;
            if (left == 0) break;
        }
        return ransom - left;
    }

    /// <summary>#1166: a vítima some do cativeiro por uma passagem: é fuga, e não morte. Fica de pé ali mesmo, de onde vai partir.</summary>
    internal static void Escape(WorldState world, TickContext ctx, Captivity held, Npc victim)
    {
        var from = victim.CurrentLocation;
        long now = ctx.CurrentTick;
        End(world, ctx, held, victim, world.FindNpc(new NpcId(held.Offender)), "fuga", 0, null, (int)((now - held.StartTick) / world.Calendar.HoursPerDay),
            ctx.OneShot($"kidnap-escape-{held.Victim}-{now}"));
        Put(victim, from, now);
    }

    /// <summary>Fim do cativeiro: a vítima volta para casa (ou morre), lembra; a família sente e quer vingança quando sabe quem
    /// foi; o caso abre (ou ganha a vítima e os parentes como quem sabe) para a justiça comum.</summary>
    private static void End(WorldState world, TickContext ctx, Captivity held, Npc? victim, Npc? offender, string outcome, long paid,
        Npc? finder, int days, WorldRng rng)
    {
        var ledger = world.Crime!;
        ledger.RemoveCaptivity(held);
        long now = ctx.CurrentTick;
        var rules = world.CrimeRules!;
        long caseId = held.CaseId;
        if (outcome == "morte" && victim is { IsAlive: true }) NpcDeath.Apply(world, ctx, victim, WorldEventKind.Homicide, killer: offender?.Id);
        bool alive = victim is { IsAlive: true };
        var heldAt = victim?.CurrentLocation; // #145: o lugar do cativeiro, antes de voltar para casa

        if (alive && offender is not null)
        {
            string category = world.LifeStageRules.LifeStageOf(victim!.AgeYears(world.CurrentDate)) == LifeStage.Child ? "crianca" : "adulto";
            if (caseId < 0 && offender.IsAlive)
                caseId = Justice.OnCrime(world, ctx, CrimeKind.Kidnapping, offender, victim, victim.Id.Value, victim.CurrentLocation,
                    paid, category, held.Motive, caught: finder is not null, rng, victimKnows: true).CaseId;
            Violence.AddGrudge(world, victim.Id.Value, offender.Id.Value, "sequestro", rules.Violence.AssaultGrudge, now);
            if (world.NeedsRules.Psyche.Enabled) PsycheMechanic.Experience(world, victim, LifeEventKind.Kidnapped, offender.Id.Value, now, place: heldAt);
            if (outcome != "incendio" && victim.Household is { } h && world.FindHousehold(h) is { } home) Put(victim, home.Location, now);
            victim.SetCurrentAction(ActionType.Idle, now);
            LivingWorld.Simulation.Health.Lactation.OnTakenOrBack(world, victim, now); // #1258
        }
        if (alive && held.Wards is { } wards) foreach (var ward in wards) CourtCustody.GoBack(world, ward); // #201: e as crianças que outro acolheu

        // a família sabe quem foi quando a vítima volta ou quando alguém viu o sequestro
        var known = caseId >= 0 ? ledger.Cases.Find(c => c.Id == caseId) : null;
        if (known is not null && finder is not null) known.Caught = true;
        if (victim is not null && offender is not null && (alive || known is not null))
            foreach (var kin in Violence.KinOf(world, victim))
            {
                if (kin.Id == offender.Id) continue;
                if (outcome == "morte")
                {
                    DeathNews.KinMurdered(world, kin, victim, offender.Id.Value, rules.Violence.KinKilledGrudge, now, victim.CurrentLocation); // #144: ao saber
                    continue;
                }
                Violence.AddGrudge(world, kin.Id.Value, offender.Id.Value, "vinganca",
                    rules.Kidnapping!.KinGrudge, now);
                if (world.NeedsRules.Psyche.Enabled)
                    PsycheMechanic.Experience(world, kin, LifeEventKind.KinAssaulted, offender.Id.Value, now, place: heldAt);
                if (known is not null && !known.Knowers.Exists(k => k.Npc == kin.Id.Value))
                    known.Knowers.Add(new CaseKnower { Npc = kin.Id.Value, Accused = offender.Id.Value, Value = paid });
            }
        if (alive && known is not null && !known.Knowers.Exists(k => k.Npc == held.Victim))
            known.Knowers.Add(new CaseKnower { Npc = held.Victim, Accused = held.Offender, Value = paid });

        ctx.LogEvent(WorldEventKind.KidnappingEnded, $"{held.Victim}|{held.Offender}|{outcome}|{days}|{paid}|{caseId}"
            + (rules.RansomTalks is { Enabled: true } && held.Motive == "resgate" ? $"|{held.Ransom}|{(held.Broker ?? -1)}" : ""), Theft.SourceName);
    }
}
