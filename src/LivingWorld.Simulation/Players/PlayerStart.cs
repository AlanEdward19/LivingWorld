using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>Quem mora com o corpo e o laço dele: <c>spouse</c>, <c>child</c> (dependente), <c>parent</c> ou <c>housemate</c>.</summary>
public sealed record StartMember(long Id, string Name, string Relation, Sex Sex); // #593, só acréscimo: o sexo, para o laço concordar ("filha", "mãe")

/// <summary>A casa do corpo (#238): onde fica, quem mora nela e o que a despensa tem (recurso e quantidade). #260: <c>Inside</c> diz que o corpo já está dentro dela (o guia não manda entrar).</summary>
public sealed record StartHome(int X, int Y, int Distance, bool Alone, IReadOnlyList<StartMember> Members, IReadOnlyList<InteractionResource> Pantry,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Inside = false);

/// <summary>Um lugar para ir: a célula do mundo e a distância em células.</summary>
public sealed record StartPlace(int X, int Y, int Distance, int LocationType = 0);

/// <summary>O ponto de partida do jogador (#238), lido do estado do motor sob pedido (<c>GET /players/{id}/goals?start=true</c>): se o corpo é
/// criança, se tem casa e família, onde é o emprego (ou a vaga mais perto), a mata onde dá para coletar e o que mais aperta agora. Só
/// lê, sem sorteio e sem texto: o cliente escreve o guia a partir destes fatos. <c>Pressing</c>: <c>hunger</c>, <c>thirst</c>, <c>sleep</c>,
/// <c>money</c> ou <c>none</c>. #434: <c>Child</c> é só o estágio criança; <c>Retired</c> é o idoso sem emprego (o motor só contrata adulto) e
/// <c>Pension</c> diz que a idade dele já dá a aposentadoria do cenário.</summary>
public sealed record PlayerStart(
    bool Child, bool Homeless, StartHome? Home, StartPlace? Job, StartPlace? Vacancy, StartPlace? Wild, string Pressing, long Money,
    bool Retired = false, bool Pension = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StartFacing? Facing = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? HomeUnreached = null); // #1462: quem possui ainda não alcança onde o corpo mora: a frase diz como chegar lá

/// <summary>#225 (AD-333): o rumo da porta para fora (célula do mundo, −1..1 em cada eixo) para quem está na rua à soleira do lugar onde dorme (quem acabou de
/// chegar, <see cref="LivingWorld.Simulation.Cities.ArrivalSpot"/>): o cliente vira o olhar para a rua em vez da parede. Nulo longe da porta ou dentro de prédio.</summary>
public sealed record StartFacing(int X, int Y);

public static class PlayerStartQuery
{
    /// <summary>Raio máximo (células) em que se procura a mata mais perto.</summary>
    public const int WildRadius = 60;

    public static PlayerStart Of(WorldState world, Npc npc)
    {
        var pose = PlayerGround.PoseOf(world, npc);
        int Dist(CellCoord c) => Math.Max(Math.Abs(c.X - pose.X), Math.Abs(c.Y - pose.Y));
        var household = npc.Household is { } h ? world.FindHousehold(h) : null;
        int age = npc.AgeYears(world.CurrentDate);
        var stage = world.LifeStageRules.LifeStageOf(age);
        bool adult = stage == LifeStage.Adult;
        bool retired = stage == LifeStage.Elder && !world.HasWork(npc); // #434: o motor só contrata adulto; o idoso sem emprego vive de renda
        bool works = adult || (stage == LifeStage.Elder && world.HasWork(npc));
        bool pension = CareerWork.CatalogOf(world)?.Pension is { } p && age >= p.MinAgeYears;

        StartHome? home = null;
        bool lost = PossessorLore.HomeUnknown(world, npc); // #209
        if (!lost && household is { IsHomeless: false })
        {
            var members = household.Members.Where(m => m != npc.Id).OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(m => m.IsAlive)
                .Select(m => new StartMember(m.Id.Value, PossessorLore.NameFor(world, npc, m), RelationOf(world, npc, m), m.Sex)).ToList();
            var pantry = household.Stock.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key.Id)
                .Select(kv => new InteractionResource(kv.Key.Id, kv.Value, 0)).ToList();
            home = new StartHome(household.Location.X, household.Location.Y, Dist(household.Location), members.Count == 0, members, pantry,
                Inside: household.Dwelling is { } dwelling && PlayerGround.At(world, pose)?.Building.Id == dwelling);
        }

