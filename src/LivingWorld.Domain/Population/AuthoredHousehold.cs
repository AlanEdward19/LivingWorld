namespace LivingWorld.Domain.Population;

/// <summary>Pessoa definida pelo autor do cenário. <c>Spouse</c>/<c>Mother</c>/<c>Father</c> são índices
/// na lista de membros da MESMA família. Personalidade, aparência e habilidades ausentes = sorteadas pelo mesmo
/// stream do gerador (ADR-0024). <c>Skills</c> mapeia id de habilidade → nível inicial em <c>[0,100]</c>. <c>Workplace</c> (#258) é o índice em <c>Workplaces[]</c> do cenário onde a
/// pessoa já começa empregada (o comerciante do mercado do bairro); ausente, ela procura emprego como qualquer outra.
/// <c>Powers</c> (#825) são os poderes que ela já tem, por id de <c>Extraordinary.Descriptors[]</c>. <c>Persona</c> (#1505) é a vida dupla que ela já leva;
/// <c>Holds</c>, os objetos de <c>Extraordinary.Origins.Artifacts[]</c> com que ela começa: a peça é dela, e quem a tomar fica com o poder.</summary>
public sealed record AuthoredPerson(
    string Name, Sex Sex, int AgeYears, int ProfessionId, Personality? Personality = null,
    int? Spouse = null, int? Mother = null, int? Father = null,
    Appearance? Appearance = null, IReadOnlyDictionary<int, int>? Skills = null, int? Workplace = null,
    IReadOnlyList<string>? Powers = null, AuthoredPersona? Persona = null, IReadOnlyList<string>? Holds = null);

/// <summary>#1505: o lado (<c>vigilant</c> ou <c>outlaw</c>) e o nome do mascarado; sem nome, o povo lhe dá um.</summary>
public sealed record AuthoredPersona(string Side, string? Name, bool Spares = false);

/// <summary>#1369: onde fica a casa da família: a célula do canto, para que lado a porta dá e, se o autor quiser, o tamanho dela (nulo = o da casa inicial do cenário).</summary>
public sealed record AuthoredHome(Geography.CellCoord At, int Orientation, Cities.Buildings.BuildingShape? Shape = null, bool OrAnyLot = false);

/// <summary><c>Settlement</c> nomeia o assentamento onde a família mora; nulo = vila inicial. <c>Plan</c> (#46) é a casa que o autor desenhou; nulo = a do tipo. <c>Rental</c> (#1367) é o nome da moradia
/// de <c>Rentals</c> em que ela já mora de aluguel (várias famílias no mesmo prédio, até as vagas dele); nulo = a casa é dela.
/// <c>Home</c> (#1369) é o lugar dela no mapa; nulo = a família escolhe o lote. <c>Vehicle</c> (#1426) é o modelo do veículo dela, por id da frota; nulo = ela escolhe.</summary>
public sealed record AuthoredHousehold(string? Settlement, IReadOnlyList<AuthoredPerson> Members, Cities.Buildings.DrawnPlan? Plan = null, string? Rental = null, AuthoredHome? Home = null, string? Vehicle = null);
