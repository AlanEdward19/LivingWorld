using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Players;

/// <summary>O que o papel escolhido permite (AD-197t/t2, #220): quem é o parente, por quem o laço passa (<see cref="Via"/>), em que casa
/// a pessoa entra, quem seriam os pais e as idades em que o laço é possível (as que os pais podiam ter gerado, o cônjuge ainda livre,
/// menor só com quem cuide). <see cref="AncestorsOf"/>: quem não tem pais no registro e ganha pais já falecidos (o irmão, o tio ou o
/// cunhado de um fundador); <see cref="Partner"/>: com quem a pessoa casa (cônjuge, genro/nora, padrasto/madrasta, cunhado pelo irmão);
/// <see cref="ChildOf"/>: de quem a pessoa passa a ser pai ou mãe (o sogro). Só lê; nada aqui muda o mundo.</summary>
internal sealed record RolePlan(Npc? Anchor, IReadOnlyList<Npc> Parents, IReadOnlyList<int> Ages, Household? Home, Npc? Via = null,
    Npc? AncestorsOf = null, Npc? Partner = null, Npc? ChildOf = null);

/// <summary>Quem é filho de quem, pelos pais registrados (<see cref="Npc.MotherId"/>/<see cref="Npc.FatherId"/>): o elo de toda a
/// genealogia do criador (neto, sobrinho, tio, primo). Montado por pedido, numa varredura; ninguém guarda.</summary>
public sealed class KinIndex
{
    private static readonly List<Npc> None = [];
    private readonly Dictionary<long, List<Npc>> _children = [];
    private readonly WorldState _world;

    private KinIndex(WorldState world)
    {
        _world = world;
        foreach (var npc in world.Npcs)
        {
            if (npc.MotherId is { } mother) Add(mother.Value, npc);
            if (npc.FatherId is { } father) Add(father.Value, npc);
        }
    }

    public static KinIndex Of(WorldState world) => new(world);

    private void Add(long parent, Npc child)
    {
        if (!_children.TryGetValue(parent, out var list)) _children[parent] = list = [];
        list.Add(child);
    }

    public IReadOnlyList<Npc> ChildrenOf(NpcId parent) => _children.TryGetValue(parent.Value, out var list) ? list : None;

    /// <summary>Irmãos (inteiros ou meios): quem divide ao menos um pai registrado.</summary>
    public IEnumerable<Npc> SiblingsOf(Npc person)
    {
        var seen = new HashSet<long> { person.Id.Value };
        foreach (var parent in new[] { person.MotherId, person.FatherId })
            if (parent is { } id)
                foreach (var child in ChildrenOf(id))
                    if (seen.Add(child.Id.Value)) yield return child;
    }

    /// <summary>Os pais de <paramref name="person"/> que ainda estão no registro do mundo.</summary>
    public IEnumerable<Npc> ParentsOf(Npc person)
    {
        foreach (var parent in new[] { person.MotherId, person.FatherId })
            if (parent is { } id && _world.FindNpc(id) is { } found) yield return found;
    }

    /// <summary>O cônjuge registrado de <paramref name="person"/> (vivo ou morto), se ainda está no registro.</summary>
    public IEnumerable<Npc> SpouseOf(Npc person)
    {
        if (person.Spouse is { } id && _world.FindNpc(id) is { } found) yield return found;
    }
}

