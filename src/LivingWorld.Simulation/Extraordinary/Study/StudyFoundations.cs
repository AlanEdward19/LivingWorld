using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;
using City = LivingWorld.Domain.Cities.City;
using CityBounds = LivingWorld.Domain.Cities.Spatial.CityBounds;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: escolas que caem e escolas que nascem, em qualquer mundo com estudo de poder. A que perde o prédio (fogo, tempestade, poder, ataque do círculo) fecha até o
/// conserto, e os alunos mudam; onde falta vaga, quem sabe e se importa funda outra com o dinheiro dele e das famílias. As escolas do dado não mudam: o que mudou mora no livro.</summary>
internal static class StudyFoundations
{
    private const int RaidHour = 2, OpenHour = 7, FoundHour = 12;
    private const int ChildYears = 11, GrownYears = 18, TeachPm = 300, Full = 1000, MendedPm = 300, DefaultSize = 14, Occupants = 8;

    // --- as escolas de agora: as do dado, sem as turmas das caídas, e as fundadas ---

    internal static PowerStudyRules Effective(StudyLedger book, PowerStudyRules rules)
    {
        if (book.Effective is { } known && ReferenceEquals(book.EffectiveOf, rules)) return known;
        var commons = book.Commons!;
        bool Down(string id) => commons.Fallen?.Contains(id) == true;
        var before = rules.Society ?? new StudySociety([], []);
        var opened = (commons.Founded ?? []).Where(f => f.Opened).ToList();
        var schools = before.Schools.Select(s => Down(s.Id) ? s with { Ruined = true } : s)
            .Concat(opened.Select(f => new StudySchool(f.Id, f.Name, f.Place, "", f.Houses, f.Classes.ConvertAll(c => c.Id)) { City = f.City, Ruined = Down(f.Id) })).ToList();
        // a turma da escola fundada chama antes da turma de todos: o aluno dela vai à dela
        var classes = opened.Where(f => !Down(f.Id)).SelectMany(f => f.Classes.Select(c => c with { Place = f.Place }))
            .Concat(rules.Classes.Where(c => before.OwnerOf(c.Id) is not { } owner || !Down(owner.Id))).ToList();
        (book.EffectiveOf, book.Effective) = (rules, rules with { Classes = classes, Society = before with { Schools = schools } });
        return book.Effective;
    }

    /// <summary>Devolve verdadeiro se alguma escola caiu, reabriu ou nasceu: quem lê as regras lê de novo.</summary>
    internal static bool Hourly(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk, long hour)
    {
        bool changed = Settle(world);
        if (changed) rules = StudyPeople.Rules(world)!;
        changed |= Watch(world, ctx, rules, folk);
        if (hour == RaidHour && rules.Society is { Circle: { RaidPm: > 0 } circle, Council: { } council }) Raid(world, ctx, rules, circle, council, folk);
        if (hour == OpenHour) changed |= Open(world, ctx, folk);
        if (hour == FoundHour && StudySocietyLife.Day(world, ctx) % world.Calendar.DaysPerMonth == 0) Needed(world, ctx, rules, folk);
        return changed;
    }

    private static void Changed(WorldState world)
    {
        world.PowerStudy!.Effective = null;
        world.TouchPowerStudy();
    }

    /// <summary>A cidade da escola fundada é a do lugar dela, mesmo depois de uma fusão ou de uma divisão.</summary>
    private static bool Settle(WorldState world)
    {
        bool moved = false;
        foreach (var school in world.PowerStudy?.Commons?.Founded ?? [])
        {
            var at = (school.Workplace >= 0 ? world.FindWorkplace(new WorkplaceId(school.Workplace))?.City : null) ?? new CityId(Guid.Parse(school.City));
            if (world.FindActiveCity(at) is not { } city || city.Id.ToString() == school.City) continue;
            school.City = city.Id.ToString();
            moved = true;
        }
        if (moved) Changed(world);
        return moved;
    }

