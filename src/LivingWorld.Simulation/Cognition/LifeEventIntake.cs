using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cognition;

/// <summary>Consumidor do log de eventos (AD-138): cada evento de vida que o motor já emite vira lembrança e emoção em quem o
/// viveu, sem tocar quem emite e sem varredura por tick. Chamado por <c>TickContext.LogEvent</c> no mesmo instante do evento;
/// eventos que não marcam ninguém saem no primeiro <c>switch</c>. Quem sente o quê e quanto vem de <see cref="PsycheRules"/>
/// e da proximidade do vínculo.</summary>
public static class LifeEventIntake
{
    private const string DeathSource = "NpcDeath";
    private const string BirthSource = "NatalitySystem";

    public static void OnEvent(WorldState world, WorldEventKind kind, string payload, string sourceSystem, long tick, Scheduling.TickContext? ctx = null)
    {
        switch (kind)
        {
            case WorldEventKind.Death or WorldEventKind.Starvation or WorldEventKind.Dehydration or WorldEventKind.Exhaustion
                or WorldEventKind.Disease or WorldEventKind.MaternalDeath or WorldEventKind.Homicide or WorldEventKind.Executed
                when sourceSystem == DeathSource:
                if (FindAt(world, payload, 0) is { } dead) Mourn(world, dead, tick, ctx);
                return;
            case WorldEventKind.PresumedDead:
                // AD-196: a morte presumida enluta como uma morte, venha de NpcDeath ou do declarado que segue vivo e sumido
                if (FindAt(world, payload, 0) is { } presumed) Mourn(world, presumed, tick);
                return;
            case WorldEventKind.Accident or WorldEventKind.OldAge
                when sourceSystem == DeathSource && world.NeedsRules.Psyche.MournEveryDeath:
                // AD-166: a morte por acidente ou velhice enluta como as outras
                if (FindAt(world, payload, 0) is { } departed) Mourn(world, departed, tick, ctx);
                return;
            case WorldEventKind.TheftCommitted when Field(payload, 7) == "levou":
                // AD-150: a vítima sente a perda mesmo sem saber quem foi (quem foi, se souber, vem no TheftDiscovered)
                Experience(world, IdAt(payload, 1), LifeEventKind.Robbed, 0, tick, 0.7);
                return;
            case WorldEventKind.Birth when sourceSystem == BirthSource:
                {
                    long baby = IdAt(payload, 0);
                    Experience(world, IdAt(payload, 1), LifeEventKind.ChildBorn, baby, tick);
                    Experience(world, IdAt(payload, 2), LifeEventKind.ChildBorn, baby, tick);
                    return;
                }
            case WorldEventKind.StillBirth:
                {
                    double scale = Field(payload, 2).Length > 0 ? 0.6 : 1.0; // aborto espontâneo marca menos que natimorto
                    Experience(world, IdAt(payload, 0), LifeEventKind.StillBirth, 0, tick, scale);
                    Experience(world, IdAt(payload, 1), LifeEventKind.StillBirth, 0, tick, 0.7 * scale);
                    return;
                }
            case WorldEventKind.Marriage:
                Experience(world, IdAt(payload, 0), LifeEventKind.Married, IdAt(payload, 1), tick);
                Experience(world, IdAt(payload, 1), LifeEventKind.Married, IdAt(payload, 0), tick);
                return;
            case WorldEventKind.Hired:
                Experience(world, IdAt(payload, 0), LifeEventKind.Hired, 0, tick);
                return;
            case WorldEventKind.Fired:
                Experience(world, IdAt(payload, 0), LifeEventKind.Fired, 0, tick);
                return;
            case WorldEventKind.AidGiven:
                {
                    string helper = Field(payload, 0);
                    long helperId = helper.StartsWith("city-", StringComparison.Ordinal) ? Nobody : IdAt(payload, 0);
                    long recipient = IdAt(payload, 1);
                    Experience(world, recipient, LifeEventKind.AidReceived, Math.Max(0, helperId), tick);
                    if (helperId != Nobody) Experience(world, helperId, LifeEventKind.AidGiven, recipient, tick);
                    return;
                }
            case WorldEventKind.TheftDiscovered:
                {
                    long thief = IdAt(payload, 0), victim = IdAt(payload, 1);
                    Experience(world, victim, LifeEventKind.Robbed, thief, tick);
                    Experience(world, thief, LifeEventKind.CaughtStealing, victim, tick);
                    return;
                }
            case WorldEventKind.UnionEnded:
                {
                    long leaver = IdAt(payload, 0), stayer = IdAt(payload, 1);
                    bool abandoned = Field(payload, 2) == "abandono";
                    Experience(world, leaver, LifeEventKind.Separated, stayer, tick, 0.8);
                    Experience(world, stayer, abandoned ? LifeEventKind.Abandoned : LifeEventKind.Separated, leaver, tick);
                    return;
                }
            case WorldEventKind.CourtshipRejected when Field(payload, 0) == nameof(LivingWorld.Domain.Population.Family.CourtshipRejectionReason.SemResposta):
                // #923: o noivado que não andou acaba com tristeza dos dois, mais leve que o fim de um casamento
                Experience(world, IdAt(payload, 1), LifeEventKind.Separated, IdAt(payload, 2), tick, 0.5);
                Experience(world, IdAt(payload, 2), LifeEventKind.Separated, IdAt(payload, 1), tick, 0.5);
                return;
            case WorldEventKind.AffairDiscovered:
                {
                    long betrayed = IdAt(payload, 0), unfaithful = IdAt(payload, 1);
                    Experience(world, betrayed, LifeEventKind.Betrayed, unfaithful, tick);
                    Experience(world, unfaithful, LifeEventKind.BetrayedSpouse, betrayed, tick);
                    if (Field(payload, 3).StartsWith("violencia", StringComparison.Ordinal))
                        Experience(world, unfaithful, LifeEventKind.Violence, betrayed, tick);
                    return;
                }
            case WorldEventKind.Evicted:
                {
                    long householdId = IdAt(payload, 0);
                    if (world.FindHousehold(new HouseholdId(householdId)) is not { } household) return;
                    foreach (var member in household.Members.OrderBy(m => m.Value))
                        Experience(world, member.Value, LifeEventKind.Evicted, 0, tick);
                    return;
                }
            case WorldEventKind.UnwedPregnancy:
                {
                    // AD-139: a vergonha da vila na mãe solteira e nos pais dela; deixada pelo pai, também o abandono
                    long motherId = IdAt(payload, 0), fatherId = IdAt(payload, 1);
                    string outcome = Field(payload, 2);
                    bool married = outcome == "casamento";
                    Experience(world, motherId, LifeEventKind.UnwedPregnancy, fatherId, tick, married ? 0.3 : 1.0);
                    if (outcome == "abandono") Experience(world, motherId, LifeEventKind.Abandoned, fatherId, tick, 0.8);
                    if (world.FindNpc(new NpcId(motherId)) is not { } mother) return;
                    double parents = world.FamilyRules.Unions.Intimacy.ParentShameScale * (married ? 0.4 : 1.0);
                    if (mother.MotherId is { } gm) Experience(world, gm.Value, LifeEventKind.ChildUnwedPregnancy, motherId, tick, parents);
                    if (mother.FatherId is { } gf) Experience(world, gf.Value, LifeEventKind.ChildUnwedPregnancy, motherId, tick, parents);
                    return;
                }
            case WorldEventKind.ServiceBegan:
                // #192: ir servir marca como um primeiro emprego, com quem manda na casa na lembrança
                Experience(world, IdAt(payload, 0), LifeEventKind.Hired, IdAt(payload, 1), tick);
                return;
            case WorldEventKind.DowryPaid:
                Experience(world, IdAt(payload, 1), LifeEventKind.AidReceived, IdAt(payload, 0), tick);
                Experience(world, IdAt(payload, 0), LifeEventKind.AidGiven, IdAt(payload, 1), tick);
                return;
            case WorldEventKind.VentureFounded or WorldEventKind.WorkplaceBankrupt when world.NeedsRules.Psyche.PersonalityOrDefault is { LifeShifts.Count: > 0 } life:
                // #150: o negócio próprio que abre, ou que quebra, muda quem o tem
                if (world.FindNpc(new NpcId(IdAt(payload, 1))) is { IsAlive: true } owner)
                    PersonalityMechanic.Live(owner, life, kind == WorldEventKind.VentureFounded ? life.VentureOpened : life.VentureFailed, 1);
                return;
            case WorldEventKind.AspirationEnded when world.NeedsRules.Aspirations is not null && Field(payload, 2) is "achieved" or "abandoned":
                bool achieved = Field(payload, 2) == "achieved";
                Experience(world, IdAt(payload, 0), achieved ? LifeEventKind.AspirationAchieved : LifeEventKind.AspirationAbandoned, 0, tick, 1.0,
                    achieved ? world.NeedsRules.Aspirations!.Achieved : world.NeedsRules.Aspirations!.Abandoned);
                return;
            case WorldEventKind.OrphanTakenIn:
            case WorldEventKind.ElderTakenIn: // #151: quem é acolhido guarda quem o acolheu
                Experience(world, IdAt(payload, 0), LifeEventKind.TakenIn, IdAt(payload, 1), tick);
                return;
            case WorldEventKind.DesignPrototyped when world.InventionRules is { } invention && Field(payload, 2) is "0" or "3":
                Experience(world, IdAt(payload, 0), LifeEventKind.InventionWorked, 0, tick, 1.0, invention.SuccessImpact);
                return;
            case WorldEventKind.PrototypeFailed when world.InventionRules is { } invention:
                Experience(world, IdAt(payload, 0), LifeEventKind.InventionFailed, 0, tick, Field(payload, 2) == "1" ? 0.6 : 1.0, invention.FailureImpact);
                return;
        }
    }