/// <summary>As regras dos laços do criador de personagem. Filho, neto, sobrinho e primo nascem de pais que existem (<c>ViaId</c>:
/// o filho do parente, o irmão dele, o tio ou a tia dele), que podiam tê-lo gerado na idade pedida (janela fértil, vivos ao
/// nascimento); irmão, tio e cunhado pelo cônjuge dividem os pais registrados (de quem se escolheu, do pai ou da mãe dele, do cônjuge
/// dele) e, sem pais no registro, o motor registra pais já falecidos e coerentes (#220, decisão do dono: <see cref="CharacterAncestry"/>).
/// O enteado é filho só do cônjuge; o sogro preenche o pai ou a mãe que falta no registro do cônjuge. Cônjuge, genro/nora,
/// padrasto/madrasta e cunhado pelo irmão casam de verdade com alguém livre que aceite (a regra do cortejo). Criança (a partir de
/// <see cref="MinMinorAge"/>, o bebê incluído) só entra onde há adulto vivo que cuide, e o bebê de colo, com quem o amamente.</summary>
internal static class CharacterRoles
{
    /// <summary>Menor idade que o criador admite: o bebê (#220), numa casa com quem cuide e, no colo, com quem amamente.</summary>
    public const int MinMinorAge = 0;

    /// <summary>A idade a partir da qual a criança anda e fala o bastante para o jogador conduzir o dia (antes, o tempo da criança
    /// pequena corre por ela: <see cref="PlayerService.Grow"/>).</summary>
    public const int PlayableAge = 6;

    private static Result<RolePlan> Refuse(string reason) => Result<RolePlan>.Fail($"{PlayerCommands.Conflict} {reason}");

    private static IReadOnlyList<Npc> Couple(WorldState world, Npc person) =>
        person.Spouse is { } id && world.FindNpc(id) is { IsAlive: true } spouse ? [person, spouse] : [person];

    private static bool LivesIn(Npc npc, City city) => npc.IsAlive && npc.City == city.Id && npc.DisappearedAtTick is null;