        StartPlace? job = null, vacancy = null;
        if (npc.Employer is { } e && world.FindWorkplace(e) is { } w)
            job = new StartPlace(w.Location.X, w.Location.Y, Dist(w.Location), w.LocationType.Id);
        else if (adult)
        {
            var open = world.Workplaces.Where(p => p.City == npc.City && !p.Closed && p.Employees.Count < p.MaxVacancies)
                .OrderBy(p => Dist(p.Location)).ThenBy(p => p.Id.Value).FirstOrDefault();
            if (open is not null) vacancy = new StartPlace(open.Location.X, open.Location.Y, Dist(open.Location), open.LocationType.Id);
        }

        return new PlayerStart(stage == LifeStage.Child, household is null || household.LostHome, home, job, vacancy, NearestWild(world, pose), Pressing(world, npc, works),
            npc.Wallet.Amount, retired, retired && pension, FacingOf(world, npc, pose), lost ? PossessorLore.HomeUnreachedText(world, npc) : null);
    }

    /// <summary>#225: o rumo para fora da porta do lugar onde a pessoa dorme, se ela está na rua a até <see cref="LivingWorld.Simulation.Cities.ArrivalSpot.SearchRadius"/> células da soleira.</summary>
    private static StartFacing? FacingOf(WorldState world, Npc npc, CellCoord pose)
    {
        if (npc.Interior is not null || PlayerGround.BuildingIdAt(world, pose) is not null) return null;
        var (doorstep, facing) = LivingWorld.Simulation.Cities.ArrivalSpot.Anchor(world, npc);
        if (facing == default || Math.Max(Math.Abs(pose.X - doorstep.X), Math.Abs(pose.Y - doorstep.Y)) > LivingWorld.Simulation.Cities.ArrivalSpot.SearchRadius) return null;
        return new StartFacing(Math.Sign(facing.X), Math.Sign(facing.Y));
    }

    private static string RelationOf(WorldState world, Npc self, Npc other) =>
        self.Spouse == other.Id ? "spouse"
        : PlayerOrders.DependentChild(world, self, other) ? "child"
        : other.Id == self.MotherId || other.Id == self.FatherId ? "parent"
        : "housemate";

    /// <summary>O que mais aperta: a maior falta entre fome, sede e sono (a partir da mesma linha de meta de <see cref="PlayerGoals"/>);
    /// sem nenhuma, carteira zerada de adulto vira <c>money</c>.</summary>
    private static string Pressing(WorldState world, Npc npc, bool works)
    {
        long now = world.CurrentDate.TotalHours;
        var (kind, deficit) = new[]
        {
            ("hunger", PlayerGoals.Deficit(npc.HungerAt(now))),
            ("thirst", PlayerGoals.Deficit(npc.ThirstAt(now))),
            ("sleep", PlayerGoals.Deficit(npc.SleepAt(now))),
        }.MaxBy(t => t.Item2);
        if (deficit >= PlayerGoals.MinNeedDeficit) return kind;
        return works && npc.Wallet.Amount == 0 && world.EconomyRules.Enabled ? "money" : "none";
    }

    /// <summary>A mata mais perto (mesma regra da oferta <c>nature</c>/<c>gather</c>), em anéis crescentes; nula sem coleta no mundo.</summary>
    private static StartPlace? NearestWild(WorldState world, CellCoord pose)
    {
        var rules = world.StreetRules;
        if (!world.StreetsOn || rules.HouseGatherHours <= 0 || rules.HouseMaterialUnits <= 0) return null;
        var resource = new ResourceType(rules.HouseMaterialResourceId);
        for (int r = 1; r <= WildRadius; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var cell = new CellCoord(pose.X + dx, pose.Y + dy);
                    if (world.Map.TryGetCell(cell, out var found) && PlayerNature.IsWild(world, found, resource))
                        return new StartPlace(cell.X, cell.Y, r);
                }
        return null;
    }
}