    /// <summary>O lugar é de uma escola fundada no jogo, e não das do dado.</summary>
    internal static bool IsFounded(WorldState world, Workplace place) => world.PowerStudy?.Commons?.Founded?.Exists(f => f.Workplace == place.Id.Value) == true;

    /// <summary>Dá para ter aula num lugar deste tipo nesta cidade: há um de pé, ou nunca houve prédio e a turma se reúne no largo.</summary>
    internal static bool Stands(WorldState world, int type, CityId city)
    {
        bool any = false;
        foreach (var place in world.Workplaces)
        {
            if (type <= 0 || place.LocationType.Id != type || place.City != city || place.Building is null || place.Closed || IsFounded(world, place)) continue;
            if (HurtPm(world, place) < Full) return true;
            any = true;
        }
        return !any;
    }

    // --- cair e reabrir ---

    /// <summary>Os lugares com prédio em que a escola funciona; vazio para a que se reúne ao ar livre (essa não cai).</summary>
    private static List<Workplace> Halls(WorldState world, StudySchool school)
    {
        if (school.Place < 0) return world.FindWorkplace(new WorkplaceId(-school.Place)) is { Building: not null } own ? [own] : [];
        var halls = new List<Workplace>();
        foreach (var place in world.Workplaces) if (school.Place > 0 && place.LocationType.Id == school.Place && place.Building is not null && !place.Closed && !IsFounded(world, place)) halls.Add(place);
        return halls;
    }

    /// <summary>O estrago do prédio (‰), por golpe ou por fogo; inteiro no chão se ele já não existe.</summary>
    internal static int HurtPm(WorldState world, Workplace hall)
    {
        if (hall.Building is not { } id) return 0;
        if (world.FindBuilding(id) is not { } building) return Full;
        int burnt = world.Fire?.DamageOf(id.Value) ?? 0;
        return Math.Max(building.DamagePm, burnt >= (world.FireRules?.RuinPm ?? Full + 1) ? Full : burnt);
    }

    private static bool Watch(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        if (rules.Society is not { } society) return false;
        bool changed = false;
        foreach (var school in society.Schools)
        {
            var halls = Halls(world, school);
            if (halls.Count == 0) continue;
            int hurt = halls.Min(h => HurtPm(world, h));
            if (!school.Ruined && hurt >= Full) Fall(world, ctx, rules, school, halls[0], folk);
            else if (school.Ruined && hurt <= MendedPm)
            {
                StudySocietyLife.Commons(world).Fallen!.Remove(school.Id);
                StudySocietyLife.Tell(world, ctx, $"{school.Name} foi reerguida e abriu as portas de novo.");
            }
            else continue;
            Changed(world);
            changed = true;
        }
        return changed;
    }