    public static Result<RolePlan> Plan(WorldState world, City city, CharacterRole role, KinIndex? kin = null)
    {
        int max = world.PopulationRules.LifeTable.MaxLongevityYears - 1;
        var adults = Enumerable.Range(MaterializationPrior.AdultYears, Math.Max(0, max - MaterializationPrior.AdultYears + 1)).ToList();
        if (!CharacterRole.Kinds.Contains(role.Kind)) return Refuse($"papel desconhecido: {role.Kind}");
        if (role.Kind == CharacterRole.Newcomer)
        {
            if (role.FromCityId is { } from && (from == city.Id.Value || world.FindCity(new CityId(from)) is null))
                return Refuse("a cidade de origem do recém-chegado não existe ou é a própria cidade de destino");
            return Result<RolePlan>.Ok(new RolePlan(null, [], adults, null));
        }

        var anchor = role.RelativeId is { } id ? world.FindNpc(new NpcId(id)) : null;
        if (anchor is null || !anchor.IsAlive) return Refuse("o parente escolhido não existe ou não está vivo");
        if (anchor.City != city.Id || anchor.DisappearedAtTick is not null)
            return Refuse($"{anchor.Name} não vive em {city.Name} agora");
        var anchorHome = anchor.Household is { } h ? world.FindHousehold(h) : null;

        switch (role.Kind)
        {
            case CharacterRole.Relative:
                return Result<RolePlan>.Ok(new RolePlan(anchor, [], adults, anchorHome));
            case CharacterRole.Spouse:
                return Marrying(world, anchor, anchor, adults);
            case CharacterRole.ParentInLaw:
                return ParentInLaw(world, city, anchor, anchorHome, adults);
        }

        kin ??= KinIndex.Of(world);
        bool throughSpouse = role.Kind == CharacterRole.SiblingInLaw && role.ViaId is { } viaId && anchor.Spouse?.Value == viaId;
        if (role.Kind is CharacterRole.ChildInLaw or CharacterRole.StepParent || role.Kind == CharacterRole.SiblingInLaw && !throughSpouse)
        {
            var picked = ViaOf(world, city, role, anchor, kin);
            if (!picked.IsSuccess) return Result<RolePlan>.Fail(picked.Error!);
            var married = Marrying(world, anchor, picked.Value!, adults);
            return married.IsSuccess ? Result<RolePlan>.Ok(married.Value! with { Via = picked.Value }) : married;
        }

        Npc? via = null, ancestorsOf = null;
        IReadOnlyList<Npc> parents;
        Household? careHome;
        if (role.Kind == CharacterRole.Child)
        {
            parents = Couple(world, anchor);
            careHome = anchorHome;
        }
        else if (role.Kind == CharacterRole.StepChild)
        {
            if (anchor.Spouse is not { } spouseId || world.FindNpc(spouseId) is not { IsAlive: true } spouse)
                return Refuse($"{anchor.Name} não tem cônjuge vivo: enteado é filho só do cônjuge");
            if (!LivesIn(spouse, city)) return Refuse($"{spouse.Name} não vive em {city.Name} agora");
            via = spouse;
            parents = [spouse];
            careHome = anchorHome;
        }
        else if (role.Kind is CharacterRole.Grandchild or CharacterRole.Nephew or CharacterRole.Cousin)
        {
            var picked = ViaOf(world, city, role, anchor, kin);
            if (!picked.IsSuccess) return Result<RolePlan>.Fail(picked.Error!);
            via = picked.Value!;
            parents = Couple(world, via);
            careHome = via.Household is { } viaHome ? world.FindHousehold(viaHome) : null;
        }
        else // irmão (pais do parente), tio (pais do pai ou da mãe dele) e cunhado pelo cônjuge (pais do cônjuge dele)
        {
            var of = anchor;
            if (role.Kind is CharacterRole.Uncle or CharacterRole.SiblingInLaw)
            {
                var picked = ViaOf(world, city, role, anchor, kin);
                if (!picked.IsSuccess) return Result<RolePlan>.Fail(picked.Error!);
                via = of = picked.Value!;
            }
            var found = new List<Npc>();
            foreach (var parentId in new[] { of.MotherId, of.FatherId })
            {
                if (parentId is null) continue;
                if (world.FindNpc(parentId.Value) is not { } parent)
                    return Refuse($"os pais de {of.Name} já saíram do registro vivo do mundo");
                found.Add(parent);
            }
            if (found.Count == 0) ancestorsOf = of; // #220: o motor registra pais já falecidos (CharacterAncestry)
            parents = found;
            careHome = anchorHome;
        }

        bool minorsOk = role.Kind != CharacterRole.Uncle && careHome is not null && HasCaringAdult(world, careHome);
        var candidates = minorsOk ? Enumerable.Range(MinMinorAge, Math.Max(0, max - MinMinorAge + 1)) : adults;
        var ages = candidates
            .Where(a => ancestorsOf is { } orphan ? CharacterAncestry.Fits(world, orphan, a) : parents.All(p => CouldHaveFathered(world, p, a)))
            .Where(a => !CharacterNursing.IsNurslingAge(world, a) || ancestorsOf is null && CharacterNursing.CanBeNursed(world, careHome, parents))
            .ToList();
        if (ages.Count == 0)
            return Refuse(ancestorsOf is { } none
                ? $"os pais de {none.Name} não estão no registro e uma mãe só tem filhos dos {world.PopulationRules.FertilityMinAge} aos {world.PopulationRules.FertilityMaxAge} anos: nenhuma idade possível agora"
                : $"{anchor.Name} e os parentes por onde o laço passa não podem ter gerado outra pessoa agora (idade dos pais)");
        return Result<RolePlan>.Ok(new RolePlan(anchor, parents, ages, careHome, via, ancestorsOf));
    }