    /// <summary>Gancho para a fatia de doença: chamar quando alguém adoece (memória e medo) — também marca quem mora com ele.</summary>
    public static void OnFellIll(WorldState world, Npc sick, long tick)
    {
        if (!world.NeedsRules.Psyche.Enabled) return;
        PsycheMechanic.Experience(world, sick, LifeEventKind.FellIll, 0, tick);
        if (sick.Household is not { } id || world.FindHousehold(id) is not { } home) return;
        foreach (var member in home.Members.OrderBy(m => m.Value))
            if (member != sick.Id && world.FindNpc(member) is { IsAlive: true } other)
                PsycheMechanic.Experience(world, other, LifeEventKind.HouseholdMemberIll, sick.Id.Value, tick);
    }

    /// <summary>Fim de um jejum (fome em zero): se durou o bastante vira lembrança de fome, mais forte quanto mais longo.</summary>
    public static void OnHungerEpisodeEnded(WorldState world, Npc npc, long zeroSinceTick, long tick)
    {
        var rules = world.NeedsRules.Psyche;
        if (!rules.Enabled) return;
        long hours = tick - zeroSinceTick;
        if (hours < rules.FamineMinHours) return;
        double days = hours / (double)world.Calendar.HoursPerDay;
        PsycheMechanic.Experience(world, npc, LifeEventKind.Famine, 0, tick, Math.Min(1.6, 0.6 + 0.1 * days));
    }