    private static void Fall(WorldState world, TickContext ctx, PowerStudyRules rules, StudySchool school, Workplace hall, List<Npc> folk)
    {
        (StudySocietyLife.Commons(world).Fallen ??= []).Add(school.Id);
        int leaves = rules.Classes.Where(c => school.Classes.Contains(c.Id, StringComparer.Ordinal)).Select(c => c.ToAgeYears).DefaultIfEmpty(GrownYears).Max();
        foreach (var npc in folk)
        {
            if (StudyPeople.Of(world, npc.Id)?.School != school.Id) continue;
            PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(40, Grief: 0.4));
            bool pupil = npc.AgeYears(world.CurrentDate) <= leaves;
            if (pupil) (StudyPeople.Edit(world, npc.Id).School, StudyPeople.Edit(world, npc.Id).House) = (null, null); // muda para outra na próxima chamada; quem já se formou segue sendo dela
            StudySocietyLife.Notify(world, npc, $"{school.Name} veio abaixo.{(pupil ? " Você vai precisar de outra escola." : "")}");
        }
        ctx.LogEvent(WorldEventKind.PowerSchoolFell, $"{school.Id}|{hall.Building?.Value}", StudySystem.SystemName);
        StudySocietyLife.Tell(world, ctx, $"{school.Name} veio abaixo. Os alunos estão sem escola até alguém os receber.");
    }

    /// <summary>De madrugada, o círculo pode ir contra uma escola: a força dele contra a de quem se formou lá e mora perto. Vencendo, ela cai; de um jeito ou de outro, quem o viu acusa.</summary>
    internal static void Raid(WorldState world, TickContext ctx, PowerStudyRules rules, StudyCircle circle, StudyCouncil council, List<Npc> folk)
    {
        var luck = ctx.OneShot($"study-raid-{ctx.CurrentTick}");
        if (council.Forbidden.Count == 0 || luck.NextDouble() * 1000 * world.Calendar.DaysPerMonth >= circle.RaidPm) return;
        foreach (var school in rules.Society!.Schools)
        {
            if (school.Ruined || Halls(world, school).Find(h => HurtPm(world, h) < Full) is not { } hall || world.FindBuilding(hall.Building!.Value) is not { } building) continue;
            var raiders = folk.FindAll(n => StudyPeople.Of(world, n.Id)?.Circle == true && n.ControllerId is null && n.City == hall.City && !world.IsHeld(n.Id));
            if (raiders.Count < 2) continue; // sozinho ninguém ataca uma escola
            var guards = folk.Where(n => n.City == hall.City && StudyPeople.Of(world, n.Id) is { Circle: false } page && page.School == school.Id && n.AgeYears(world.CurrentDate) >= GrownYears && !world.IsHeld(n.Id))
                .OrderByDescending(n => Best(world, n)).ThenBy(n => n.Id.Value).Take(3).ToList();
            double attack = raiders.Sum(n => 100.0 + council.Forbidden.Max(f => StudyPeople.Skill(world, n.Id, f)) + StudyLegends.Help(world, n.Id)), defence = guards.Sum(n => 50.0 + Best(world, n) / 2.0 + StudyLegends.Help(world, n.Id));
            bool won = luck.NextDouble() * (attack + defence) < attack;
            foreach (var npc in raiders)
            {
                StudyPeople.Edit(world, npc.Id).Taint++;
                if (guards.Count > 0 && luck.NextDouble() < 0.4) StudyCouncils.Accuse(world, ctx, council, npc, council.Forbidden[0], guards.Count);
            }
            StudySocietyLife.Tell(world, ctx, won ? $"{circle.Name} atacou {school.Name} de madrugada." : $"{circle.Name} atacou {school.Name} de madrugada, e foi posto para correr.");
            // quem levou a melhor fica com a arma do outro lado
            foreach (var loser in won ? guards : raiders)
                if (StudyLegends.AtStake(world, loser) is { } stake && (won ? raiders : guards).OrderByDescending(n => Best(world, n)).ThenBy(n => n.Id.Value).FirstOrDefault() is { } best) StudyLegends.Won(world, ctx, best, loser, stake);
            if (won) StructureDamage.Hurt(world, ctx, building, Full, raiders[0].Id.Value, StudySystem.SystemName);
            return;
        }
    }

    private static int Best(WorldState world, Npc npc) => StudyPeople.Of(world, npc.Id) is { Skill.Count: > 0 } page ? page.Skill.Values.Max() : 0;

    // --- fundar ---

    private static StudyFounding Terms(PowerStudyRules rules) => rules.Society?.Founding ?? StudyFounding.Default;

    /// <summary>Uma vez por mês, em cada cidade: há criança do povo sem vaga e alguém que possa ensinar?</summary>
    internal static void Needed(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        if (Terms(rules) is not { Pupils: > 0 } terms) return;
        foreach (var city in folk.Select(n => n.City).Distinct().OrderBy(c => c.Value).ToList())
        {
            var children = Unserved(world, rules, folk, city);
            if (children.Count < terms.Pupils) continue;
            foreach (var founder in folk.Where(n => n.City == city && n.ControllerId is null && n.CurrentAction != ActionType.Travel && StudyPeople.Of(world, n.Id)?.Circle != true && n.Personality.Altruism + n.Personality.Ambition >= 90)
                .OrderByDescending(n => n.Personality.Altruism + n.Personality.Ambition).ThenBy(n => n.Id.Value))
                if (Refusal(world, rules, founder) is null && Found(world, ctx, rules, founder, children) is null) break;
        }
    }

    /// <summary>As crianças do povo desta cidade que não cabem nas escolas de pé (nem nas que estão em obra): primeiro quem não tem nenhuma.</summary>
    internal static List<Npc> Unserved(WorldState world, PowerStudyRules rules, List<Npc> folk, CityId city)
    {
        string here = city.ToString();
        var near = (rules.Society?.Schools ?? []).Where(s => !s.Ruined && (s.City is null ? Stands(world, s.Place, city) : s.City == here)).ToList(); // a do dado recebe de qualquer cidade, menos daquela em que o prédio dela caiu
        int room = near.Sum(s => rules.Classes.Where(c => s.Classes.Contains(c.Id, StringComparer.Ordinal)).Select(c => c.Size).DefaultIfEmpty(DefaultSize).Min())
            + rules.Classes.Where(c => rules.Society?.OwnerOf(c.Id) is null && c.FromAgeYears < GrownYears && Stands(world, c.Place, city)).Select(c => c.Size).DefaultIfEmpty(0).Min() // e a turma aberta a todos
            + (world.PowerStudy!.Commons?.Founded?.Where(f => !f.Opened && f.City == here).Sum(_ => DefaultSize) ?? 0);
        var children = folk.FindAll(n => n.City == city && n.AgeYears(world.CurrentDate) is >= ChildYears and < GrownYears);
        return children.OrderByDescending(n => StudyPeople.Of(world, n.Id)?.School is not { } id || !near.Exists(s => s.Id == id)).ThenByDescending(n => n.Id.Value).Take(Math.Max(0, children.Count - room)).ToList();
    }

    /// <summary>As turmas que esta pessoa sabe dar: as da escola do dado que ela melhor domina; num mundo sem turma nenhuma, uma com tudo o que não é proibido.</summary>
    private static List<StudyClass> Teaches(WorldState world, PowerStudyRules rules, Npc npc)
    {
        var known = world.Extraordinary.Study!;
        int Mean(StudyClass c) => c.Teaches.Count == 0 ? 0 : (int)c.Teaches.Average(t => StudyPeople.Skill(world, npc.Id, t));
        var models = (known.Society?.Schools ?? []).Select(s => known.Classes.Where(c => s.Classes.Contains(c.Id, StringComparer.Ordinal)).ToList()).Append([.. known.Classes.Where(c => known.Society?.OwnerOf(c.Id) is null)])
            .Where(m => m.Count > 0).ToList();
        if (models.Count == 0)
            models.Add([new StudyClass("estudo", "Estudo", [0, 2], 16, 2, 0, [.. known.Spells.Where(s => !StudyCouncils.Forbidden(known.Society, s.Power)).Select(s => s.Power)], ChildYears, 24, DefaultSize, 45)]);
        return models.Select(m => m.FindAll(c => Mean(c) >= TeachPm)).OrderByDescending(m => m.Sum(Mean)).First(); // no empate, a primeira do dado
    }

    /// <summary>Por que esta pessoa não pode fundar uma escola agora; nulo se pode.</summary>
    internal static string? Refusal(WorldState world, PowerStudyRules rules, Npc npc)
    {
        var terms = Terms(rules);
        if (terms.Pupils == 0) return "aqui ninguém funda escola";
        if (npc.AgeYears(world.CurrentDate) < terms.FromAgeYears) return $"é preciso ter {terms.FromAgeYears} anos";
        if (world.IsHeld(npc.Id)) return "você não pode agora";
        if (world.PowerStudy!.Commons?.Founded?.Exists(f => f.Founder == npc.Id.Value && world.PowerStudy.Commons.Fallen?.Contains(f.Id) != true) == true) return "você já tem uma escola";
        return Teaches(world, rules, npc).Count == 0 ? "você ainda não sabe o bastante para ensinar" : null;
    }

    /// <summary>Paga a obra e a começa: o jogador, do bolso; o morador, com metade do que tem e a ajuda das famílias. O motivo, se não dá.</summary>
    internal static string? Found(WorldState world, TickContext ctx, PowerStudyRules rules, Npc founder, List<Npc> children)
    {
        var terms = Terms(rules);
        var purse = new List<(Npc Who, long Amount)> { (founder, Math.Min(terms.Cost, founder.ControllerId is null ? founder.Wallet.Amount / 2 : founder.Wallet.Amount)) };
        if (founder.ControllerId is null)
            foreach (var parent in children.SelectMany(c => c.Household is { } h && world.FindHousehold(h) is { } home ? home.Members : []).Distinct().OrderBy(id => id.Value).Select(world.FindNpc).OfType<Npc>())
                if (parent.IsAlive && parent.ControllerId is null && parent.Id != founder.Id && parent.AgeYears(world.CurrentDate) >= GrownYears)
                    purse.Add((parent, Math.Min(parent.Wallet.Amount / 4, terms.Cost - purse.Sum(p => p.Amount))));
        if (purse.Sum(p => p.Amount) < terms.Cost) return $"faltam moedas (são {terms.Cost})";
        if (world.FindActiveCity(founder.City) is not { } city) return "não há cidade aqui";
        foreach (var (who, amount) in purse) if (amount > 0) who.TryDebitWallet(new Money(amount));
        city.CreditTreasury(new Money(terms.Cost)); // o lote e a obra, à cidade
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: terms.Cost, spending: 0);

        var commons = StudySocietyLife.Commons(world);
        var all = commons.Founded ??= [];
        string id = $"escola-{(all.Count + 1).ToString(CultureInfo.InvariantCulture)}";
        while (rules.Society?.School(id) is not null) id += "b"; // o dado já usa este nome
        string name = $"Escola {founder.FamilyName ?? founder.GivenName}";
        if (all.Exists(f => f.Name == name) || rules.Society?.Schools.Any(s => s.Name == name) == true) name = $"Escola {founder.Name}";
        var traits = Traits.OrderByDescending(t => StudySocietyLife.Trait(founder, t)).Take(2).ToList();
        string[] halls = [$"Casa de {founder.GivenName}", $"Casa de {(purse.Skip(1).OrderByDescending(p => p.Amount).FirstOrDefault().Who ?? children.FirstOrDefault())?.GivenName ?? "Fora"}"];
        if (halls[0] == halls[1]) halls[1] = "Casa de Fora";
        all.Add(new StudyFounded
        {
            Id = id,
            Name = name,
            City = founder.City.ToString(),
            Founder = founder.Id.Value,
            OpensTick = ctx.CurrentTick + (long)terms.BuildDays * world.Calendar.HoursPerDay,
            Houses = [.. halls.Select((h, i) => new StudyHouse($"{id}-{i + 1}", h, traits[i], ""))],
            Classes = [.. Teaches(world, rules, founder).Select(c => c with { Id = $"{id}:{c.Id}" })],
        });
        world.TouchPowerStudy();
        StudySocietyLife.Tell(world, ctx, $"{founder.Name} vai abrir uma escola: {name}. A obra leva {terms.BuildDays} dias.", founder);
        return null;
    }

    private static readonly string[] Traits = ["ambition", "loyalty", "openness", "impulsivity", "extroversion", "conscientiousness"];

    private static bool Open(WorldState world, TickContext ctx, List<Npc> folk)
    {
        if (world.PowerStudy?.Commons?.Founded is not { } founded) return false;
        bool any = false;
        foreach (var school in founded)
        {
            if (school.Opened || ctx.CurrentTick < school.OpensTick) continue;
            var rules = StudyPeople.Rules(world)!;
            if (world.FindActiveCity(new CityId(Guid.Parse(school.City))) is not { } city) continue; // a cidade acabou antes da obra
            var waiting = Unserved(world, rules, folk, city.Id); // antes de ela contar como vaga
            any = true;
            school.City = city.Id.ToString();
            school.Workplace = Raise(world, ctx, rules, city)?.Id.Value ?? StudyFounded.Square;
            school.Opened = true;
            Changed(world);
            var made = StudyPeople.Rules(world)!.Society!.School(school.Id)!;
            if (world.FindNpc(new NpcId(school.Founder)) is { IsAlive: true } founder)
                (StudyPeople.Edit(world, founder.Id).School, StudyPeople.Edit(world, founder.Id).House) = (school.Id, school.Houses[0].Id);
            foreach (var child in waiting.Take(DefaultSize)) StudySchools.Join(world, ctx, child, made, StudySchools.Fitting(child, made));
            ctx.LogEvent(WorldEventKind.PowerSchoolFounded, $"{school.Founder}|{school.Id}|{school.Workplace}|{school.City}", StudySystem.SystemName);
            StudySocietyLife.Tell(world, ctx, $"{school.Name} abriu as portas.");
        }
        return any;
    }

    /// <summary>O prédio: do tipo das escolas do mundo (ou das aulas; ou de um prédio que ele já tenha), num lugar escondido se há um com chão livre, senão no lote que a cidade der.
    /// Sem lote, a escola se reúne no largo.</summary>
    private static Workplace? Raise(WorldState world, TickContext ctx, PowerStudyRules rules, City city)
    {
        var known = world.Extraordinary.Study!;
        int type = (known.Society?.Schools ?? []).Select(s => s.Place).Concat(known.Classes.Select(c => c.Place)).FirstOrDefault(p => p > 0);
        if (type == 0) type = world.Workplaces.FirstOrDefault(w => w.Building is not null)?.LocationType.Id ?? 0;
        if (type == 0) return null;
        var id = new BuildingId(world.NextBuildingId);
        var shape = BuildingSizes.For(world, id, type, Occupants);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        (CellCoord Position, int Orientation) site;
        if (Hidden(world, rules, city, bounds, BuildingFootprintGenerator.Generate(id, type, 0, shape).Select(c => c.Cell).ToList(), id) is { } secret) site = (secret, 0);
        else if (BuildingPlacementResolver.ResolveSized(new Building(id, city.Id, type, ctx.CurrentTick, shape: shape), city, world, bounds, chooseOrientation: true) is { } found)
            (site, shape) = ((found.Lot.Position, found.Lot.Orientation), found.Shape);
        else return null;
        var building = new Building(world.NextBuildingIdAndAdvance(), city.Id, type, ctx.CurrentTick, site.Position, site.Orientation, shape: shape);
        world.AddBuilding(building);
        Cities.Streets.StreetGroundSystem.Occupied(world, ctx.CurrentTick);
        var place = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(type), site.Position, 0, employees: [], stock: new Dictionary<ResourceType, long>(), treasury: Money.Zero,
            prices: new Dictionary<ResourceType, long>(), city: city.Id, building: building.Id);
        world.AddWorkplace(place);
        return place;
    }

    private static CellCoord? Hidden(WorldState world, PowerStudyRules rules, City city, CityBounds bounds, List<CellCoord> shape, BuildingId id)
    {
        foreach (var place in rules.Hidden)
            for (int y = place.Y; y < place.Y + place.Height; y++)
                for (int x = place.X; x < place.X + place.Width; x++)
                {
                    // com um passo livre em volta: a porta e o caminho
                    var ground = shape.SelectMany(c => Around, (c, d) => new CellCoord(x + c.X + d.X, y + c.Y + d.Y)).Distinct().ToList();
                    if (ground.TrueForAll(c => place.Has(c) && world.Map.TryGetCell(c, out var cell) && world.Map.IsBuildable(cell)) && CityOccupancy.IsFree(world, city, bounds, ground, id)) return new CellCoord(x, y);
                }
        return null;
    }

    private static readonly (int X, int Y)[] Around = [(-1, -1), (0, -1), (1, -1), (-1, 0), (0, 0), (1, 0), (-1, 1), (0, 1), (1, 1)];
}