    /// <summary>Casar com <paramref name="partner"/> (o próprio parente, um filho dele, o pai ou a mãe dele, um irmão dele): a pessoa
    /// tem de estar livre, sem cortejo e adulta; a aceitação (a regra do cortejo) se mede com a pessoa montada (<see cref="SpouseAccepts"/>).</summary>
    private static Result<RolePlan> Marrying(WorldState world, Npc anchor, Npc partner, IReadOnlyList<int> adults)
    {
        if (!CourtshipSystem.IsSingle(partner, world) || partner.CourtingWith is not null)
            return Refuse($"{partner.Name} não está livre para casar");
        if (world.LifeStageRules.LifeStageOf(partner.AgeYears(world.CurrentDate)) is not (LifeStage.Adult or LifeStage.Elder))
            return Refuse($"{partner.Name} ainda não é adulto para casar");
        return Result<RolePlan>.Ok(new RolePlan(anchor, [], adults, null, Partner: partner));
    }

    /// <summary>O sogro ou a sogra: pai ou mãe do cônjuge vivo do parente, no lugar que falta no registro dele (quem já tem pai e mãe
    /// registrados não ganha outro). A idade é a de quem podia tê-lo gerado; mora na casa do casal.</summary>
    private static Result<RolePlan> ParentInLaw(WorldState world, City city, Npc anchor, Household? anchorHome, IReadOnlyList<int> adults)
    {
        if (anchor.Spouse is not { } spouseId || world.FindNpc(spouseId) is not { IsAlive: true } spouse)
            return Refuse($"{anchor.Name} não tem cônjuge vivo: sogro ou sogra é pai ou mãe do cônjuge");
        if (!LivesIn(spouse, city)) return Refuse($"{spouse.Name} não vive em {city.Name} agora");
        var free = FreeParentSexes(spouse);
        if (free.Count == 0) return Refuse($"{spouse.Name} já tem pai e mãe registrados: não cabe outro sogro ou sogra");
        int childAge = YearsSince(spouse.BirthDate, world.CurrentDate);
        var ages = adults.Where(a => free.Any(sex => CouldBeParentAt(world, sex, a, childAge))).ToList();
        if (ages.Count == 0) return Refuse($"ninguém vivo agora teria idade para ser pai ou mãe de {spouse.Name}");
        return Result<RolePlan>.Ok(new RolePlan(anchor, [], ages, anchorHome, Via: spouse, ChildOf: spouse));
    }

    /// <summary>Os sexos cujo lugar de pai ou mãe está vazio no registro de <paramref name="person"/>.</summary>
    public static IReadOnlyList<Sex> FreeParentSexes(Npc person)
    {
        var free = new List<Sex>(2);
        if (person.MotherId is null) free.Add(Sex.Female);
        if (person.FatherId is null) free.Add(Sex.Male);
        return free;
    }

    /// <summary>Quem tem <paramref name="age"/> anos e é do sexo <paramref name="sex"/> podia ter gerado alguém de <paramref name="childAge"/>.</summary>
    public static bool CouldBeParentAt(WorldState world, Sex sex, int age, int childAge) =>
        age - childAge >= 0 && world.PopulationRules.IsMarriageableAge(sex, age - childAge);

    /// <summary>Criança só mora onde há um adulto vivo para cuidar: a dependência que vale para toda criança.</summary>
    private static bool HasCaringAdult(WorldState world, Household home) =>
        home.Members.Any(m => world.FindNpc(m) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= MaterializationPrior.AdultYears);

    /// <summary>Por quem o laço passa: neto (um filho do parente), sobrinho (um irmão dele), primo (um irmão do pai ou da mãe dele),
    /// tio (o pai ou a mãe dele), cunhado (o cônjuge dele ou um irmão dele), genro/nora (um filho dele), padrasto/madrasta (o pai ou a
    /// mãe dele). O escolhido (<c>ViaId</c>) tem de ter esse parentesco registrado e, salvo no tio, viver na cidade.</summary>
    private static Result<Npc> ViaOf(WorldState world, City city, CharacterRole role, Npc anchor, KinIndex kin)
    {
        if (role.ViaId is not { } id)
            return Result<Npc>.Fail($"{PlayerCommands.Conflict} escolha por qual parente o laço passa (ViaId)");
        var via = ViaCandidates(role.Kind, anchor, kin).FirstOrDefault(c => c.Id.Value == id);
        if (via is null)
            return Result<Npc>.Fail($"{PlayerCommands.Conflict} esse parente não tem o parentesco registrado com {anchor.Name} para esse laço");
        if (role.Kind != CharacterRole.Uncle && !LivesIn(via, city))
            return Result<Npc>.Fail($"{PlayerCommands.Conflict} {via.Name} não vive em {city.Name} agora: o laço precisa de quem viva na cidade");
        return Result<Npc>.Ok(via);
    }