    /// <summary>Quem morreu enluta cônjuge, pais, filhos, irmãos e amigos, cada um na medida do vínculo. Filhos e irmãos são
    /// achados numa passada pelos vivos: a morte é rara, então isso custa pouco por ano mesmo a milhares de NPCs.</summary>
    private static void Mourn(WorldState world, Npc dead, long tick, Scheduling.TickContext? ctx = null)
    {
        var rules = world.NeedsRules.Psyche;
        if (!rules.Enabled) return;
        long deadId = dead.Id.Value;
        var mourned = new SortedDictionary<long, (LifeEventKind Kind, double Scale)>();

        void Offer(Npc? who, LifeEventKind kind, double scale)
        {
            if (who is not { IsAlive: true } || who.Id == dead.Id) return;
            // #146: na família o afeto também pesa; sem vínculo registrado (o bebê, o irmão que mal conheceu) vale o parentesco
            if (kind != LifeEventKind.FriendDied && rules.GriefByAffectionOrDefault > 0
                && world.Relationships.TryGetValue(new RelationshipKey(who.Id, dead.Id), out var felt)) scale *= rules.ClosenessOf(felt.Affection);
            double current = mourned.TryGetValue(who.Id.Value, out var had) ? rules.ImpactOf(had.Kind).Salience * had.Scale : -1;
            if (rules.ImpactOf(kind).Salience * scale > current) mourned[who.Id.Value] = (kind, scale);
        }

        if (dead.Spouse is { } spouseId && world.FindNpc(spouseId) is { } spouse && spouse.Spouse == dead.Id)
            Offer(spouse, LifeEventKind.SpouseDied, 1.0);
        if (dead.MotherId is { } m) Offer(world.FindNpc(m), LifeEventKind.ChildDied, 1.0);
        if (dead.FatherId is { } f) Offer(world.FindNpc(f), LifeEventKind.ChildDied, 1.0);
        bool social = world.FamilyRules.Kin is not null; // #173: quem criou enluta como pai, e quem foi criado como filho
        if (social && Population.Family.Fatherhood.Role(world, dead) is { } reared) Offer(world.FindNpc(reared), LifeEventKind.ChildDied, 1.0);

        double namesakeGrief = world.FamilyRules.Names.NamesakeGriefScale;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.MotherId == dead.Id || other.FatherId == dead.Id
                || (social && other.SocialFather?.Father == dead.Id.Value && Population.Family.Fatherhood.Role(world, other) == dead.Id))
                Offer(other, LifeEventKind.ParentDied, 1.0);
            else if ((dead.MotherId is { } dm && other.MotherId == dm) || (dead.FatherId is { } df && other.FatherId == df))
                Offer(other, LifeEventKind.SiblingDied, 1.0);
            // AD-178: o neto xará carrega a memória do avô/avó de quem leva o nome (luto na escala do de amigo)
            else if (namesakeGrief > 0 && LivingWorld.Simulation.Population.Naming.NameBonds.IsNamesake(world, other, dead))
                Offer(other, LifeEventKind.FriendDied, namesakeGrief);
        }

        var targets = world.RelationshipTargetsOf(dead.Id);
        for (int i = 0; i < targets.Count; i++)
        {
            if (!world.Relationships.TryGetValue(new RelationshipKey(targets[i], dead.Id), out var bond)) continue;
            if (bond.Affection < rules.FriendAffectionForGrief) continue;
            Offer(world.FindNpc(targets[i]), LifeEventKind.FriendDied, bond.Affection / 100.0);
        }

        if (ctx is not null) DeathNews.Open(world, ctx, dead, mourned); // #144: quem não estava junto só sabe quando a notícia chega
        var byPower = Gossip.OwnPowerDeath(world, dead.Id); // #1158: a causa fica com quem o perdeu
        foreach (var (id, (kind, scale)) in mourned)
            if (world.FindNpc(new NpcId(id)) is { } mourner)
            {
                if (byPower is not null) Gossip.LearnDeath(world, mourner, byPower, dead.CurrentLocation, from: null, tick);
                PsycheMechanic.Experience(world, mourner, kind, deadId, tick, scale);
            }
    }

    private static void Experience(WorldState world, long npcId, LifeEventKind kind, long other, long tick, double scale = 1.0,
        LifeEventImpact? impact = null)
    {
        // AD-143: a pessoa 0 existe (os ids começam em 0); "ninguém" é campo ausente ou ilegível (Nobody = -1)
        if (npcId < 0 || !world.NeedsRules.Psyche.Enabled) return;
        if (world.FindNpc(new NpcId(npcId)) is { IsAlive: true } npc)
            PsycheMechanic.Experience(world, npc, kind, other, tick, scale, impact);
    }

    private static Npc? FindAt(WorldState world, string payload, int index)
    {
        long id = IdAt(payload, index);
        return id >= 0 ? world.FindNpc(new NpcId(id)) : null;
    }

    /// <summary>"Ninguém" no payload: campo ausente ou que não é número (antes era 0, e a pessoa 0 ficava sem lembrança).</summary>
    private const long Nobody = -1;

    private static long IdAt(string payload, int index) =>
        long.TryParse(Field(payload, index), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id >= 0 ? id : Nobody;

    private static string Field(string payload, int index)
    {
        int start = 0;
        for (int i = 0; i < index; i++)
        {
            int bar = payload.IndexOf('|', start);
            if (bar < 0) return "";
            start = bar + 1;
        }
        int end = payload.IndexOf('|', start);
        return end < 0 ? payload[start..] : payload[start..end];
    }
}