    /// <summary>Os possíveis parentes de passagem (sem checar vida nem cidade): filhos do parente (neto, genro/nora), irmãos dele
    /// (sobrinho), irmãos de seus pais (primo), seus pais (tio, padrasto/madrasta), o cônjuge e os irmãos dele (cunhado).</summary>
    public static IEnumerable<Npc> ViaCandidates(string kind, Npc anchor, KinIndex kin) => kind switch
    {
        CharacterRole.Grandchild or CharacterRole.ChildInLaw => kin.ChildrenOf(anchor.Id),
        CharacterRole.Nephew => kin.SiblingsOf(anchor),
        CharacterRole.Cousin => kin.ParentsOf(anchor).SelectMany(p => kin.SiblingsOf(p)).DistinctBy(n => n.Id.Value),
        CharacterRole.Uncle or CharacterRole.StepParent => kin.ParentsOf(anchor),
        CharacterRole.SiblingInLaw => kin.SpouseOf(anchor).Concat(kin.SiblingsOf(anchor)),
        _ => [],
    };

    /// <summary>O pai ou a mãe podia ter gerado alguém que hoje tem <paramref name="childAge"/> anos: estava na idade fértil do mundo
    /// ao nascimento dela e ainda vivo nessa hora.</summary>
    private static bool CouldHaveFathered(WorldState world, Npc parent, int childAge)
    {
        var now = world.CurrentDate;
        int atBirth = YearsSince(parent.BirthDate, now) - childAge;
        if (atBirth < 0 || !world.PopulationRules.IsMarriageableAge(parent.Sex, atBirth)) return false;
        return parent.DeathDate is not { } died || died >= now.AddYears(-childAge);
    }

    public static int YearsSince(WorldDate from, WorldDate now) => (int)((now.TotalHours - from.TotalHours) / now.Calendar.HoursPerYear);

    /// <summary>O cônjuge aceita? A mesma regra do cortejo: sem parentesco próximo, na idade de casar, e cada um quer o outro (a
    /// preferência dele pesa a aparência, a idade, a saúde, os bens e o nome) acima da exigência dele. Recusa diz o motivo.</summary>
    public static Result<Unit> SpouseAccepts(WorldState world, Npc anchor, Npc person)
    {
        var now = world.CurrentDate;
        var rules = world.PopulationRules;
        if (CourtshipSystem.Reject(world, anchor, person, now, rules, null) is { } reason)
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} {anchor.Name} não pode casar com essa pessoa: " + reason switch
            {
                CourtshipRejectionReason.Incesto => "são parentes próximos",
                CourtshipRejectionReason.ForaDaFaixaEtaria => "o sexo ou a idade não permitem o casamento",
                _ => reason.ToString(),
            });
        var familyRules = world.FamilyRules;
        double wanted = CourtshipSystem.Preference(anchor, person, null, familyRules, rules, now)
            * CourtshipSystem.RegardSignal(world, person, now.TotalHours);
        if (familyRules.Names.NameSignalOnAcceptance) wanted *= CourtshipSystem.NameSignal(world, anchor, person, familyRules, null);
        if (wanted < CourtshipSystem.ThresholdOf(world, anchor))
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} {anchor.Name} não aceita: sem afinidade com essa pessoa");
        return Result<Unit>.Ok(Unit.Value);
    }
}
